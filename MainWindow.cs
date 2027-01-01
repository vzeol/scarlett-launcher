// Fenetre du launcher : accueil, mise a jour, reglages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScarlettLauncher;

public static class Program
{
    public static bool Capturing;
    [STAThread]
    public static void Main(string[] args)
    {
        // Toute erreur non prevue est ecrite dans crash.log a cote de l'exe.
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            try { File.AppendAllText(Path.Combine(Config.Dir, "crash.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  v{SelfUpdate.VersionText}\r\n{e.ExceptionObject}\r\n\r\n"); } catch { }
            EngineHost.ReleaseOnCrash();
        };
        // Mode verification : --capture <dossier> enregistre chaque page en PNG puis quitte.
        if (args.Length == 2 && args[0] == "--capture")
        {
            Capturing = true;
            var a = new Application();
            var w = new MainWin { ShowActivated = false, Left = -4000 };
            w.ContentRendered += async (s, e) =>
            {
                await Task.Delay(2500);
                string Png(string name) => Path.Combine(args[1], name + ".png");
                foreach (var page in new[] { Page.Home, Page.Larp, Page.Upd, Page.Journal, Page.Setup })
                {
                    w.ShowPage(page);
                    await Task.Delay(600);
                    w.Capture(Png(page.ToString()));
                    if (page == Page.Home) { w.ToggleOthers(); await Task.Delay(300); w.Capture(Png("HomeOthers")); w.ToggleOthers(); }
                    if (page == Page.Upd) { w.CaptureVersionList(Png("UpdVersions")); w.CaptureAsk(Png("Ask")); w.CaptureSaveAsk(Png("AskSave")); w.CaptureVodkaAsk(Png("AskVodka"), VodkaOffer.SelfUpdating, "v0.9.2"); w.CaptureVodkaAsk(Png("AskVodkaOlder"), VodkaOffer.Older, "v0.9.1"); }
                }
                // Petites fenetres et mises a l'echelle de Windows : un ecran 1920x1080 a 150 % n'offre que 1280x720 a la fenetre.
                foreach (var (width, height, scale) in new[] { (780, 900, 1.0), (780, 820, 1.25), (780, 700, 1.5), (540, 600, 1.0), (540, 1000, 1.0), (1280, 700, 1.0) })
                    foreach (var page in new[] { Page.Home, Page.Larp })
                    {
                        w.Width = width; w.Height = height;
                        w.ShowPage(page);
                        await Task.Delay(300);
                        w.Capture(Png($"{page}-{width}x{height}-{scale * 100:0}"), scale);
                    }
                w.Width = 780; w.Height = 900;
                foreach (var tab in new[] { Tab.Launcher, Tab.Scarlett })
                {
                    w.Height = 600;
                    w.ShowPage(Page.Set);
                    w.ShowTab(tab);
                    await Task.Delay(300);
                    w.SizeToContentForCapture();
                    await Task.Delay(300);
                    w.Capture(Png("Set-" + tab));
                }
                a.Shutdown();
            };
            a.Run(w);
            return;
        }
        // Mise a jour sans fenetre : "--update-now" (verifie, telecharge, remplace, relance).
        if (args.Length == 1 && args[0] == "--update-now")
        {
            var info = SelfUpdate.Check().GetAwaiter().GetResult();
            if (SelfUpdate.IsNewer(info)) SelfUpdate.DownloadAndSwap(info).GetAwaiter().GetResult();
            return;
        }
        // Apres une mise a jour : attendre que l ancien launcher soit ferme, puis supprimer son exe.
        if (args.Length == 2 && args[0] == "--after-update" && int.TryParse(args[1], out var oldPid))
        {
            try { Process.GetProcessById(oldPid).WaitForExit(15000); } catch { }
        }
        SelfUpdate.CleanupOld();
        using var mutex = new Mutex(true, "Scarlett-Launcher-" + Config.Dir.ToLowerInvariant().Replace('\\', '_').Replace(':', '_'), out bool first); // un par dossier : une copie portable ailleurs peut tourner en meme temps
        // Deja ouvert (souvent range a cote de l'heure pendant un autre moteur) : on ramene sa fenetre au lieu d'un message.
        var showName = "Scarlett-Show-" + Config.Dir.ToLowerInvariant().Replace('\\', '_').Replace(':', '_');
        if (!first)
        {
            try
            {
                using var ask = EventWaitHandle.OpenExisting(showName);
                AllowSetForegroundWindow(-1);
                ask.Set();
                return;
            }
            catch { }
            MessageBox.Show("Le launcher est déjà ouvert.", "Scarlett Launcher"); return;
        }
        var app = new Application();
        app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message, "Scarlett Launcher : erreur"); e.Handled = true; };
        var win = new MainWin();
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, showName);
        ThreadPool.RegisterWaitForSingleObject(show, (s, timedOut) => app.Dispatcher.BeginInvoke(new Action(() => win.FromTray(true))), null, -1, false);
        app.Run(win);
    }

    [System.Runtime.InteropServices.DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
}

public partial class MainWin : Window
{
    const string Xaml = @"
<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Background='#15121B' BorderBrush='#2E2838' BorderThickness='1' CornerRadius='0'>
  <Border.Resources>
    <SolidColorBrush x:Key='Pink' Color='#FF4F8B'/>
    <Style x:Key='Focus' TargetType='Control'><Setter Property='Template'><Setter.Value><ControlTemplate>
      <Rectangle Stroke='#FF9E3D' StrokeThickness='2' RadiusX='10' RadiusY='10' Margin='-3'/></ControlTemplate></Setter.Value></Setter></Style>
    <Style x:Key='Pill' TargetType='RadioButton'>
      <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
      <Setter Property='Foreground' Value='#C9C2D6'/><Setter Property='Margin' Value='0,0,6,6'/>
      <Setter Property='Cursor' Value='Hand'/><Setter Property='FontSize' Value='13'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
        <Border x:Name='b' CornerRadius='8' Padding='12,6' Background='#211C2B' BorderBrush='#352E42' BorderThickness='1'><ContentPresenter/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#5E5370'/></Trigger>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='#3A1E33'/><Setter TargetName='b' Property='BorderBrush' Value='#FF4F8B'/><Setter Property='Foreground' Value='White'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.45'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Switch' TargetType='CheckBox'>
      <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
      <Setter Property='Cursor' Value='Hand'/><Setter Property='VerticalAlignment' Value='Center'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
        <Grid Width='40' Height='22'>
          <Border x:Name='t' CornerRadius='11' Background='#3A3346'/>
          <Ellipse x:Name='k' Width='16' Height='16' Fill='White' HorizontalAlignment='Left' Margin='3,0,0,0'/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='t' Property='Background' Value='#FF4F8B'/><Setter TargetName='k' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='k' Property='Margin' Value='0,0,3,0'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Btn' TargetType='Button'>
      <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
      <Setter Property='Foreground' Value='#EDE8F5'/><Setter Property='Background' Value='#2A2436'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontSize' Value='13'/><Setter Property='Padding' Value='14,7'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='9' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.7'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Card' TargetType='Button'>
      <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
      <Setter Property='Background' Value='#1A1622'/><Setter Property='BorderThickness' Value='2'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Width' Value='300'/><Setter Property='Margin' Value='8,0,8,14'/><Setter Property='Padding' Value='18,14'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='12' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#221D2C'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#2A2436'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Logo' TargetType='TextBlock'>
      <Setter Property='Text' Value='SCARLETT'/><Setter Property='FontSize' Value='64'/><Setter Property='FontWeight' Value='Black'/>
      <Setter Property='HorizontalAlignment' Value='Center'/><Setter Property='TextWrapping' Value='NoWrap'/><Setter Property='TextOptions.TextFormattingMode' Value='Ideal'/>
      <Setter Property='Foreground'><Setter.Value><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
        <GradientStop Color='#FF4F8B' Offset='0'/><GradientStop Color='#FF9E3D' Offset='1'/></LinearGradientBrush></Setter.Value></Setter>
    </Style>
    <Style x:Key='Link' TargetType='Button'>
      <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
      <Setter Property='Foreground' Value='#9A93A8'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FontSize' Value='13'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border Background='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='#FFFFFF'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ScrollBar'>
      <Setter Property='Width' Value='6'/><Setter Property='MinWidth' Value='6'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
          <Border CornerRadius='3' Background='#4A4358'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='TextBlock'><Setter Property='Foreground' Value='#EDE8F5'/><Setter Property='TextWrapping' Value='Wrap'/></Style>
  </Border.Resources>
  <Grid>
    <Grid.RowDefinitions><RowDefinition Height='40'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>

    <Grid x:Name='TitleBar' Background='#110E16'>
      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='14,0,0,0'>
        <Image x:Name='TitleIcon' Width='18' Height='18' Margin='0,0,8,0'/>
        <TextBlock Text='Scarlett Launcher' Foreground='#9A93A8' FontSize='13'/>
      </StackPanel>
      <StackPanel x:Name='EngineNav' Orientation='Horizontal' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'>
        <Button x:Name='EngineBack' Style='{StaticResource Btn}' Content='←  Retour au menu' Padding='12,5'/>
        <Button x:Name='EngineSeparate' Style='{StaticResource Link}' Content='Ouvrir séparément' Margin='20,0,0,0'/>
      </StackPanel>
      <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
        <Button x:Name='MinBtn' Style='{StaticResource Link}' Width='44' FontSize='15' Content='–'/>
        <Button x:Name='MaxBtn' Style='{StaticResource Link}' Width='44' FontSize='13' Content='☐'/>
        <Button x:Name='CloseBtn' Style='{StaticResource Link}' Width='44' FontSize='15' Content='✕'/>
      </StackPanel>
    </Grid>

    <!-- Accueil commun : choix du moteur -->
    <ScrollViewer x:Name='Home' Grid.Row='1' VerticalScrollBarVisibility='Auto' Padding='20,8,20,8'>
      <StackPanel VerticalAlignment='Center'>
        <TextBlock Style='{StaticResource Logo}'/>
        <TextBlock x:Name='PcLine' Foreground='#9A93A8' FontSize='13' HorizontalAlignment='Center' TextAlignment='Center' Margin='0,0,0,20'/>
        <WrapPanel x:Name='Cards' HorizontalAlignment='Center'>
          <Button x:Name='WingVinCard' Style='{StaticResource Card}'/>
          <Button x:Name='LarpCard' Style='{StaticResource Card}'/>
          <Button x:Name='SuspectCard' Style='{StaticResource Card}'/>
          <Button x:Name='VodkaCard' Style='{StaticResource Card}'/>
        </WrapPanel>
        <Button x:Name='OthersBtn' Style='{StaticResource Link}' FontSize='12.5' HorizontalAlignment='Center' Margin='0,0,0,10' Visibility='Collapsed'/>
        <WrapPanel x:Name='OtherCards' HorizontalAlignment='Center' Visibility='Collapsed'/>
        <Button x:Name='VodkaReplace' Style='{StaticResource Link}' FontSize='12.5' HorizontalAlignment='Center' Margin='0,2,0,8' Visibility='Collapsed'/>
        <StackPanel HorizontalAlignment='Center' Margin='0,4,0,0'>
          <CheckBox x:Name='RememberChk' FocusVisualStyle='{StaticResource Focus}' Foreground='#C9C2D6' FontSize='12.5' Margin='0,0,0,6' Content='Retenir mon choix (ouvrir directement la prochaine fois)'
                    ToolTip='Pour revoir cet accueil au démarrage : garde Maj enfoncée en ouvrant Scarlett.'/>
          <CheckBox x:Name='FollowChk' FocusVisualStyle='{StaticResource Focus}' Foreground='#C9C2D6' FontSize='12.5' Content='Copier ma sauvegarde quand je change de moteur'/>
        </StackPanel>
        <ProgressBar x:Name='MenuBar' Height='6' Width='440' Maximum='100' Margin='0,18,0,0' BorderThickness='0' Background='#2A2436' Foreground='#FF4F8B' Visibility='Collapsed'/>
        <TextBlock x:Name='MenuNote' FontSize='13' HorizontalAlignment='Center' TextAlignment='Center' MaxWidth='560' Margin='0,14,0,0' Visibility='Collapsed'/>
        <Button x:Name='MenuManual' Style='{StaticResource Btn}' Padding='14,6' HorizontalAlignment='Center' Margin='0,10,0,0' Visibility='Collapsed'/>
      </StackPanel>
    </ScrollViewer>

    <!-- larp -->
    <ScrollViewer x:Name='Larp' Grid.Row='1' VerticalScrollBarVisibility='Auto' Padding='28,12,28,8' Visibility='Collapsed'>
      <Grid>
        <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/></Grid.RowDefinitions>
        <Button x:Name='LarpBack' Style='{StaticResource Btn}' HorizontalAlignment='Left' Content='←  Retour au menu' Padding='12,5'/>
        <StackPanel Grid.Row='1' VerticalAlignment='Center'>
          <TextBlock Style='{StaticResource Logo}'/>
          <TextBlock x:Name='SubLine' Foreground='#9A93A8' FontSize='13' HorizontalAlignment='Center' TextAlignment='Center' Margin='0,0,0,18'/>
          <WrapPanel HorizontalAlignment='Center' Margin='0,0,0,20'>
            <Button x:Name='VerBtn' Style='{StaticResource Btn}' Background='#221D2C' Padding='12,5' Margin='4,0,4,6' ToolTip='Changer de version de larp'><TextBlock x:Name='VerPill' Foreground='#C9C2D6' FontSize='12'/></Button>
            <Button x:Name='UpdPill' Style='{StaticResource Btn}' Padding='12,5' Margin='4,0,4,6' FontSize='12' Background='#2A2436'/>
          </WrapPanel>
          <Button x:Name='PlayBtn' Style='{StaticResource Btn}' Width='280' Height='62' FontSize='20' FontWeight='SemiBold' Foreground='White'>
            <Button.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,0'>
              <GradientStop Color='#FF4F8B' Offset='0'/><GradientStop Color='#FF7A5C' Offset='1'/></LinearGradientBrush></Button.Background>
          </Button>
          <TextBlock x:Name='Status' Foreground='#9A93A8' FontSize='13' HorizontalAlignment='Center' TextAlignment='Center' TextWrapping='Wrap' Margin='0,14,0,0' MaxWidth='440'/>
          <Button x:Name='CrashBtn' Style='{StaticResource Btn}' Content='Voir le journal' Visibility='Collapsed'
                  HorizontalAlignment='Center' Margin='0,10,0,0'/>
          <TextBlock Foreground='#6F6880' FontSize='12' HorizontalAlignment='Center' TextAlignment='Center' Margin='0,10,0,0' MaxWidth='440' TextWrapping='Wrap' Text='En jeu, appuie sur F10 pour ouvrir le menu de larp : graphismes, touches du clavier, manette et plus.'/>
        </StackPanel>
      </Grid>
    </ScrollViewer>

    <!-- Bas de page de l'accueil et de larp -->
    <Grid x:Name='Footer' Grid.Row='2' Margin='28,8,28,18'>
      <Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
      <Button x:Name='LogsBtn' Style='{StaticResource Link}' Content='Journal et rapport de bug'/>
      <Button x:Name='SelfBtn' Grid.Column='1' Style='{StaticResource Link}' HorizontalAlignment='Center' FontSize='12'/>
      <Button x:Name='SetBtn' Grid.Column='2' Style='{StaticResource Link}' Content='Réglages ⚙'/>
    </Grid>

    <Border x:Name='EnginePage' Grid.Row='1' Visibility='Collapsed'/>

    <!-- Mise a jour -->
    <Grid x:Name='Upd' Grid.Row='1' Margin='28,14,28,20' Visibility='Collapsed'>
      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <StackPanel>
        <Button x:Name='UpdBack' Style='{StaticResource Link}' HorizontalAlignment='Left' Content='← Retour' Margin='0,0,0,14'/>
        <StackPanel x:Name='UpdHead'>
          <TextBlock x:Name='UpdTitle' FontSize='20' FontWeight='SemiBold'/>
          <TextBlock x:Name='UpdSub' Foreground='#9A93A8' FontSize='12' Margin='0,4,0,12'/>
        </StackPanel>
      </StackPanel>
      <Border Grid.Row='1' Background='#1D1926' CornerRadius='10' Padding='14,10'>
        <ScrollViewer VerticalScrollBarVisibility='Auto'><StackPanel>
          <TextBlock x:Name='UpdSummary' FontSize='13.5' Foreground='#EDE8F5' LineHeight='22' TextWrapping='Wrap' Margin='0,4,0,10'/>
          <Button x:Name='UpdDetailsBtn' Style='{StaticResource Link}' HorizontalAlignment='Left' Content='Voir le détail technique (en anglais)  ▾'/>
          <TextBlock x:Name='UpdNotes' FontSize='12' Foreground='#9A93A8' LineHeight='19' TextWrapping='Wrap' Margin='0,10,0,0' Visibility='Collapsed'/>
        </StackPanel></ScrollViewer>
      </Border>
      <StackPanel Grid.Row='2' Margin='0,12,0,0'>
        <TextBlock x:Name='UpdWarn' Foreground='#FFB454' FontSize='12.5' Margin='0,0,0,10'/>
        <ProgressBar x:Name='UpdBar' Height='6' Background='#2A2436' Foreground='#FF4F8B' BorderThickness='0' Maximum='100'/>
        <TextBlock x:Name='UpdStatus' Foreground='#9A93A8' FontSize='12.5' Margin='0,6,0,12'/>
        <Button x:Name='UpdInstall' Style='{StaticResource Btn}' HorizontalAlignment='Right' Background='#FF4F8B' Foreground='White' Padding='22,9' Content='Installer'/>
      </StackPanel>
    </Grid>

    <!-- Reglages -->
    <ScrollViewer x:Name='Set' Grid.Row='1' Visibility='Collapsed' VerticalScrollBarVisibility='Auto' Padding='28,14,22,20'>
      <StackPanel x:Name='SetPanel' MaxWidth='820'>
        <Button x:Name='SetBack' Style='{StaticResource Link}' HorizontalAlignment='Left' Content='← Retour' Margin='0,0,0,6'/>
      </StackPanel>
    </ScrollViewer>

    <!-- Journal -->
    <Grid x:Name='Journal' Grid.Row='1' Margin='28,14,28,20' Visibility='Collapsed'>
      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <StackPanel>
        <Button x:Name='JrnBack' Style='{StaticResource Link}' HorizontalAlignment='Left' Content='← Retour' Margin='0,0,0,14'/>
        <TextBlock Text='Journal du jeu' FontSize='20' FontWeight='SemiBold'/>
        <TextBlock x:Name='JrnSub' Foreground='#9A93A8' FontSize='12' Margin='0,4,0,10'/>
      </StackPanel>
      <Border Grid.Row='1' Background='#0E0B13' CornerRadius='10' Padding='12,8'>
        <ScrollViewer x:Name='JrnScroll' VerticalScrollBarVisibility='Auto'>
          <TextBlock x:Name='JrnText' FontFamily='Consolas' FontSize='11.5' Foreground='#B9B2C6' TextWrapping='Wrap'/>
        </ScrollViewer>
      </Border>
      <StackPanel Grid.Row='2' Margin='0,12,0,0'>
        <WrapPanel x:Name='JrnButtons'/>
        <TextBlock x:Name='JrnStatus' Foreground='#9A93A8' FontSize='12.5' Margin='0,6,0,0'/>
      </StackPanel>
    </Grid>

    <!-- Assistant de premier lancement -->
    <ScrollViewer x:Name='Setup' Grid.Row='1' Visibility='Collapsed' VerticalScrollBarVisibility='Auto' Padding='28,20,22,20'>
      <StackPanel x:Name='SetupPanel' MaxWidth='640'/>
    </ScrollViewer>
  </Grid>
</Border>";

    readonly FrameworkElement root;
    T F<T>(string n) where T : class => root.FindName(n) as T;

    Config cfg;
    GpuInfo gpu;
    IReadOnlyList<GpuInfo> gpuAdapters;
    List<Install> installs = new();
    Install cur;
    Release latest;
    string latestError;
    Process gameProc;
    bool busy, syncing, wasRunning;
    Ops.LogState log = new();
    readonly Dictionary<string, List<RadioButton>> groups = new();
    readonly Dictionary<string, CheckBox> switches = new();
    CpuInfo cpu;
    TextBlock gameLine, gameCheck, rootLine, gpuLine;
    StackPanel launcherPanel, scarlettPanel, startPanel;
    TextBlock selfLine;
    Button selfAction;
    SelfUpdate.Info selfInfo;
    string selfError;
    bool selfBusy;

    // ---------------- Mise a jour du launcher lui-meme
    static string V(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";

    async Task CheckSelf()
    {
        selfError = null;
        try { selfInfo = await SelfUpdate.Check(); if (selfInfo == null) selfError = "aucune version publiée"; }
        catch { selfError = "dépôt injoignable"; }
        RefreshSelf();
    }

    void RefreshSelf()
    {
        var home = F<Button>("SelfBtn");
        bool upd = SelfUpdate.IsNewer(selfInfo);
        var orange = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54));
        home.Content = selfBusy ? "Mise à jour du launcher…" : upd ? $"↑ Launcher {selfInfo.Tag} disponible" : $"Launcher v{V(SelfUpdate.Current)}  ·  fait avec ♥ par vzeol";
        home.Foreground = upd || selfBusy ? orange : new SolidColorBrush(Color.FromRgb(0x6E, 0x67, 0x7C));
        home.IsHitTestVisible = upd && !selfBusy;
        if (selfLine == null) return;
        selfLine.Text = $"Version {V(SelfUpdate.Current)}  ·  " + (selfError != null ? selfError : upd ? $"{selfInfo.Tag} disponible" : selfInfo == null ? "vérification…" : "à jour");
        selfLine.Foreground = upd ? orange : new SolidColorBrush(Color.FromRgb(0xED, 0xE8, 0xF5));
        selfAction.Content = selfBusy ? "Téléchargement…" : upd ? "Mettre à jour" : "Vérifier";
        selfAction.IsEnabled = !selfBusy;
    }

    async Task OnSelfUpdate(bool confirmed = false)
    {
        if (selfBusy) return;
        // Pas pendant l'installation d'un moteur : la mise a jour ferme le launcher et la couperait.
        if (guestInstalling) { MenuSay("Attends la fin de l'installation pour mettre à jour le launcher."); return; }
        if (!SelfUpdate.IsNewer(selfInfo)) { selfLine.Text = "Vérification…"; await CheckSelf(); if (!SelfUpdate.IsNewer(selfInfo)) return; }
        if (guestInstalling) return; // une installation a pu commencer pendant la verification
        if (!confirmed && Ask("Mettre à jour le launcher ?", $"Version {selfInfo.Tag}.\n\n{SelfNotes()}\n\nIl se fermera et se rouvrira tout seul. Le jeu, s'il tourne, n'est pas touché.",
                "Mettre à jour", "Annuler") != 0) return;
        selfBusy = true; RefreshSelf();
        try
        {
            await SelfUpdate.DownloadAndSwap(selfInfo);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            selfBusy = false; selfError = "échec : " + ex.Message; RefreshSelf();
            MessageBox.Show(ex.Message, "Scarlett Launcher : mise à jour impossible");
        }
    }
    Panel Target;
    StackPanel versionList;

    GpuInfo SelectGpu(string choice)
    {
#if TEST
        if (Environment.GetEnvironmentVariable("SCARLETT_TEST_GPU") == "nvidia") return new GpuInfo { Name = "NVIDIA GeForce RTX 4070", Vendor = "nvidia", VramGb = 12 };
        if (Environment.GetEnvironmentVariable("SCARLETT_TEST_GPU") == "amd") return new GpuInfo { Name = "AMD Radeon RX 7900 XTX", Vendor = "amd", VramGb = 24 };
#endif
        return GpuInfo.Select(gpuAdapters, choice);
    }

    static bool ShiftHeld =>
#if TEST
        Environment.GetEnvironmentVariable("SCARLETT_TEST_SHIFT") == "1" ||
#endif
        (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

    string Vendor => cfg.Gpu == "auto" ? gpu.Vendor : cfg.Gpu;
    string Root => Config.Abs(cfg.VersionsRoot);
    bool Running => Ops.Larps().Length > 0 || (gameProc != null && !gameProc.HasExited);

    public MainWin()
    {
        Title = "Scarlett Launcher";
        Width = 760; Height = 880;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        root = (FrameworkElement)XamlReader.Parse(Xaml);
        Content = root;
        try
        {
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
            var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            Icon = src; F<Image>("TitleIcon").Source = src;
        }
        catch { }

        F<Button>("MinBtn").Click += (s, e) => WindowState = WindowState.Minimized;
        F<Button>("CloseBtn").Click += (s, e) => Close();
        F<Button>("SetBtn").Click += (s, e) => OpenSettings();
        F<Button>("LogsBtn").Click += (s, e) => Open(Page.Journal);
        foreach (var n in new[] { "SetBack", "UpdBack", "JrnBack" }) F<Button>(n).Click += (s, e) => Back();
        foreach (var n in new[] { "LarpBack", "EngineBack" }) F<Button>(n).Click += (s, e) => Show(Page.Home);
        F<Button>("PlayBtn").Click += async (s, e) => await OnPlay();
        F<Button>("UpdPill").Click += (s, e) => OnUpdPill();
        F<Button>("UpdInstall").Click += async (s, e) => await OnInstall();
        F<Button>("UpdDetailsBtn").Click += (s, e) => SetDetails(!detailsOpen);
        F<Button>("VerBtn").Click += (s, e) => ShowVersionMenu();
        F<Button>("EngineSeparate").Click += (s, e) => { if (host?.Responding == true) { LeaveGuest(); ToTray(); } };
        Closing += OnClosingGuest;
        Activated += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (nav.Current == Page.EnginePage) host?.FocusWindow(); }), DispatcherPriority.Input);

        cfg = Config.Load();
        gpuAdapters = GpuInfo.DetectAll();
        gpu = SelectGpu(cfg.Gpu);
        cpu = CpuInfo.Detect();
        LoadInstalls();
        if (Ops.CheckGame(cfg.GameExe) != null)
            foreach (var i in installs.Prepend(cur).Where(i => i != null))
            {
                var g = Ops.GameDirOf(i);
                if (g != null && Ops.CheckGame(g) == null) { cfg.GameExe = g; break; }
            }
        ChooseStart();
        SeedWarmedModes();
        cfg.Save();
        InitWindow();
        FixShortcut();

        BuildMenu();
        BuildSettings();
        BuildExtras();
        F<Button>("CrashBtn").Click += (s, e) => Open(Page.Journal);
        BuildVersionPicker();
        RefreshSelf();
        RefreshAll();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (s, e) => Tick();
        timer.Start();
        F<Button>("SelfBtn").Click += async (s, e) => await OnSelfUpdate();
        Loaded += async (s, e) => {
            if (Program.Capturing) { }
            // Maj enfoncee au demarrage : on reste sur l'accueil commun, meme si un choix est retenu.
            else if (ShiftHeld) { }
            // Un autre moteur retenu : Scarlett cherche d'abord sa propre mise a jour, avant de l'ouvrir
            // (jamais pendant une partie). Une mise a jour le redemarre, et le moteur s'ouvre ensuite.
            // (Desinstalle entre-temps : on reste sur l'accueil plutot que de le retelecharger sans clic.)
            // Il n'a pas besoin d'une version de larp : ce cas passe avant l'installation de larp.
            else if (Guests.FirstOrDefault(g => g.Id == cfg.Engine && g.Installed) is GuestEngine kept)
            {
                await CheckSelf(); await MaybeAutoUpdate(); if (selfBusy) return;
                // On reste sur l'accueil si une mise a jour du launcher attend un clic (sauf si elle a ete ignoree),
                // ou si la personne a deja ouvert autre chose pendant la verification.
                bool waiting = SelfUpdate.IsNewer(selfInfo) && cfg.IgnoredSelf != selfInfo.Tag;
                if (!waiting && !userChose && !guestInstalling)
                {
                    if (kept is SelfUpdatingEngine engine) OpenSelfUpdating(engine, true, byUser: false);
                    else OpenVodka(true, byUser: false);
                }
                await CheckUpdates();
                return;
            }
            // Choix larp retenu : sa page, ou son installation s'il manque quelque chose.
            else if (cfg.Engine == "larp") EnterLarp();
            // Sinon l'accueil commun, meme sans larp installe (un joueur NVIDIA peut n'avoir besoin que de Suspect).
            await CheckSelf(); await MaybeAutoUpdate(); await CheckUpdates(); await StartupNotices(); };
    }

    void LoadInstalls()
    {
        installs = Install.Scan(Root);
        cur = installs.FirstOrDefault(i => i.Folder == cfg.Current) ?? installs.FirstOrDefault();
        cfg.Current = cur?.Folder ?? "";
    }

    Tab tab = Tab.Launcher;
    public void ShowTab(Tab id)
    {
        tab = id;
        SetPills("tab", id.ToString());
        launcherPanel.Visibility = id == Tab.Launcher ? Visibility.Visible : Visibility.Collapsed;
        scarlettPanel.Visibility = id == Tab.Scarlett ? Visibility.Visible : Visibility.Collapsed;
        SetTabDesc(id);
        if (id == Tab.Launcher) RefreshStartOptions(); // options.ini a pu etre modifie a la main
    }

    TextBlock tabDesc;
    void SetTabDesc(Tab id)
    {
        if (tabDesc == null) return;
        tabDesc.Text = id == Tab.Scarlett
            ? "Les réglages de Scarlett, valables avec tous les moteurs : carte graphique, mises à jour du launcher, raccourci et Discord."
            : "Ce qui fait marcher larp sur ton PC : emplacement du jeu, versions, console, sauvegardes et stockage. La qualité de l'image et les touches se règlent dans le jeu, avec F10.";
    }

    public void ShowPage(Page p) => Show(p);

    public void SizeToContentForCapture()
    {
        var sv = F<ScrollViewer>("Set");
        Height = 40 + F<StackPanel>("SetPanel").ActualHeight + 40;
        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        UpdateLayout();
    }

    public void Capture(string path, double scale = 1)
    {
        UpdateLayout();
        var rtb = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }

    // ---------------- Page de larp
    void RefreshAll() { RefreshHome(); RefreshSettings(); }

    void RefreshHome() { RefreshMenu(); RefreshLarp(); }

    void RefreshLarp()
    {
        var console = cfg.SeriesS ? "Xbox Series S" : "Xbox Series X";
        F<TextBlock>("SubLine").Text = $"{gpu.Name}  ·  {console}";
        F<TextBlock>("VerPill").Text = cur == null ? "Aucune version installée" : cur.Label + CurKind() + "   ▾";
        RefreshUpdPill();
        RefreshPlay();
    }

    void RefreshPlay()
    {
        var play = F<Button>("PlayBtn");
        F<Button>("CrashBtn").Visibility = Visibility.Collapsed;
        var st = F<TextBlock>("Status");
        st.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x93, 0xA8));
        if (busy) { play.Content = "Installation…"; play.IsEnabled = false; return; }
        play.IsEnabled = true;
        if (Running)
        {
            play.Content = "■  Fermer le jeu";
            bool wasReady = log.Ready;
            if (cur != null) Ops.ReadLog(cur, log);
            if (log.Ready && !wasReady) OnGameReady();
            st.Text = (log.Ready ? "En jeu" : WarmupStatus())
                      + (log.Pad != null ? $"  ·  manette : {log.Pad}" : "");
            return;
        }
        if (cur == null) { play.Content = "Installer larp"; st.Text = "Aucune version de larp trouvée dans " + Root; return; }
        var err = Ops.CheckGame(cfg.GameExe);
        if (err != null) { play.Content = "Choisir le jeu"; st.Text = err; st.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)); return; }
        play.Content = "▶  Jouer";
        if (failedExit != null && failedDir == cur.Dir)
        {
            st.Text = failedExit;
            st.Foreground = BadBrush;
            F<Button>("CrashBtn").Visibility = Visibility.Visible;
            return;
        }
        var warn = Vendor != "" && cur.Flavor != Vendor && cur.Flavor != "both" && Vendor != "intel" ? $"  ·  attention : version faite pour {cur.FlavorLabel}" : "";
        st.Text = "Prêt  ·  jeu trouvé" + PlaytimeText() + warn + FirstWarmupNote();
    }

    // Jeu lance : tout ce qui modifie la version ou ses reglages est verrouille jusqu'a sa fermeture
    // (onglets de reglages, menu des versions, installation). On peut toujours regarder.
    TextBlock freezeNote;
    void Freeze(bool r)
    {
        foreach (var p in new FrameworkElement[] { launcherPanel, scarlettPanel, F<Button>("VerBtn"), F<StackPanel>("UpdHead") })
            if (p != null) { p.IsEnabled = !r; p.Opacity = r ? 0.5 : 1; }
        if (r || !busy) F<Button>("UpdInstall").IsEnabled = !r;
        if (freezeNote != null) freezeNote.Visibility = r ? Visibility.Visible : Visibility.Collapsed;
        var vb = F<Button>("VerBtn");
        vb.ToolTip = r ? "Ferme le jeu pour changer de version." : null;
        ToolTipService.SetShowOnDisabled(vb, true);
    }

    int menuTicks, guestTicks;
    void Tick()
    {
        bool r = Running;
        if (r || r != wasRunning) RefreshPlay();
        if (r != wasRunning) { OnRunningChanged(r); wasRunning = r; RefreshSettings(); RefreshPlay(); Freeze(r); }
        EngineWindowTick();
        if (guestTicks++ % 3 == 0) { TrayTick(); VodkaPresenceTick(r); }
        if (nav.Current == Page.Home && !MenuLocked && ++menuTicks % 2 == 0) RefreshCards();
        if (F<FrameworkElement>("Journal").Visibility == Visibility.Visible && r) RefreshJournal(false);
    }

    async Task OnPlay()
    {
        if (!Running && Guests.FirstOrDefault(g => g.GameOpen) is GuestEngine other) { Error($"Le jeu tourne déjà avec {other.Name} : ferme-le avant de lancer larp."); return; }
        if (Running)
        {
            await CloseGameNicely();
            return;
        }
        if (cur == null) { Open(Page.Upd); await CheckUpdates(); return; }
        if (Ops.CheckGame(cfg.GameExe) != null) { PickGame(); return; }
        if (Vendor != "" && Vendor != "intel" && cur.Flavor != Vendor && cur.Flavor != "both")
        {
            var ok = MessageBox.Show($"Cette version est faite pour les cartes {cur.FlavorLabel}, mais ta carte est {gpu.Name}.\n\nLancer quand même ?",
                "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ok != MessageBoxResult.Yes) return;
        }
        try
        {
            AutoBackup();
            // Retour d'un autre moteur : sa sauvegarde revient si elle est plus recente. Si la copie echoue, l'ancienne
            // est restee en place (echange par renommage) : on demande avant de lancer quand meme.
            if (!CarrySavesToLarp()) return;
            Ops.WriteGameDir(cur, cfg.GameExe);
            Ops.RemoveOldOptions(cur);
            ChooseStart();
            Ops.WriteStartSettings(cur, cfg.Preset, Vendor); // une seule fois : ensuite, l'image appartient au joueur (F10)
            ArchiveLastSession(cur);
            log = new Ops.LogState { After = DateTime.Now.AddSeconds(-2) };
            launchKey = ModeKey; launchedAt = DateTime.Now;
            closedByPlayer = false; failedExit = null;
            gameProc = Ops.Launch(cur, cfg.SeriesS);
            WatchLaunch(gameProc);
            // Tout de suite, sans attendre la seconde suivante : larp peut s'arreter avant.
            wasRunning = true; OnRunningChanged(true); Freeze(true);
            cfg.LastEngine = "larp"; cfg.Save();
            F<Button>("CrashBtn").Visibility = Visibility.Collapsed;
            F<TextBlock>("Status").Text = "Lancement…" + (broughtToLarp == null ? "" : $"  ·  partie reprise de {broughtToLarp}");
            F<Button>("PlayBtn").Content = "■  Fermer le jeu";
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    void Error(string msg)
    {
        var st = F<TextBlock>("Status");
        st.Text = msg;
        st.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
    }

    // ---------------- Mises a jour
    async Task CheckUpdates()
    {
        latest = null; latestError = null;
        RefreshUpdPill("Recherche de mise à jour…");
        if (Vendor != "amd" && Vendor != "nvidia") { latestError = "Carte non prise en charge officiellement (ni AMD ni NVIDIA)."; RefreshUpdPill(); return; }
        try
        {
            releases = await Release.All(Vendor);
            PickLatest();
            shown = latest;
            if (latest == null) latestError = "Aucune version trouvée sur le dépôt.";
        }
        catch { latestError = "Pas de connexion au dépôt GitHub."; }
        RefreshHome();
        RefreshUpdPill();
        FillUpdatePage();
    }

    // Version conseillee. Sur une beta, on suit aussi les betas ; sur une stable, seulement les stables (sauf interrupteur).
    void PickLatest()
    {
        if (releases.Count == 0) return;
        bool onBeta = cur != null && releases.Any(r => Release.Same(r.Tag, cur.Tag) && !r.Stable);
        latest = releases.Where(r => cfg.TestVersions || onBeta || r.Stable)
                     .OrderByDescending(r => Release.Num(r.Tag) ?? new Version(0, 0)).ThenByDescending(r => r.Published)
                     .FirstOrDefault() ?? releases.FirstOrDefault();
    }

    Install InstalledLatest => InstalledOf(latest);
    Install InstalledOf(Release r) => r == null ? null : installs.FirstOrDefault(i => Release.Same(i.Tag, r.Tag));
    List<Release> releases = new();
    Release shown; // version affichee sur la page des mises a jour (choisie dans la liste)

    // La derniere version est deja installee (utilisee ou non), ou la tienne est plus recente.
    bool LarpUpToDate => InstalledLatest != null || (cur != null && !latest.NewerThan(cur.Tag));

    void RefreshUpdPill(string text = null)
    {
        var b = F<Button>("UpdPill");
        b.Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x36));
        b.Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6));
        if (text != null) { b.Content = text; return; }
        if (latestError != null) { b.Content = latestError.Length > 40 ? "Mises à jour indisponibles" : latestError; b.ToolTip = latestError; return; }
        if (latest == null) { b.Content = "Vérifier les mises à jour"; return; }
        b.ToolTip = null;
        if (LarpUpToDate) { b.Content = "✓ À jour"; b.Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0xE0, 0x9E)); }
        else { b.Content = $"↑ {latest.Tag} disponible"; b.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x32, 0x16)); b.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54)); }
    }

    async void OnUpdPill()
    {
        if (latest == null)
        {
            var from = nav.Current;
            await CheckUpdates();
            if (latest == null || nav.Current != from) return; // rien trouve, ou la personne est partie ailleurs entre-temps
        }
        // Si ta version est deja plus recente que la conseillee, la page s'ouvre sur la tienne.
        shown = cur != null && !latest.NewerThan(cur.Tag) ? releases.FirstOrDefault(r => Release.Same(r.Tag, cur.Tag)) ?? latest : latest;
        Open(Page.Upd);
    }

    // " · Stable" / " · Bêta" d'apres le depot (vide tant que la liste n'est pas chargee)
    string CurKind()
    {
        var r = cur == null ? null : releases.FirstOrDefault(x => Release.Same(x.Tag, cur.Tag));
        return r == null ? "" : "  ·  " + r.Kind;
    }

    bool detailsOpen;
    void SetDetails(bool open)
    {
        detailsOpen = open;
        F<TextBlock>("UpdNotes").Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        F<Button>("UpdDetailsBtn").Content = open ? "Masquer le détail technique  ▴" : "Voir le détail technique (en anglais)  ▾";
    }

    // Ce qu'un utilisateur doit savoir sur cette version, en clair.
    string Summary(Release r, Install inst)
    {
        var l = new List<string>();
        bool used = inst != null && cur != null && inst.Dir == cur.Dir;
        bool older = cur != null && inst == null && r.Tag != cur.Tag && !r.NewerThan(cur.Tag);
        if (used) l.Add("✓  C'est la version que tu utilises en ce moment.");
        else if (inst != null) l.Add($"✓  Déjà installée sur ton PC : tu peux la reprendre d'un clic.");
        l.Add(r.Stable ? "•  Version stable : officielle et testée, la plus sûre pour jouer."
                       : "•  Version bêta : les dernières nouveautés de larp, mais elle peut avoir des bugs.");
        if (older) l.Add($"•  Plus ancienne que ta version actuelle ({cur.Tag}) : utile seulement pour revenir en arrière si tu as un problème.");
        else if (cur != null && inst == null && r.NewerThan(cur.Tag)) l.Add($"•  Plus récente que ta version actuelle ({cur.Tag}).");
        if (inst == null)
        {
            l.Add($"•  {r.ZipSize / 1048576} Mo à télécharger. Elle s'installe dans un dossier à part : ta version actuelle, tes réglages et tes saves sont gardés.");
            if (r.FullShaderRebuild) l.Add("•  Au premier lancement, le jeu prépare ses shaders : quelques minutes de saccades, c'est normal.");
        }
        return string.Join("\n", l);
    }

    void FillUpdatePage()
    {
        if (shown == null) shown = latest;
        if (shown == null) return;
        RefreshVersionPicker();
        var inst = InstalledOf(shown);
        bool advised = shown == latest && (cur == null || latest.NewerThan(cur.Tag) || Release.Same(latest.Tag, cur.Tag));
        F<TextBlock>("UpdTitle").Text = $"larp {shown.Tag}  ·  {(shown.Stable ? "version stable" : "version bêta")}" + (advised ? "  ·  conseillée" : "");
        F<TextBlock>("UpdSub").Text = $"Publiée le {shown.Published:dd/MM/yyyy}  ·  officielle ({Release.Source})  ·  pour carte {(Release.Amd(shown.ZipName) ? "AMD" : Release.Arc(shown.ZipName) ? "Intel Arc" : "NVIDIA")}";
        F<TextBlock>("UpdSummary").Text = Summary(shown, inst);
        F<TextBlock>("UpdNotes").Text = shown.ShortNotes();
        SetDetails(false);
        var warn = new List<string>();
        if (shown.Sha256 == "" && shown.SumsUrl == "") warn.Add("Le dépôt ne publie pas d'empreinte pour ce fichier : il ne pourra pas être vérifié.");
        F<TextBlock>("UpdWarn").Text = string.Join("\n", warn);
        var btn = F<Button>("UpdInstall");
        if (inst != null)
        {
            bool used = cur != null && inst.Dir == cur.Dir;
            // Plus de bouton mort une fois installee : on propose la suite (assistant ou accueil).
            btn.Content = used ? (nav.FromSetup ? "Continuer la configuration  →" : "C'est bon : retour") : "Utiliser cette version";
            btn.IsEnabled = !busy;
            F<TextBlock>("UpdStatus").Text = used ? $"Installée et utilisée (dossier « {inst.Folder} »)." : $"Déjà installée dans « {inst.Folder} ».";
        }
        else
        {
            btn.Content = "Installer";
            btn.IsEnabled = !busy;
            F<TextBlock>("UpdStatus").Text = "";
        }
    }

    async Task OnInstall()
    {
        var rel = shown ?? latest;
        if (rel == null || busy) return;
        var inst = InstalledOf(rel);
        if (inst != null && cur != null && inst.Dir == cur.Dir)
        {
            Back(); RefreshAll();
            return;
        }
        if (inst != null) { SelectInstall(inst); FillUpdatePage(); return; }
        if (Running) { F<TextBlock>("UpdStatus").Text = "Ferme le jeu avant d'installer."; return; }
        busy = true; RefreshPlay();
        F<Button>("UpdInstall").IsEnabled = false;
        var prog = new Progress<(int pct, string msg)>(p => { F<ProgressBar>("UpdBar").Value = p.pct; F<TextBlock>("UpdStatus").Text = p.msg; });
        try
        {
            var ni = await Ops.InstallRelease(rel, Root, cur, Ops.CheckGame(cfg.GameExe) == null ? cfg.GameExe : null, cfg, prog);
            busy = false;
            installs = Install.Scan(Root);
            SelectInstall(installs.First(i => i.Dir == ni.Dir));
            // Les messages de progression arrivent en differe : on les laisse passer avant le message final.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            FillUpdatePage();
            F<TextBlock>("UpdStatus").Text = $"Prêt : {rel.Tag} est installée et c'est maintenant la version utilisée."
                + (rel.FullShaderRebuild ? " Le premier lancement recompile les shaders." : "");
        }
        catch (Exception ex)
        {
            busy = false;
            F<TextBlock>("UpdStatus").Text = "Échec : " + ex.Message;
            F<Button>("UpdInstall").IsEnabled = true;
        }
        RefreshAll();
        if (nav.Current == Page.Setup) RefreshSetup(); // revenu a l'assistant pendant le telechargement
    }

    void SelectInstall(Install i)
    {
        cur = i; cfg.Current = i.Folder;
        PickLatest();
        cfg.Save();
        RefreshAll();
    }

    // ---------------- Reglages
    TextBlock Section(string title)
    {
        var t = new TextBlock { Text = title, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0xA8)), Margin = new Thickness(0, 18, 0, 8), FontWeight = FontWeights.SemiBold };
        Target.Children.Add(t);
        return t;
    }

    TextBlock Muted(string text, Panel into, double top = 0)
    {
        var t = new TextBlock { Text = text, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x93, 0xA8)), Margin = new Thickness(0, top, 0, 0) };
        into.Children.Add(t);
        return t;
    }

    WrapPanel Pills(string group, (string id, string label)[] items, Action<string> onPick, Panel into = null)
    {
        var w = new WrapPanel();
        var list = new List<RadioButton>();
        foreach (var (id, label) in items)
        {
            var rb = new RadioButton { Content = label, Tag = id, GroupName = group, Style = (Style)root.FindResource("Pill") };
            rb.Checked += (s, e) => { if (!syncing) onPick(id); };
            list.Add(rb); w.Children.Add(rb);
        }
        groups[group] = list;
        (into ?? Target).Children.Add(w);
        return w;
    }

    void SetPills(string group, string id)
    {
        syncing = true;
        foreach (var rb in groups[group]) rb.IsChecked = (string)rb.Tag == id;
        syncing = false;
    }

    void Row(string key, string label, string help, Action<bool> onChange)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 14 });
        if (help != null) { var h = Muted(help, sp, 2); h.TextWrapping = TextWrapping.Wrap; }
        g.Children.Add(sp);
        var cb = new CheckBox { Style = (Style)root.FindResource("Switch") };
        Grid.SetColumn(cb, 1);
        cb.Checked += (s, e) => { if (!syncing) onChange(true); };
        cb.Unchecked += (s, e) => { if (!syncing) onChange(false); };
        g.Children.Add(cb);
        switches[key] = cb;
        Target.Children.Add(g);
    }

    Grid PathRow(out TextBlock line, out TextBlock check, string button, Action onClick)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        check = new TextBlock { FontSize = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        line = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        var b = new Button { Content = button, Style = (Style)root.FindResource("Btn"), Margin = new Thickness(10, 0, 0, 0) };
        b.Click += (s, e) => onClick();
        Grid.SetColumn(line, 1); Grid.SetColumn(b, 2);
        g.Children.Add(check); g.Children.Add(line); g.Children.Add(b);
        Target.Children.Add(g);
        return g;
    }

    void BuildSettings()
    {
        var setPanel = F<StackPanel>("SetPanel");
        launcherPanel = new StackPanel();
        scarlettPanel = new StackPanel { Visibility = Visibility.Collapsed };
        Target = setPanel;
        setPanel.Children.Add(new TextBlock { Text = "Réglages", FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) });
        Pills("tab", new[] { (nameof(Tab.Launcher), "🛠  Installation et outils"), (nameof(Tab.Scarlett), "Scarlett") }, id => ShowTab((Tab)Enum.Parse(typeof(Tab), id)));
        tabDesc = Muted("", setPanel, 2);
        tabDesc.TextWrapping = TextWrapping.Wrap;
        tabDesc.Margin = new Thickness(0, 2, 0, 10);
        freezeNote = new TextBlock
        {
            Text = "🔒  Le jeu est lancé : les réglages sont verrouillés jusqu'à sa fermeture. Pour changer quelque chose en jouant, utilise F10 dans le jeu.",
            FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54)),
        };
        setPanel.Children.Add(freezeNote);
        SetTabDesc(Tab.Launcher);
        setPanel.Children.Add(launcherPanel);
        setPanel.Children.Add(scarlettPanel);
        SetPills("tab", nameof(Tab.Launcher)); // un seul onglet visible a l'ouverture

        // ---- Onglet de larp
        Target = launcherPanel;
        var panel = launcherPanel;
        Section("JEU");
        PathRow(out gameLine, out gameCheck, "Parcourir…", PickGame);

        Section("VERSIONS DE LARP");
        PathRow(out rootLine, out _, "Dossier…", PickRoot);
        versionList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(versionList);

        // Seulement ce que le menu du jeu (F10) ne peut pas changer : ce sont des options de lancement de larp.
        Section("CONSOLE");
        Muted("Series S demande moins de mémoire à ta carte graphique, pour une image un peu moins fine.", panel, 2);
        Pills("console", new[] { ("x", "Series X"), ("s", "Series S") }, id => { cfg.SeriesS = id == "s"; ConsoleChanged(); });
        startPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(startPanel);

        // ---- Onglet Scarlett : ce qui vaut pour tous les moteurs
        Target = scarlettPanel;
        panel = scarlettPanel;
        Section("CARTE GRAPHIQUE");
        gpuLine = Muted("", panel);
        gpuLine.Margin = new Thickness(0, 0, 0, 8);
        Pills("gpu", new[] { ("auto", "Auto (détectée)"), ("amd", "AMD"), ("nvidia", "NVIDIA") }, id =>
        {
            cfg.Gpu = id;
            gpu = SelectGpu(id);
            pcProfile = null;
            ChooseStart();
            cfg.Save(); RefreshAll(); _ = CheckUpdates();
        });

        Section("LAUNCHER");
        var sg = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        sg.ColumnDefinitions.Add(new ColumnDefinition());
        sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        selfLine = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        selfAction = new Button { Style = (Style)root.FindResource("Btn"), Margin = new Thickness(10, 0, 0, 0) };
        selfAction.Click += async (s, e) => await OnSelfUpdate();
        Grid.SetColumn(selfAction, 1);
        sg.Children.Add(selfLine); sg.Children.Add(selfAction);
        panel.Children.Add(sg);
        Muted("Mises à jour du launcher depuis github.com/" + SelfUpdate.Repo + ".", panel, 2);
    }

    void ConsoleChanged() { cfg.Save(); RefreshSettings(); RefreshHome(); }

    // options.ini de larp : ces reglages passent avant ceux du menu du jeu, ou n'y sont pas.
    void RefreshStartOptions()
    {
        startPanel.Children.Clear();
        if (cur == null) return;
        var file = Path.Combine(cur.Dir, "options.ini");
        Target = startPanel;
        GameRow(StartOption(file, "frame_rate", "Images par seconde visées", "30 = comme sur la console. Passe avant la limite du menu F10.", "60", "30", "40", "60"));
        if (Vendor == "amd" && Ops.ReadFlat(file, "fsr_fg_version") != null)
            GameRow(StartOption(file, "fsr_fg_version", "Version de la génération d'images FSR", "Par défaut : la plus récente du pilote. Essaie 3.1 si ça plante sur une RX 9000.", "default", "default", "3.1"));
        // Posee par une ancienne version de Scarlett, ou a la main : de quoi l'enlever.
        var budget = Ops.ReadFlat(file, "stream_budget");
        if (!string.IsNullOrEmpty(budget) && budget != "default")
            GameRow(StartOption(file, "stream_budget", "Mémoire limitée pour les textures (Mo)", "Évite de saturer une petite carte. Si des routes ou des textures manquent, reviens à « Par défaut ».", "default", "default"));
    }

    void GameRow(Ops.GameOption o)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 2, 0, 10) };
        sp.Children.Add(new TextBlock { Text = o.Label, FontSize = 14 });
        Muted(o.Help + " Au prochain démarrage.", sp, 2);
        var w = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var v in o.Values)
        {
            var rb = new RadioButton { Content = ShowValue(o.Key, v), GroupName = "start_" + o.Key, Style = (Style)root.FindResource("Pill"), IsChecked = v == o.Value };
            rb.Checked += (s, e) => { if (!syncing) SetGameValue(o, v); };
            w.Children.Add(rb);
        }
        sp.Children.Add(w);
        Target.Children.Add(sp);
    }

    void SetGameValue(Ops.GameOption o, string v)
    {
        if (Running) { RefreshSettings(); return; }
        try
        {
            Ops.WriteFlat(o.File, o.Key, v);
            o.Value = v;
        }
        catch (Exception ex) { Error(ex.Message); }
    }


    void RefreshSettings()
    {
        RefreshExtras();
        bool run = Running;
        gpuLine.Text = $"Détectée : {gpu.Name}" + (gpu.VramGb > 0 ? $"  ·  {Math.Round(gpu.VramGb)} Go" : "") + $"  ·  versions {(Vendor == "amd" ? "AMD" : Vendor == "nvidia" ? "NVIDIA" : "non prises en charge")}";
        SetPills("gpu", cfg.Gpu);

        var gerr = Ops.CheckGame(cfg.GameExe);
        gameCheck.Text = gerr == null ? "✓" : "✕";
        gameCheck.Foreground = new SolidColorBrush(gerr == null ? Color.FromRgb(0x6B, 0xE0, 0x9E) : Color.FromRgb(0xFF, 0x6B, 0x6B));
        gameLine.Text = gerr == null ? cfg.GameExe : gerr;
        gameLine.ToolTip = cfg.GameExe;

        rootLine.Text = Root; rootLine.ToolTip = Root;
        versionList.Children.Clear();
        var list = new List<RadioButton>();
        foreach (var i in installs)
        {
            var rb = new RadioButton { Style = (Style)root.FindResource("Pill"), GroupName = "ver", Tag = i.Folder, IsEnabled = !run && !busy, HorizontalAlignment = HorizontalAlignment.Stretch };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = i.Label, FontSize = 13, Foreground = rb.Foreground });
            sp.Children.Add(new TextBlock { Text = (i.LastPlayed > DateTime.MinValue ? "Dernière partie : " + i.LastPlayed.ToString("dd/MM HH:mm") + "  ·  " : "") + (releases.FirstOrDefault(r => Release.Same(r.Tag, i.Tag)) is Release rk ? "Version " + rk.Kind.ToLowerInvariant() : i.Tag), FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x83, 0x98)), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
            rb.Content = sp;
            rb.IsChecked = cur != null && i.Dir == cur.Dir;
            var inst = i;
            rb.Checked += (s, e) => { if (!syncing && (cur == null || inst.Dir != cur.Dir)) SelectInstall(inst); };
            versionList.Children.Add(rb);
        }
        if (installs.Count == 0) Muted("Aucune version de larp dans ce dossier.", versionList);
        if (run) Muted("Ferme le jeu pour changer de version.", versionList);

        SetPills("console", cfg.SeriesS ? "s" : "x");
        RefreshStartOptions();
    }

    void PickGame()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Sélectionne game_scarlett_master.exe (dans le dossier du jeu)",
            Filter = "Jeu (game_scarlett_master.exe)|game_scarlett_master.exe|Tous les .exe|*.exe",
        };
        if (File.Exists(cfg.GameExe)) dlg.InitialDirectory = Path.GetDirectoryName(cfg.GameExe);
        if (dlg.ShowDialog(this) != true) return;
        var pick = dlg.FileName;
        var err = Ops.CheckGame(pick);
        if (err != null)
        {
            // Erreur classique : un .exe copie a cote du dossier du jeu au lieu de celui qui est dedans.
            var near = Ops.FindGameNear(pick);
            if (near == null) { MessageBox.Show(err + "\n\n" + Ops.GameLayoutHelp, "Scarlett Launcher", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            var ok = MessageBox.Show($"Ce .exe n'est pas dans le dossier du jeu : les fichiers du jeu (.rpf, MicrosoftGame.Config) ne sont pas à côté de lui.\n\nLe bon a été trouvé ici :\n{near}\n\nUtiliser celui-là ?",
                "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ok != MessageBoxResult.Yes) return;
            pick = near;
        }
        cfg.GameExe = pick; cfg.Save();
        foreach (var i in installs) { try { Ops.WriteGameDir(i, cfg.GameExe); } catch { } }
        RefreshAll();
    }

    void PickRoot()
    {
        // Ces moteurs sont dans ce dossier (WingVIn avec ses sauvegardes) : pas pendant qu'ils servent.
        if (SelfUpdating.FirstOrDefault(g => g.LauncherOpen || g.GameOpen) is GuestEngine busy) { MessageBox.Show($"Ferme {busy.Name} avant de changer de dossier.", "Scarlett Launcher"); return; }
        var wingvin = WingVin;
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Dossier qui contient tes versions de larp (chaque version = un dossier avec bin\\larp.exe)", SelectedPath = Root };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        cfg.VersionsRoot = Config.Rel(dlg.SelectedPath);
        if (wingvin.Installed && !WingVin.Installed)
            MessageBox.Show($"WingVIn reste dans l'ancien dossier, avec tes sauvegardes WingVIn :\n{wingvin.Folder}\n\nPour le retrouver dans Scarlett, déplace ce dossier dans :\n{Root}", "Scarlett Launcher");
        LoadInstalls();
        cfg.Save();
        RefreshAll();
        FillUpdatePage(); RefreshUpdPill();
    }

    void SavesAside()
    {
        if (cur == null) return;
        if (Running) { MessageBox.Show("Ferme le jeu d'abord.", "Scarlett Launcher"); return; }
        var ok = MessageBox.Show($"Mettre de côté les saves de « {cur.Folder} » ?\n\nLe jeu repartira d'une nouvelle partie. Les saves sont déplacées (pas supprimées) dans un dossier « saves-mises-de-cote-… » de cette version. Tes réglages restent.",
            "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        try
        {
            LarpSavesChosen();
            var dest = Ops.SetSavesAside(cur);
            MessageBox.Show(dest == null ? "Aucune save à mettre de côté." : "Saves déplacées dans :\n" + dest, "Scarlett Launcher");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Scarlett Launcher : erreur"); }
    }
}

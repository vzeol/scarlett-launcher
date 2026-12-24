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
                foreach (var page in new[] { "Choice", "Home", "Upd", "Journal", "Troubleshoot", "Setup", "Set" })
                {
                    w.ShowPage(page);
                    await Task.Delay(300);
                    if (page == "Set") w.SizeToContentForCapture();
                    await Task.Delay(300);
                    w.Capture(Path.Combine(args[1], page + ".png"));
                    if (page == "Upd") { w.CaptureVersionList(Path.Combine(args[1], "UpdVersions.png")); w.CaptureAsk(Path.Combine(args[1], "Ask.png")); w.CaptureCrashAsk(Path.Combine(args[1], "CrashNvidia12.png"), "nvidia", 12); w.CaptureCrashAsk(Path.Combine(args[1], "CrashNvidia8.png"), "nvidia", 8); w.CaptureCrashAsk(Path.Combine(args[1], "CrashAmd16.png"), "amd", 16); }
                }
                w.ShowTab("launcher");
                await Task.Delay(300);
                w.SizeToContentForCapture();
                await Task.Delay(300);
                w.Capture(Path.Combine(args[1], "SetLauncher.png"));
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
        // Deja ouvert (souvent range a cote de l'heure pendant VODKA) : on ramene sa fenetre au lieu d'un message.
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
    <Style x:Key='Pill' TargetType='RadioButton'>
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
    <Style x:Key='Link' TargetType='Button'>
      <Setter Property='Foreground' Value='#9A93A8'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FontSize' Value='13'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <ContentPresenter x:Name='c'/>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='#FFFFFF'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ScrollBar'>
      <Setter Property='Width' Value='6'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
          <Border CornerRadius='3' Background='#4A4358'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='TextBlock'><Setter Property='Foreground' Value='#EDE8F5'/><Setter Property='TextWrapping' Value='Wrap'/></Style>
  </Border.Resources>
  <Grid>
    <Grid.RowDefinitions><RowDefinition Height='40'/><RowDefinition Height='*'/></Grid.RowDefinitions>

    <Grid x:Name='TitleBar' Background='#110E16'>
      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='14,0,0,0'>
        <Image x:Name='TitleIcon' Width='18' Height='18' Margin='0,0,8,0'/>
        <TextBlock Text='Scarlett Launcher' Foreground='#9A93A8' FontSize='13'/>
      </StackPanel>
      <StackPanel x:Name='VodkaNav' Orientation='Horizontal' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'>
        <Button x:Name='VodkaBack' Style='{StaticResource Btn}' Content='←  Retour au menu' Padding='12,5'/>
        <Button x:Name='VodkaSeparate' Style='{StaticResource Link}' Content='Ouvrir séparément' Margin='20,0,0,0'/>
      </StackPanel>
      <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
        <Button x:Name='MinBtn' Style='{StaticResource Link}' Width='44' FontSize='15' Content='–'/>
        <Button x:Name='MaxBtn' Style='{StaticResource Link}' Width='44' FontSize='13' Content='☐'/>
        <Button x:Name='CloseBtn' Style='{StaticResource Link}' Width='44' FontSize='15' Content='✕'/>
      </StackPanel>
    </Grid>

    <!-- Accueil -->
    <Grid x:Name='Home' Grid.Row='1' Margin='28,10,28,20'>
      <Grid.RowDefinitions><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <StackPanel VerticalAlignment='Center'>
        <TextBlock Text='SCARLETT' FontSize='64' FontWeight='Black' HorizontalAlignment='Center' TextWrapping='NoWrap' TextOptions.TextFormattingMode='Ideal'>
          <TextBlock.Foreground><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
            <GradientStop Color='#FF4F8B' Offset='0'/><GradientStop Color='#FF9E3D' Offset='1'/></LinearGradientBrush></TextBlock.Foreground>
        </TextBlock>
        <TextBlock x:Name='SubLine' Foreground='#9A93A8' FontSize='13' HorizontalAlignment='Center' TextAlignment='Center' Margin='0,0,0,18'/>
        <StackPanel Orientation='Horizontal' HorizontalAlignment='Center' Margin='0,0,0,26'>
          <Button x:Name='EngBtn' Style='{StaticResource Btn}' Background='#221D2C' Padding='12,5' Margin='0,0,8,0' ToolTip='Choisir le moteur : larp (AMD) ou VODKA (NVIDIA)'><TextBlock x:Name='EngPill' Foreground='#C9C2D6' FontSize='12'/></Button>
          <Button x:Name='VerBtn' Style='{StaticResource Btn}' Background='#221D2C' Padding='12,5' Margin='0,0,8,0' ToolTip='Changer de version de larp'><TextBlock x:Name='VerPill' Foreground='#C9C2D6' FontSize='12'/></Button>
          <Button x:Name='UpdPill' Style='{StaticResource Btn}' Padding='12,5' FontSize='12' Background='#2A2436'/>
        </StackPanel>
        <Button x:Name='PlayBtn' Style='{StaticResource Btn}' Width='280' Height='62' FontSize='20' FontWeight='SemiBold' Foreground='White'>
          <Button.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,0'>
            <GradientStop Color='#FF4F8B' Offset='0'/><GradientStop Color='#FF7A5C' Offset='1'/></LinearGradientBrush></Button.Background>
        </Button>
        <TextBlock x:Name='Status' Foreground='#9A93A8' FontSize='13' HorizontalAlignment='Center' TextAlignment='Center' TextWrapping='Wrap' Margin='0,14,0,0' MaxWidth='440'/>
        <Button x:Name='CrashBtn' Style='{StaticResource Btn}' Content='Voir le diagnostic' Visibility='Collapsed'
                HorizontalAlignment='Center' Margin='0,10,0,0'/>
        <TextBlock Foreground='#6F6880' FontSize='12' HorizontalAlignment='Center' TextAlignment='Center' Margin='0,10,0,0' MaxWidth='440' TextWrapping='Wrap' Text='En jeu, appuie sur F10 pour ouvrir le menu de larp : graphismes, touches du clavier, manette et plus.'/>
        <Border x:Name='SpecCard' Background='#1A1622' CornerRadius='10' Padding='18,12' Margin='0,22,0,0' HorizontalAlignment='Center'/>
      </StackPanel>
      <Grid Grid.Row='1'>
        <Button x:Name='LogsBtn' Style='{StaticResource Link}' HorizontalAlignment='Left' Content='Journal et rapport de bug'/>
        <Button x:Name='SelfBtn' Style='{StaticResource Link}' HorizontalAlignment='Center' FontSize='12'/>
        <Button x:Name='SetBtn' Style='{StaticResource Link}' HorizontalAlignment='Right' Content='Réglages ⚙'/>
      </Grid>
    </Grid>

    <!-- Choix du moteur (au demarrage) -->
    <Grid x:Name='Choice' Grid.Row='1' Margin='28,10,28,20' Visibility='Collapsed'>
      <StackPanel VerticalAlignment='Center'>
        <TextBlock Text='SCARLETT' FontSize='64' FontWeight='Black' HorizontalAlignment='Center' TextWrapping='NoWrap' TextOptions.TextFormattingMode='Ideal' Margin='0,0,0,14'>
          <TextBlock.Foreground><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
            <GradientStop Color='#FF4F8B' Offset='0'/><GradientStop Color='#FF9E3D' Offset='1'/></LinearGradientBrush></TextBlock.Foreground>
        </TextBlock>
        <StackPanel x:Name='ChoicePanel'/>
        <Button x:Name='ChoiceBack' Style='{StaticResource Btn}' Content='←  Retour au menu'
                HorizontalAlignment='Center' Margin='0,18,0,0' Padding='18,8'/>
      </StackPanel>
    </Grid>

    <Border x:Name='VodkaPage' Grid.Row='1' Visibility='Collapsed'/>

    <!-- Mise a jour -->
    <Grid x:Name='Upd' Grid.Row='1' Margin='28,14,28,20' Visibility='Collapsed'>
      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <StackPanel x:Name='UpdHead'>
        <Button x:Name='UpdBack' Style='{StaticResource Link}' HorizontalAlignment='Left' Content='← Retour' Margin='0,0,0,14'/>
        <TextBlock x:Name='UpdTitle' FontSize='20' FontWeight='SemiBold'/>
        <TextBlock x:Name='UpdSub' Foreground='#9A93A8' FontSize='12' Margin='0,4,0,12'/>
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
    readonly Dictionary<string, TextBlock> helps = new();
    CpuInfo cpu;
    TextBlock cpuLine;

    // Textes d'aide de la section Performance, selon le processeur et la carte detectes.
    void RefreshPerfHelp()
    {
        if (cpuLine == null || cpu == null) return;
        cpuLine.Text = $"Ton processeur : {cpu.Name}  ·  {cpu.Cores} cœurs, {cpu.Threads} threads";
        var orange = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54));
        var muted = new SolidColorBrush(Color.FromRgb(0x9A, 0x93, 0xA8));

        var hc = helps["cores"];
        if (cpu.CoresTitleOk) { hc.Text = $"Conseillé avec tes {cpu.Cores} cœurs : chaque cœur de la console a le sien, plus d'images par seconde."; hc.Foreground = muted; }
        else { hc.Text = $"Déconseillé : il faut au moins 8 cœurs, ton processeur en a {cpu.Cores}. larp répartit mieux le jeu tout seul."; hc.Foreground = cfg.CoresTitle ? orange : muted; }

        var hf = helps["fast"];
        if (Vendor == "amd") { hf.Text = $"Déconseillé sur carte AMD : larp se limite exprès à 8 threads car le compilateur du pilote AMD peut planter avec plus. Si tu l'actives quand même : {cpu.FastThreads} threads."; hf.Foreground = cfg.FastCompile ? orange : muted; }
        else if (!CpuInfo.FastCompileOk(Vendor, cpu)) { hf.Text = $"Peu utile avec {cpu.Threads} threads : le gain est faible et le jeu peut ramer pendant la compilation."; hf.Foreground = muted; }
        else { hf.Text = $"Conseillé : compile les shaders avec {cpu.FastThreads} threads au lieu de 8, moins d'attente au premier lancement."; hf.Foreground = muted; }
    }
    TextBlock gameLine, gameCheck, rootLine, presetDesc, gpuLine, gameNote;
    StackPanel launcherPanel, gamePanel, hardwarePanel, f10Panel;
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
        // Meme proposition sur l'ecran de choix (le bouton du bas n'est que sur l'accueil).
        if (choiceSelf != null)
        {
            choiceSelf.Content = home.Content;
            choiceSelf.Visibility = upd || selfBusy ? Visibility.Visible : Visibility.Collapsed;
            choiceSelf.IsHitTestVisible = upd && !selfBusy;
        }
        if (selfLine == null) return;
        selfLine.Text = $"Version {V(SelfUpdate.Current)}  ·  " + (selfError != null ? selfError : upd ? $"{selfInfo.Tag} disponible" : selfInfo == null ? "vérification…" : "à jour");
        selfLine.Foreground = upd ? orange : new SolidColorBrush(Color.FromRgb(0xED, 0xE8, 0xF5));
        selfAction.Content = selfBusy ? "Téléchargement…" : upd ? "Mettre à jour" : "Vérifier";
        selfAction.IsEnabled = !selfBusy;
    }

    async Task OnSelfUpdate(bool confirmed = false)
    {
        if (selfBusy) return;
        // Pas pendant l'installation de VODKA : la mise a jour ferme le launcher et la couperait.
        if (vodkaInstalling) { if (choiceNote != null) choiceNote.Text = "Attends la fin de l'installation de VODKA pour mettre à jour le launcher."; return; }
        if (!SelfUpdate.IsNewer(selfInfo)) { selfLine.Text = "Vérification…"; await CheckSelf(); if (!SelfUpdate.IsNewer(selfInfo)) return; }
        if (vodkaInstalling) return; // l'installation de VODKA a pu commencer pendant la verification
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

    string Vendor => cfg.Gpu == "auto" ? gpu.Vendor : cfg.Gpu;
    string UpscalerName => Vendor == "nvidia" ? "DLSS" : "FSR";
    string Root => Config.Abs(cfg.VersionsRoot);
    bool Running => !Ops.Preparing && (Ops.Larps().Length > 0 || (gameProc != null && !gameProc.HasExited));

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
        F<Button>("SetBtn").Click += (s, e) =>
        {
            Show("Set");
            if (hardwarePanel.Visibility == Visibility.Visible) RefreshSupportTab();
        };
        F<Button>("SetBack").Click += (s, e) => { Show("Home"); RefreshHome(); };
        F<Button>("UpdBack").Click += (s, e) =>
        {
            if (cameFromSetup) { cameFromSetup = false; Show("Setup"); RefreshSetup(); }
            else Show("Home");
        };
        F<Button>("LogsBtn").Click += (s, e) => { Show("Journal"); RefreshJournal(true); };
        F<Button>("PlayBtn").Click += async (s, e) => await OnPlay();
        F<Button>("UpdPill").Click += (s, e) => OnUpdPill();
        F<Button>("UpdInstall").Click += async (s, e) => await OnInstall();
        F<Button>("UpdDetailsBtn").Click += (s, e) => SetDetails(!detailsOpen);
        F<Button>("VerBtn").Click += (s, e) => ShowVersionMenu();
        F<Button>("EngBtn").Click += (s, e) => { if (!Running) ShowChoice(); };
        F<Button>("ChoiceBack").Click += (s, e) =>
        {
            if (vodkaInstalling || selfBusy || vodkaOpening) return;
            userChose = true;
            Show("Home");
            RefreshHome();
        };

        F<Button>("VodkaBack").Click += (s, e) => { Show("Home"); RefreshHome(); };
        F<Button>("VodkaSeparate").Click += (s, e) => { LeaveVodka(); ToTray(); };
        Closing += (s, e) => ReleaseVodkaWindow();

        cfg = Config.Load();
        gpuAdapters = GpuInfo.DetectAll();
        gpu = GpuInfo.Select(gpuAdapters, cfg.Gpu);
        cpu = CpuInfo.Detect();
        LoadInstalls();
        // Premier lancement : options de performance selon le processeur et la carte de la personne,
        // sauf si une installation existante a deja ses reglages (repris juste apres).
        if (cfg.IsNew) cpu.ApplyRecommended(cfg, Vendor);
        if (cur != null && !cfg.Imported) { Ops.ImportFrom(cur, cfg); cfg.Imported = true; }
        if (Ops.CheckGame(cfg.GameExe) != null)
            foreach (var i in installs.Prepend(cur).Where(i => i != null))
            {
                var g = Ops.GameDirOf(i);
                if (g != null && Ops.CheckGame(g) == null) { cfg.GameExe = g; break; }
            }
        if (cur != null) Ops.ReadGraphicsInto(cur, cfg);
        if (cfg.Preset == "") AutoPresetIfNew();
        MigrateOldPresets();
        SeedWarmedModes();
        cfg.Save();
        InitWindow();
        FixShortcut();

        BuildSettings();
        BuildExtras();
        BuildTroubleshooting();
        BuildVersionPicker();
        RefreshSelf();
        RefreshAll();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (s, e) => Tick();
        timer.Start();
        F<Button>("SelfBtn").Click += async (s, e) => await OnSelfUpdate();
        Loaded += async (s, e) => {
            if (Program.Capturing) { if (NeedsSetup) { Show("Setup"); RefreshSetup(); } }
            // Maj enfoncee au demarrage : l'ecran de choix revient, meme si un choix est retenu.
            else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) ShowChoice();
            // Choix VODKA retenu : Scarlett cherche d'abord sa propre mise a jour, avant d'ouvrir VODKA
            // (jamais pendant une partie). Une mise a jour le redemarre, et VODKA s'ouvre ensuite.
            // (VODKA desinstalle entre-temps : on montre l'ecran de choix plutot que de le retelecharger sans clic.)
            // VODKA n'a pas besoin d'une version de larp : ce cas passe avant l'installation de larp.
            else if (cfg.Engine == "vodka" && Vodka.Installed) { ShowChoice(); await CheckSelf(); await MaybeAutoUpdate(); if (selfBusy) return;
                // Mise a jour du launcher dispo mais pas automatique : on reste sur l'ecran de choix pour qu'elle se voie.
                // (Une version que la personne a choisi d'ignorer ne bloque pas.)
                if (SelfUpdate.IsNewer(selfInfo) && cfg.IgnoredSelf != selfInfo.Tag) { await CheckUpdates(); return; }
                // Pendant la verification, la personne a pu choisir elle-meme (larp, ou VODKA) : on ne fait rien de plus.
                if (userChose || vodkaInstalling) { await CheckUpdates(); return; }
                OpenVodka(true, byUser: false); return; }
            // Choix larp retenu : accueil, ou installation de larp s'il manque quelque chose.
            else if (cfg.Engine == "larp") { if (NeedsSetup) { Show("Setup"); RefreshSetup(); } }
            // Sinon l'ecran de choix d'abord, meme sans larp installe (un joueur NVIDIA peut n'avoir besoin que de VODKA).
            else ShowChoice();
            await CheckSelf(); await MaybeAutoUpdate(); await CheckUpdates(); await StartupNotices(); };
    }

    void LoadInstalls()
    {
        installs = Install.Scan(Root);
        cur = installs.FirstOrDefault(i => i.Folder == cfg.Current) ?? installs.FirstOrDefault();
        cfg.Current = cur?.Folder ?? "";
    }

    public void ShowTab(string id)
    {
        SetPills("tab", id);
        EndCapture(null);
        gamePanel.Visibility = id == "game" ? Visibility.Visible : Visibility.Collapsed;
        keysPanel.Visibility = id == "keys" ? Visibility.Visible : Visibility.Collapsed;
        launcherPanel.Visibility = id == "launcher" ? Visibility.Visible : Visibility.Collapsed;
        hardwarePanel.Visibility = id == "hardware" ? Visibility.Visible : Visibility.Collapsed;
        SetTabDesc(id);
        if (id == "game") RebuildGame();
        if (id == "keys") RebuildKeys();
        if (id == "hardware") { hardwareStatus.Text = ""; RefreshSupportTab(); }
    }

    TextBlock tabDesc;
    void SetTabDesc(string id)
    {
        if (tabDesc == null) return;
        tabDesc.Text = id == "game"
            ? "Ce que tu vois : qualité de l'image, fluidité et affichage. Les mêmes réglages que le menu F10 en jeu, qui permet aussi de changer les touches, la manette et le reste en jouant."
            : id == "keys"
            ? "Les touches du clavier et de la souris, et la caméra à la souris. Les mêmes que F10 → Controls en jeu ; elles changent au prochain démarrage du jeu. Les boutons de la manette, eux, ne se changent pas."
            : id == "hardware"
            ? "Retrouve les solutions du guide larp et les réglages conseillés pour ton matériel."
            : "Ce qui fait marcher le jeu sur ton PC : carte graphique, emplacement du jeu, versions de larp, manette, performance, sauvegardes et mises à jour.";
    }

    public void ShowPage(string page)
    {
        if (page == "Troubleshoot") { OpenTroubleshooting(); return; }
        if (page == "Choice") BuildChoice();
        if (page == "Upd") FillUpdatePage();
        if (page == "Journal") RefreshJournal(true);
        if (page == "Setup") RefreshSetup();
        if (page == "Set") { ShowTab("game"); RefreshPad(); }
        Show(page);
    }

    public void SizeToContentForCapture()
    {
        var sv = F<ScrollViewer>("Set");
        Height = 40 + F<StackPanel>("SetPanel").ActualHeight + 40;
        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        UpdateLayout();
    }

    public void Capture(string path)
    {
        UpdateLayout();
        var rtb = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }

    void Show(string page)
    {
        var embedding = page == "VodkaPage";
        F<StackPanel>("VodkaNav").Visibility = embedding ? Visibility.Visible : Visibility.Collapsed;
        if (vodkaHost != null)
        {
            MinWidth = embedding ? 820 : menuMinWidth;
            MinHeight = embedding ? 600 : menuMinHeight;
        }
        foreach (var p in new[] { "Home", "Choice", "Upd", "Set", "Journal", "Setup", "VodkaPage" }) F<FrameworkElement>(p).Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- Accueil
    void RefreshAll() { RefreshHome(); RefreshSettings(); RebuildGame(); }

    void RefreshHome()
    {
        var console = cfg.SeriesS ? "Xbox Series S" : "Xbox Series X";
        F<TextBlock>("SubLine").Text = $"{gpu.Name}  ·  {console}  ·  {PresetLabel(cfg.Preset)}";
        BuildSpecCard();
        F<TextBlock>("EngPill").Text = "←  Changer de moteur";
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
        var crash = CurrentCrash;
        if (crash != null)
        {
            st.Text = "Dernier lancement : " + Help[crash.Kind].title.Substring(0, 1).ToLowerInvariant() + Help[crash.Kind].title.Substring(1);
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
        foreach (var p in new FrameworkElement[] { gamePanel, keysPanel, launcherPanel, F<Button>("VerBtn"), F<Button>("EngBtn"), F<StackPanel>("UpdHead") })
            if (p != null) { p.IsEnabled = !r; p.Opacity = r ? 0.5 : 1; }
        if (r || !busy) F<Button>("UpdInstall").IsEnabled = !r;
        if (freezeNote != null) freezeNote.Visibility = r ? Visibility.Visible : Visibility.Collapsed;
        var vb = F<Button>("VerBtn");
        vb.ToolTip = r ? "Ferme le jeu pour changer de version." : null;
        ToolTipService.SetShowOnDisabled(vb, true);
    }

    void Tick()
    {
        bool r = Running;
        if (r || r != wasRunning) RefreshPlay();
        if (r != wasRunning) { OnRunningChanged(r); wasRunning = r; RefreshSettings(); RebuildGame(); RebuildKeys(); Freeze(r); }
        if (vodkaHost != null)
        {
            if (!vodkaHost.Attached)
            {
                bool wasVisible = F<Border>("VodkaPage").IsVisible;
                ReleaseVodkaWindow();
                if (wasVisible) ShowChoice();
            }
            else if (F<Border>("VodkaPage").IsVisible && vodkaHost.Minimized)
            {
                WindowState = WindowState.Minimized;
                vodkaHost.Restore();
            }
            else if (F<Border>("VodkaPage").IsVisible && vodkaHost.Maximized)
            {
                vodkaHost.Restore();
                WindowState = WindowState.Maximized;
            }
        }
        VodkaTick(r);
        if (F<FrameworkElement>("Journal").Visibility == Visibility.Visible && r) RefreshJournal(false);
        if (!r) _ = CollectCrash();
        if (!r && pendingProposal != null && !askOpen && !busy) { var c = pendingProposal; pendingProposal = null; _ = ProposeCrashFix(c); }
    }

    async Task OnPlay()
    {
        if (nvProfileBusy) return;
        if (!Running && Process.GetProcessesByName("vodka").Length > 0) { Error("Le jeu tourne déjà avec VODKA : ferme-le avant de lancer larp."); return; }
        if (!Running)
        {
            crashAsked = false;
            await CollectCrash();
            if (crashAsked) return; // la fenetre apres crash vient de s'afficher : on ne lance pas dans la foulee
        }
        if (Running)
        {
            await CloseGameNicely();
            return;
        }
        if (cur == null) { Show("Upd"); await CheckUpdates(); return; }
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
            // Retour de VODKA : sa sauvegarde revient si elle est plus recente. Si la copie echoue, l'ancienne
            // est restee en place (echange par renommage) : on demande avant de lancer quand meme.
            if (!CarrySavesFromVodka()) return;
            Ops.WriteGameDir(cur, cfg.GameExe);
            Ops.WriteEnvBlock(cur, cfg);
            Ops.ApplyGraphics(cur, cfg, Vendor);
            ApplyPresetExtras();
            ArchiveLastSession(cur);
            log = new Ops.LogState { After = DateTime.Now.AddSeconds(-2) };
            launchKey = ModeKey; launchedAt = DateTime.Now;
            var run = new LarpRun(cur, Vendor);
            bool useTest = string.Equals(queuedRepairDir, cur.Dir, StringComparison.OrdinalIgnoreCase);
            gameProc = Ops.Launch(cur, cfg.SeriesS, run, useTest ? queuedRepair : default);
            cfg.LastEngine = "larp"; cfg.Save();
            lastRun = run;
            lastCrash = null;
            F<Button>("CrashBtn").Visibility = Visibility.Collapsed;
            if (useTest) { queuedRepair = default; queuedRepairDir = null; }
            F<TextBlock>("Status").Text = "Lancement…";
            F<Button>("PlayBtn").Content = "■  Fermer le jeu";
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    // ---------------- Choix du moteur au demarrage : larp (cartes AMD, ce launcher) ou VODKA (cartes NVIDIA, son propre launcher)
    bool VendorWantsVodka => Vendor == "nvidia";

    // Ramene la sauvegarde de VODKA si on vient de jouer avec lui (et seulement dans ce cas : une partie larp
    // restauree a la main, ou un vieux dossier VODKA, ne doit pas etre ecrasee) et si elle est plus recente.
    // Renvoie false si l'utilisateur prefere ne pas lancer apres un echec de copie.
    bool CarrySavesFromVodka()
    {
        if (!cfg.SaveFollows || cfg.LastEngine != "vodka") return true;
        try
        {
            var msg = Vodka.CarrySaves(Vodka.TitleData, cur.DataDir, SavesBackupRoot);
            if (msg != null) F<TextBlock>("Status").Text = msg;
            return true;
        }
        catch (Exception ex)
        {
            return MessageBox.Show("Ta sauvegarde VODKA n'a pas pu être ramenée : " + ex.Message
                + "\n\nTa partie larp n'a pas été touchée. Lancer quand même avec elle ?", "Scarlett Launcher",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }
    }

    void ShowChoice()
    {
        BuildChoice();
        Show("Choice");
    }

    void ChooseLarp(bool remember)
    {
        if (vodkaInstalling || vodkaOpening) return;
        userChose = true;
        cfg.Engine = remember ? "larp" : "ask"; cfg.Save();
        if (NeedsSetup) { Show("Setup"); RefreshSetup(); return; }
        Show("Home"); RefreshHome();
    }

    // Copies de secours des sauvegardes remplacees, a cote du launcher : elles restent meme si une version de larp
    // ou VODKA est desinstallee.
    static string SavesBackupRoot => Path.Combine(Config.Dir, "sauvegardes-avant-copie");

    // Partie VODKA en cours : meme statut Discord que pour larp. On attend que le titre soit charge, car vodka.exe
    // tourne aussi pour ses taches de preparation. Marche aussi si VODKA a ete ouvert sans passer par Scarlett.
    bool vodkaShown;
    int vodkaTicks, vodkaWait;
    void VodkaTick(bool larpRunning)
    {
        if (larpRunning) vodkaShown = false; // le statut est celui de larp
        if (vodkaTicks++ % 3 != 0) return;
        bool game = Vodka.GameOpen;
        // VODKA ferme pour de bon (une quinzaine de secondes, le temps qu'une fenetre laisse la place au jeu) :
        // Scarlett revient a l'ecran, sans prendre la main sur ce que la personne fait.
        if (!inTray || game || Vodka.LauncherOpen) vodkaGone = 0;
        else if (++vodkaGone >= 5) { vodkaGone = 0; FromTray(false); }
        if (!game) vodkaWait = 0;
        if (larpRunning) return;
        if (vodkaShown && !game) { vodkaShown = false; Presence.Stop(); }
        else if (!vodkaShown && game && cfg.DiscordStatus)
        {
            Live.Target = "vodka";
            // Au bout d'une minute et demie, on affiche quand meme « En jeu » (processus illisible, par exemple
            // si VODKA est lance en administrateur).
            if (Live.Ready() || ++vodkaWait >= 30) { vodkaShown = true; Presence.Start("", DateTime.Now); }
        }
    }

    // Pendant VODKA, Scarlett se range a cote de l'heure (comme Discord) : un clic sur son icone le ramene.
    System.Windows.Forms.NotifyIcon tray;
    bool inTray;
    int vodkaGone;
    void ToTray()
    {
        try
        {
            if (tray == null)
            {
                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("Ouvrir Scarlett", null, (s, e) => FromTray(true));
                menu.Items.Add("Quitter", null, (s, e) => Close());
                tray = new System.Windows.Forms.NotifyIcon
                {
                    Icon = System.Drawing.Icon.ExtractAssociatedIcon(SelfUpdate.ExePath), Text = "Scarlett Launcher", ContextMenuStrip = menu,
                };
                tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) FromTray(true); };
                tray.BalloonTipClicked += (s, e) => FromTray(true);
                Closed += (s, e) => { tray.Visible = false; tray.Dispose(); };
            }
            tray.Visible = true;
            inTray = true; vodkaGone = 0;
            Hide();
            tray.ShowBalloonTip(5000, "Scarlett est toujours là", cfg.DiscordStatus ? "Il s'est rangé à côté de l'heure, pour ton statut Discord." : "Il s'est rangé à côté de l'heure.", System.Windows.Forms.ToolTipIcon.None);
        }
        catch { if (!inTray) WindowState = WindowState.Minimized; } // pas d'icone possible : barre des taches
    }

    public void FromTray(bool activate)
    {
        inTray = false;
        if (tray != null) tray.Visible = false;
        ShowActivated = activate;
        Show();
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        if (activate) Activate();
    }

    VodkaHost vodkaHost;
    double menuMinWidth, menuMinHeight;
    bool vodkaInstalling, userChose, vodkaOpening;

    async Task EmbedVodka(Process process)
    {
        // La fenetre Tauri est d'abord masquee. Ne rattacher que celle du processus lance ici.
        for (int attempt = 0; attempt < 50; attempt++)
        {
            if (process.HasExited || !IsVisible || !F<Grid>("Choice").IsVisible) return;
            var hwnd = VodkaHost.FindWindow(process.Id);
            if (hwnd == IntPtr.Zero)
            {
                await Task.Delay(200);
                continue;
            }

            menuMinWidth = MinWidth;
            menuMinHeight = MinHeight;
            vodkaHost = new VodkaHost();
            F<Border>("VodkaPage").Child = vodkaHost;
            Show("VodkaPage");
            UpdateLayout();
            if (vodkaHost.Attach(hwnd, process.Id)) return;
            LeaveVodka();
            break;
        }
        // Un autre niveau de privileges ou un DPI incompatible laisse VODKA autonome.
        if (Vodka.LauncherVisible && !inTray) ToTray();
    }

    void ReleaseVodkaWindow()
    {
        if (vodkaHost == null) return;
        vodkaHost.Detach();
        F<Border>("VodkaPage").Child = null;
        vodkaHost.Dispose();
        vodkaHost = null;
        MinWidth = menuMinWidth;
        MinHeight = menuMinHeight;
    }

    void LeaveVodka()
    {
        ReleaseVodkaWindow();
        ShowChoice();
    }

    async void OpenVodka(bool remember, bool byUser = true)
    {
        if (vodkaInstalling || vodkaOpening) return;
        if (byUser) userChose = true;
        // Le launcher est en train de se mettre a jour (il va se fermer et se rouvrir) : on attend.
        if (selfBusy) { choiceNote.Text = "Le launcher se met à jour, il va se rouvrir : réessaie dans un instant."; return; }
        // Scarlett rouvert pendant une partie larp : pas de deuxieme jeu en meme temps.
        if (Ops.Larps().Length > 0) { choiceNote.Text = "Le jeu tourne déjà avec larp : ferme-le avant d'ouvrir VODKA."; return; }
        cfg.Engine = remember ? "vodka" : "ask"; cfg.Save();
        if (vodkaHost?.Attached == true)
        {
            Show("VodkaPage");
            return;
        }
        if (Vodka.GameOpen) { choiceNote.Text = "Le jeu tourne déjà avec VODKA."; return; }
        var installed = Vodka.Installed;
        var previousVersion = installed ? Vodka.VersionText() : null;
        bool update = installed && !Vodka.LauncherOpen && Vodka.NeedsUpdate(previousVersion)
            && MessageBox.Show($"VODKA {previousVersion} est installé. Passer à la v{Vodka.Version} avec Scarlett ?\n\n"
                + "Les fichiers remplacés seront sauvegardés. Choisis Non pour ouvrir ta version actuelle.",
                "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        if (!installed || update)
        {
            vodkaInstalling = true;
            F<Button>("ChoiceBack").IsEnabled = false;
            choiceBar.Visibility = Visibility.Visible;
            choiceNote.Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6));
            try
            {
                await Vodka.Install(new Progress<(int pct, string msg)>(p => { choiceBar.Value = p.pct; choiceNote.Text = p.msg; }), previousVersion);
            }
            catch (Exception ex)
            {
                choiceBar.Visibility = Visibility.Collapsed;
                choiceNote.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
                if (update)
                {
                    choiceNote.Text = "Mise à jour de VODKA impossible : " + ex.Message;
                    return;
                }
                choiceNote.Text = "VODKA n'a pas pu s'installer : " + ex.Message + "\nRéessaie ou télécharge le ZIP pour une installation manuelle.";
                var page = new Button { Content = "Télécharger le ZIP de VODKA", Style = (Style)root.FindResource("Btn"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
                page.Click += (s, e) => Process.Start(new ProcessStartInfo(Vodka.ArchiveUrl) { UseShellExecute = true });
                F<StackPanel>("ChoicePanel").Children.Add(page);
                return;
            }
            finally
            {
                vodkaInstalling = false;
                F<Button>("ChoiceBack").IsEnabled = true;
            }
        }
        try
        {
            // Le dossier de donnees que le launcher de VODKA utilise vraiment (il peut avoir ete change chez lui).
            var td = Vodka.TitleData;
            Directory.CreateDirectory(td);
            // Jamais pendant que le jeu tourne deja avec VODKA : il ecrit dans ces fichiers.
            // Et seulement si la derniere partie lancee d'ici etait larp (ou jamais rien) : une partie VODKA plus
            // ancienne mais voulue n'est pas ecrasee par larp sans qu'on y ait joue entre-temps.
            if (cur != null && cfg.SaveFollows && cfg.LastEngine != "vodka" && Process.GetProcessesByName("vodka").Length == 0)
                Vodka.CarrySaves(cur.DataDir, td, SavesBackupRoot);
            // Premiere ouverture de VODKA : il reprend les reglages d'image de la version larp actuelle.
            var ini = Path.Combine(td, "settings.ini");
            if (cur != null && !File.Exists(ini) && File.Exists(cur.SettingsIni)) File.Copy(cur.SettingsIni, ini);
            bool already = Vodka.LauncherOpen;
            using var process = already ? null : Process.Start(new ProcessStartInfo(Vodka.LauncherExe) { UseShellExecute = true, WorkingDirectory = Vodka.Dir });
            cfg.LastEngine = "vodka"; cfg.Save();
            // Scarlett reste ouvert, comme avec larp : il affiche le statut Discord pendant la partie (VodkaTick).
            // La sauvegarde reviendra vers larp au prochain "Jouer" ici.
            choiceBar.Visibility = Visibility.Collapsed;
            choiceNote.Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6));
            choiceNote.Text = (already ? "VODKA est déjà ouvert : lance ta partie depuis sa fenêtre." : "Ouverture de VODKA…")
                + (cfg.DiscordStatus ? "\nLaisse Scarlett ouvert pour garder ton statut Discord." : "");
            vodkaOpening = true;
            F<Button>("ChoiceBack").IsEnabled = false;
            if (process != null) await EmbedVodka(process);
            else if (Vodka.LauncherVisible && !inTray) ToTray();
        }
        catch (Exception ex)
        {
            if (vodkaHost != null) LeaveVodka();
            choiceNote.Text = "VODKA n'a pas pu s'ouvrir : " + ex.Message;
        }
        finally
        {
            vodkaOpening = false;
            F<Button>("ChoiceBack").IsEnabled = true;
        }
    }

    TextBlock choiceNote;
    ProgressBar choiceBar;
    Button choiceSelf;
    void BuildChoice()
    {
        if (vodkaInstalling) return; // ne pas effacer la barre pendant l'installation
        var panel = F<StackPanel>("ChoicePanel");
        panel.Children.Clear();
        var pink = new SolidColorBrush(Color.FromRgb(0xFF, 0x4F, 0x8B));
        var edge = new SolidColorBrush(Color.FromRgb(0x35, 0x2E, 0x42));
        panel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x22, 0x1D, 0x2C)), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 5),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 22),
            Child = new TextBlock { Text = "Carte détectée : " + gpu.Name, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)), FontSize = 13 },
        });
        var remember = new CheckBox { Content = "Retenir mon choix (ouvrir directement la prochaine fois)", ToolTip = "Pour revoir ce choix plus tard : garde Maj enfoncée en ouvrant Scarlett.", IsChecked = cfg.Engine == "larp" || cfg.Engine == "vodka", Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)), FontSize = 12.5, Margin = new Thickness(0, 4, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        Border Card(string title, string badge, bool recommended, string line1, string line2, Action click)
        {
            var sp = new StackPanel();
            var head = new DockPanel { LastChildFill = false };
            head.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 19, FontWeight = FontWeights.SemiBold });
            var tag = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Background = new SolidColorBrush(recommended ? Color.FromRgb(0x4A, 0x1E, 0x33) : Color.FromRgb(0x2A, 0x24, 0x36)), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = recommended ? "Conseillé pour ta carte" : badge, Foreground = recommended ? pink : new SolidColorBrush(Color.FromRgb(0x9A, 0x93, 0xA8)), FontSize = 11.5 } };
            DockPanel.SetDock(tag, Dock.Right); head.Children.Add(tag);
            sp.Children.Add(head);
            sp.Children.Add(new TextBlock { Text = line1, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)), FontSize = 14, Margin = new Thickness(0, 10, 0, 0) });
            sp.Children.Add(new TextBlock { Text = line2, Foreground = MutedBrush, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            var card = new Border { Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x16, 0x22)), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 16, 18, 16),
                BorderBrush = recommended ? pink : edge, BorderThickness = new Thickness(recommended ? 2 : 1), Cursor = Cursors.Hand, Child = sp };
            card.MouseEnter += (s, e) => card.Background = new SolidColorBrush(Color.FromRgb(0x22, 0x1D, 0x2C));
            card.MouseLeave += (s, e) => card.Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x16, 0x22));
            card.MouseLeftButtonUp += (s, e) => click();
            return card;
        }
        var larp = Card("Scarlett · larp", "AMD", !VendorWantsVodka, "Pour les cartes AMD Radeon",
            cur == null ? "Aucune version installée : à installer ensuite" : "Version : " + cur.Label, () => ChooseLarp(remember.IsChecked == true));
        var installedVersion = Vodka.Installed ? Vodka.VersionText() : null;
        var vodkaLabel = installedVersion == null ? $"v{Vodka.Version} · un clic pour l’installer"
            : Vodka.NeedsUpdate(installedVersion) ? $"{installedVersion} installé · v{Vodka.Version} disponible"
            : $"{installedVersion} installé · ouvre le launcher de VODKA";
        var vodka = Card("VODKA", "NVIDIA", VendorWantsVodka, "Pour les cartes NVIDIA GeForce",
            vodkaLabel, () => OpenVodka(remember.IsChecked == true));
        Grid.SetColumn(larp, 0); Grid.SetColumn(vodka, 2);
        grid.Children.Add(larp); grid.Children.Add(vodka);
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = "Clique sur une carte pour continuer.", Foreground = MutedBrush, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 10) });
        panel.Children.Add(remember);
        var follow = new CheckBox { Content = "Copier ma sauvegarde quand je change de moteur", IsChecked = cfg.SaveFollows, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center };
        follow.Click += (s, e) => { cfg.SaveFollows = follow.IsChecked == true; cfg.Save(); };
        panel.Children.Add(follow);
        choiceBar = new ProgressBar { Height = 6, Width = 460, Maximum = 100, Margin = new Thickness(0, 18, 0, 0), BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x36)), Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x4F, 0x8B)) };
        panel.Children.Add(choiceBar);
        choiceNote = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54)), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, Margin = new Thickness(0, 16, 0, 0) };
        panel.Children.Add(choiceNote);
        choiceSelf = new Button { Style = (Style)root.FindResource("Link"), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 13, Margin = new Thickness(0, 14, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54)), Visibility = Visibility.Collapsed };
        choiceSelf.Click += async (s, e) => await OnSelfUpdate();
        panel.Children.Add(choiceSelf);
        RefreshSelf();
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
    bool cameFromSetup; // page des versions ouverte depuis l'assistant : on y revient apres l'install
    Release shown; // version affichee sur la page des mises a jour (choisie dans la liste)

    void RefreshUpdPill(string text = null)
    {
        var b = F<Button>("UpdPill");
        b.Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x36));
        b.Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6));
        if (text != null) { b.Content = text; return; }
        if (latestError != null) { b.Content = latestError.Length > 40 ? "Mises à jour indisponibles" : latestError; b.ToolTip = latestError; return; }
        if (latest == null) { b.Content = "Vérifier les mises à jour"; return; }
        b.ToolTip = null;
        // A jour : la derniere version est deja installee (utilisee ou non), ou la tienne est plus recente.
        if (InstalledLatest != null || (cur != null && !latest.NewerThan(cur.Tag))) { b.Content = "✓ À jour"; b.Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0xE0, 0x9E)); }
        else { b.Content = $"↑ {latest.Tag} disponible"; b.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x32, 0x16)); b.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54)); }
    }

    async void OnUpdPill()
    {
        cameFromSetup = false;
        if (latest == null) { await CheckUpdates(); if (latest == null) return; }
        // Si ta version est deja plus recente que la conseillee, la page s'ouvre sur la tienne.
        shown = cur != null && !latest.NewerThan(cur.Tag) ? releases.FirstOrDefault(r => Release.Same(r.Tag, cur.Tag)) ?? latest : latest;
        FillUpdatePage();
        Show("Upd");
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
            btn.Content = used ? (cameFromSetup ? "Continuer la configuration  →" : "C'est bon : retour à l'accueil") : "Utiliser cette version";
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
            if (cameFromSetup) { cameFromSetup = false; Show("Setup"); RefreshSetup(); }
            else { Show("Home"); RefreshAll(); }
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
            bool prepared = false;
            if (Ops.NotLaunched(cur))
            {
                busy = true;
                F<TextBlock>("UpdStatus").Text = PrepareText;
                prepared = await Ops.PrepareSettings(cur, cfg, Vendor);
                busy = false;
            }
            FillUpdatePage();
            F<TextBlock>("UpdStatus").Text = $"Prêt : {rel.Tag} est installée et c'est maintenant la version utilisée."
                + (prepared ? " Ses réglages sont prêts dans Réglages → Graphismes et contrôles." : "")
                + (rel.FullShaderRebuild ? " Le premier lancement recompile les shaders." : "");
        }
        catch (Exception ex)
        {
            busy = false;
            F<TextBlock>("UpdStatus").Text = "Échec : " + ex.Message;
            F<Button>("UpdInstall").IsEnabled = true;
        }
        RefreshAll();
    }

    const string PrepareText = "Préparation des réglages… larp ne crée la liste de ses réglages qu'en démarrant le jeu : "
        + "il est lancé environ 2 secondes puis fermé tout seul. Une fenêtre peut apparaître un instant, c'est normal. "
        + "Tes saves ne sont pas touchées.";

    async Task PrepareFromSettings(Button b, TextBlock note)
    {
        if (busy || Running) return;
        busy = true; b.IsEnabled = false; RefreshPlay();
        note.Text = PrepareText;
        bool ok = await Ops.PrepareSettings(cur, cfg, Vendor);
        busy = false; RefreshPlay();
        Ops.ReadGraphicsInto(cur, cfg); cfg.Save();
        RefreshSettings();
        prepareFailed = !ok;
        RebuildGame();
    }

    bool prepareFailed;

    void SelectInstall(Install i)
    {
        cur = i; cfg.Current = i.Folder; prepareFailed = false;
        PickLatest();
        Ops.ReadGraphicsInto(cur, cfg);
        cfg.Save();
        RefreshAll();
        RebuildKeys(); // l'onglet Touches montre le controls.ini de la nouvelle version (sans effet s'il est ferme)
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
        if (help != null) { var h = Muted(help, sp, 2); h.TextWrapping = TextWrapping.Wrap; helps[key] = h; }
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
        gamePanel = new StackPanel { Visibility = Visibility.Collapsed };
        hardwarePanel = new StackPanel { Visibility = Visibility.Collapsed };
        Target = setPanel;
        setPanel.Children.Add(new TextBlock { Text = "Réglages", FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) });
        keysPanel = new StackPanel { Visibility = Visibility.Collapsed };
        Pills("tab", new[] { ("game", "🖥  Graphismes"), ("keys", "⌨  Touches"), ("launcher", "🛠  Installation et outils"), ("hardware", "Dépannage") }, id => ShowTab(id));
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
        SetTabDesc("game");
        setPanel.Children.Add(gamePanel);
        setPanel.Children.Add(keysPanel);
        setPanel.Children.Add(launcherPanel);
        setPanel.Children.Add(hardwarePanel);
        BuildHardwareSupport();
        SetPills("tab", "game");
        gamePanel.Visibility = Visibility.Visible;
        launcherPanel.Visibility = Visibility.Collapsed; // un seul onglet visible a l'ouverture

        // ---- Onglet jeu : preregages + tous les reglages F10 testes
        Target = gamePanel;
        var panel = gamePanel;
        Section("PRÉRÉGLAGE");
        Pills("preset", new[] { ("bas", "Bas"), ("moyen", "Moyen"), ("eleve", "Élevé"), ("ultra", "Ultra"), ("perso", "Personnalisé") }, id =>
        {
            if (id != "perso") { ChoosePreset(id); return; }
            cfg.Preset = id; cfg.Save();
            ApplyGraphicsNow();
        });
        presetDesc = Muted("", panel, 2);
        presetDesc.TextWrapping = TextWrapping.Wrap;
        presetDesc.Margin = new Thickness(0, 0, 0, 10);
        Muted("Console émulée", panel);
        Pills("console", new[] { ("x", "Series X"), ("s", "Series S") }, id => { cfg.SeriesS = id == "s"; Custom(); });
        gameNote = Muted("", panel, 6);
        gameNote.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x54));
        f10Panel = new StackPanel();
        panel.Children.Add(f10Panel);

        // ---- Onglet launcher
        Target = launcherPanel;
        panel = launcherPanel;
        Section("CARTE GRAPHIQUE");
        gpuLine = Muted("", panel);
        gpuLine.Margin = new Thickness(0, 0, 0, 8);
        Pills("gpu", new[] { ("auto", "Auto (détectée)"), ("amd", "AMD"), ("nvidia", "NVIDIA") }, id =>
        {
            cfg.Gpu = id;
            gpu = GpuInfo.Select(gpuAdapters, id);
            pcProfile = null;
            cfg.Save(); RefreshAll(); _ = CheckUpdates();
        });

        Section("JEU");
        PathRow(out gameLine, out gameCheck, "Parcourir…", PickGame);

        Section("VERSIONS DE LARP");
        PathRow(out rootLine, out _, "Dossier…", PickRoot);
        versionList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(versionList);

        Section("MANETTE");
        Row("pad", "Manette uniquement", "Clavier et souris désactivés en jeu", v => { cfg.PadOnly = v; cfg.Save(); });
        Muted("Icônes des boutons", panel, 2);
        Pills("prompts", new[] { ("auto", "Auto"), ("playstation", "PlayStation"), ("xbox", "Xbox"), ("keys", "Clavier") }, id => { cfg.Prompts = id; cfg.Save(); });
        Row("rumble", "Vibrations dans les gâchettes", "DualSense : les vibrations du jeu passent aussi dans L2 / R2", v => { cfg.TriggerRumble = v; cfg.Save(); });

        Section("PERFORMANCE");
        cpuLine = Muted("", panel, 2);
        Row("cores", "Un cœur par processeur console", "", v => { cfg.CoresTitle = v; cfg.Save(); RefreshPerfHelp(); });
        Row("fast", "Compilation rapide des shaders", "", v => { cfg.FastCompile = v; cfg.Save(); RefreshPerfHelp(); });
        Row("wait", "Moins d'à-coups pendant la compilation", "Le jeu attend un peu un shader au lieu de sauter l'image. Conseillé sur tous les PC", v => { cfg.PipelineWait = v; cfg.Save(); });
        var pw = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        Target.Children.Add(pw);
        SmallBtn("Régler selon mon processeur", () => { cpu.ApplyRecommended(cfg, Vendor); cfg.Save(); RefreshSettings(); }, pw);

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

    void Custom()
    {
        cfg.Preset = Ops.MatchPreset(cfg.SeriesS, cfg.Upscale, cfg.Textures);
        if (Running) presetChangedWhileRunning = true;
        cfg.Save(); RefreshSettings(); RefreshHome();
    }

    // Ecrit le preregage tout de suite dans settings.ini (jeu ferme) ; sinon au prochain lancement.
    void ApplyGraphicsNow()
    {
        // Pas de fichier de reglages tant que la version n'a pas ete lancee : applique apres le premier lancement.
        if (cur != null && !Running && File.Exists(cur.SettingsIni)) { try { Ops.ApplyGraphics(cur, cfg, Vendor); } catch (Exception ex) { Error(ex.Message); } }
        ApplyPresetExtras();
        RefreshSettings(); RefreshHome(); RebuildGame();
    }

    // ---------------- Onglet "Reglages du jeu (F10)"
    static readonly Dictionary<string, (string label, string help, string group)> Fr = new()
    {
        ["resolution"] = ("Résolution", "Taille de l'image en sortie (celle de ton écran).", "IMAGE"),
        ["upscaler"] = ("Upscaler", "Ce qui agrandit l'image : FSR (AMD), DLSS (NVIDIA), DittoSR, ou celui du jeu (Non).", "IMAGE"),
        ["upscaler_mode"] = ("Mode d'upscaling", "Résolution de rendu avant agrandissement : Natif 100 %, Qualité 67 %, Performance 50 %…", "IMAGE"),
        ["upscaler_sharpening"] = ("Netteté", "Accentuation de l'image agrandie.", "IMAGE"),
        ["texture_detail"] = ("Détail des textures", "Un ou deux crans plus bas si la mémoire de la carte sature.", "IMAGE"),
        ["scaling_mode"] = ("Échelle de rendu du jeu", "Sans effet quand FSR ou DLSS est actif.", "IMAGE"),
        ["taa"] = ("Anticrénelage temporel (TAA)", "Celui du jeu : 0 = coupé, 1 = réglage du jeu.", "IMAGE"),
        ["frame_rate"] = ("Images par seconde visées", "Limite de fps du jeu (30 = console d'origine).", "FLUIDITÉ"),
        ["frame_generation"] = ("Génération d'images", "Images inventées entre deux vraies : plus fluide, un peu plus de latence. Demande FSR ou DLSS.", "FLUIDITÉ"),
        ["frame_generator"] = ("Générateur d'images", "Qui fabrique les images intermédiaires.", "FLUIDITÉ"),
        ["sync_interval"] = ("Intervalle de synchro", "Rafraîchissements d'écran par image.", "FLUIDITÉ"),
        ["reflex"] = ("NVIDIA Reflex", "Réduit la latence de la manette (cartes NVIDIA).", "FLUIDITÉ"),
        ["nvapi_cvv"] = ("NVAPI CVV", "Option mémoire pour certaines cartes NVIDIA (au prochain démarrage).", "FLUIDITÉ"),
        ["fsr_fg_version"] = ("Version de la génération FSR", "Par défaut = la plus récente du pilote. 3.1 si ça plante sur RX 9000.", "FLUIDITÉ"),
        ["exposure"] = ("Exposition", "Luminosité de l'image, en direct.", "RENDU"),
        ["gamma"] = ("Gamma", "15 = réglage du jeu.", "RENDU"),
        ["motion_blur"] = ("Flou de mouvement", null, "RENDU"),
        ["motion_blur_limit"] = ("Longueur max du flou", "16 = réglage du jeu.", "RENDU"),
        ["motion_blur_scale"] = ("Intensité du flou", "1 = réglage du jeu.", "RENDU"),
        ["display_mode"] = ("Mode d'affichage", "Au prochain démarrage.", "AFFICHAGE"),
        ["perf_overlay"] = ("Compteur de performances", "Le panneau fps / mémoire (aussi avec F9).", "AFFICHAGE"),
        ["language"] = ("Langue des menus larp", "Menu F10, compteur et conseils.", "AFFICHAGE"),
        ["hud_placement"] = ("Position de la mini-carte", "Expérimental, écrans ultra-larges.", "AFFICHAGE"),
        ["hud_scale"] = ("Taille de la mini-carte", "Expérimental.", "AFFICHAGE"),
        ["first_person"] = ("Vue à la première personne", "Aussi avec F7 en jeu.", "AFFICHAGE"),
    };

    static string FrValue(string v) => v switch
    {
        "default" => "Par défaut", "off" => "Non", "on" => "Oui", "boost" => "Boost",
        "full" => "Pleines", "1 level down" => "1 cran plus bas", "2 levels down" => "2 crans plus bas",
        "native" => "Natif 100 %", "ultra quality" => "Ultra qualité 77 %", "quality" => "Qualité 67 %",
        "balanced" => "Équilibré 58 %", "performance" => "Performance 50 %", "ultra performance" => "Ultra perf. 33 %",
        "dlss" => "DLSS", "fsr" => "FSR", "dittosr" => "DittoSR", "ditto" => "DittoSR", "mvfg" => "MVFG",
        "centered" => "Centrée", "screen edges" => "Bords de l'écran",
        "windowed" => "Fenêtré", "borderless" => "Plein écran sans bordure",
        "mini" => "Petit",
        "en" => "English", "fr" => "Français", "de" => "Deutsch", "es" => "Español", "pl" => "Polski", "tr" => "Türkçe", "pt-BR" => "Português", "zh-CN" => "中文 (简)", "zh-TW" => "中文 (繁)",
        _ => v,
    };

    void RebuildGame()
    {
        if (f10Panel == null) return;
        f10Panel.Children.Clear();
        bool run = Running;
        gameNote.Text = "";
        f10Panel.IsEnabled = !run;
        if (cur == null) return;

        var opts = Ops.ReadGameOptions(cur.SettingsIni);
        bool firstRun = opts.Count == 0;
        if (firstRun)
        {
            // Version jamais lancee : larp n'a pas encore ecrit la liste de ses options.
            // On la reprend d'une autre version deja lancee ; les choix vont dans le fichier de cette version
            // et sont reappliques juste apres sa premiere partie (OnRunningChanged).
            var mine = Ops.ReadPictureRaw(cur.SettingsIni);
            var tpl = installs.Where(i => i.Dir != cur.Dir).Select(i => Ops.ReadGameOptions(i.SettingsIni)).FirstOrDefault(l => l.Count > 0)
                      ?? Ops.TemplateOptions(cur.SettingsIni);
            if (tpl.Count == 0) tpl = null;
            Target = f10Panel;
            Section("CETTE VERSION N'A PAS ENCORE ÉTÉ LANCÉE");
            var why = Muted((prepareFailed ? "La préparation n'a pas marché (jeu introuvable ou déjà lancé ?).\n" : "")
                + "larp ne crée la liste exacte de ses réglages qu'en démarrant le jeu. Le bouton ci-dessous le lance "
                + "environ 2 secondes puis le ferme tout seul : une fenêtre peut apparaître un instant, tes saves ne sont pas touchées."
                + (tpl == null ? "" : "\nEn attendant, voici les réglages habituels de larp : ce que tu choisis ici est gardé."), f10Panel);
            why.TextWrapping = TextWrapping.Wrap;
            var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            f10Panel.Children.Add(wp);
            Button pb = null;
            pb = SmallBtn("Préparer les réglages (2 s)", () => _ = PrepareFromSettings(pb, why), wp);
            if (tpl != null)
            {
                foreach (var o in tpl)
                {
                    o.File = cur.SettingsIni;
                    // Pas encore choisi ici = la valeur par defaut de larp (pas celle de l'autre version).
                    var v = mine.TryGetValue(o.Key, out var m) ? m : o.Values.Contains("default") ? "default" : o.Value;
                    o.Value = v; if (!o.Values.Contains(v)) o.Values.Insert(0, v);
                }
                opts = tpl;
            }
        }
        // Le plafond d'images vient d'options.ini (il passe avant celui du menu).
        var optIni = Path.Combine(cur.Dir, "options.ini");
        var fr = opts.FirstOrDefault(o => o.Key == "frame_rate");
        if (fr == null && Ops.ReadFlat(optIni, "frame_rate") != null)
            opts.Add(fr = new Ops.GameOption { Key = "frame_rate" });
        if (fr != null)
        {
            fr.File = optIni; fr.Values = new List<string> { "30", "40", "60" };
            fr.Value = Ops.ReadFlat(optIni, "frame_rate") ?? "60";
        }
        var fg = Ops.ReadFlat(optIni, "fsr_fg_version");
        if (fg != null && Vendor == "amd") opts.Add(new Ops.GameOption { Key = "fsr_fg_version", File = optIni, Value = fg, Values = new List<string> { "default", "3.1" } });
        var menu = Path.Combine(cur.DataDir, "menu_style.ini");
        opts.Add(new Ops.GameOption { Key = "display_mode", File = menu, Value = Ops.ReadFlat(menu, "display_mode") ?? "windowed", Values = new List<string> { "windowed", "borderless" }, NextStart = true });
        var po = Ops.ReadFlat(menu, "perf_overlay") ?? "0";
        opts.Add(new Ops.GameOption { Key = "perf_overlay", File = menu, Value = po, Values = new List<string> { "0", "mini", "1" }, NextStart = true });

        if (Vendor != "nvidia") opts.RemoveAll(o => o.Key == "reflex" || o.Key == "nvapi_cvv");

        // Page simple : l'essentiel d'abord, le reste replie sous « Réglages avancés ».
        Target = f10Panel;
        var basic = opts.Where(o => Essentials.Contains(o.Key)).OrderBy(o => Array.IndexOf(Essentials, o.Key)).ToList();
        if (basic.Count > 0)
        {
            Section("ESSENTIEL");
            foreach (var o in basic) GameRow(o);
        }
        var rest = opts.Where(o => !Essentials.Contains(o.Key)).ToList();
        if (rest.Count == 0) return;
        var toggle = new WrapPanel { Margin = new Thickness(0, 12, 0, 4) };
        f10Panel.Children.Add(toggle);
        SmallBtn(showAdvancedGame ? "▴  Masquer les réglages avancés" : $"▾  Réglages avancés ({rest.Count})", () => { showAdvancedGame = !showAdvancedGame; RebuildGame(); }, toggle);
        if (!showAdvancedGame) return;
        Muted("Pas besoin d'y toucher : le préréglage s'occupe de l'essentiel.", f10Panel, 2);
        Target = f10Panel;
        foreach (var grp in new[] { "IMAGE", "FLUIDITÉ", "RENDU", "AFFICHAGE", "CONTRÔLES", "AUTRES" })
        {
            var inGroup = rest.Where(o => (Fr.TryGetValue(o.Key, out var f) ? f.group : "AUTRES") == grp).ToList();
            if (inGroup.Count == 0) continue;
            Section(grp);
            foreach (var o in inGroup) GameRow(o);
        }
    }

    static readonly string[] Essentials = { "resolution", "display_mode", "frame_rate", "upscaler", "upscaler_mode", "texture_detail", "frame_generation" };
    bool showAdvancedGame;

    void GameRow(Ops.GameOption o)
    {
        var (label, help) = Fr.TryGetValue(o.Key, out var f) ? (f.label, f.help) : (o.Label, o.Help);
        if (o.NextStart) help = (help == null ? "" : help.TrimEnd('.') + ". ") + (help != null && help.Contains("prochain") ? "" : "Au prochain démarrage.");
        Func<string, string> show = v => ShowValue(o.Key, v);

        var g = new Grid { Margin = new Thickness(0, 2, 0, 10) };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, FontSize = 14 });
        if (!string.IsNullOrEmpty(help)) Muted(help, sp, 2);
        g.Children.Add(sp);

        if (o.Values.Count <= 4 && o.Values.All(v => show(v).Length <= 16))
        {
            var w = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var v in o.Values)
            {
                var rb = new RadioButton { Content = show(v), GroupName = "f10_" + o.Key, Style = (Style)root.FindResource("Pill"), IsChecked = v == o.Value };
                var val = v;
                rb.Checked += (s, e) => { if (!syncing) SetGameValue(o, val); };
                w.Children.Add(rb);
            }
            sp.Children.Add(w);
        }
        else
        {
            // Selecteur < valeur > pour les longues listes.
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Margin = new Thickness(0, 0, 12, 0);
            var step = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var prev = new Button { Content = "‹", Style = (Style)root.FindResource("Btn"), Padding = new Thickness(12, 4, 12, 6), FontSize = 15 };
            var next = new Button { Content = "›", Style = (Style)root.FindResource("Btn"), Padding = new Thickness(12, 4, 12, 6), FontSize = 15 };
            var txt = new TextBlock { Text = show(o.Value), Width = 150, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
            Action<int> move = d =>
            {
                int i = o.Values.IndexOf(o.Value);
                i = (i + d + o.Values.Count) % o.Values.Count;
                SetGameValue(o, o.Values[i]);
                txt.Text = show(o.Value);
            };
            prev.Click += (s, e) => move(-1);
            next.Click += (s, e) => move(1);
            step.Children.Add(prev); step.Children.Add(txt); step.Children.Add(next);
            Grid.SetColumn(step, 1);
            g.Children.Add(step);
        }
        Target.Children.Add(g);
    }

    void SetGameValue(Ops.GameOption o, string v)
    {
        if (Running) { RebuildGame(); return; }
        try
        {
            if (Path.GetFileName(o.File) == "settings.ini") Ops.WritePicture(o.File, new Dictionary<string, string> { [o.Key] = v });
            else { EnsureControlsFile(o.File); Ops.WriteFlat(o.File, o.Key, v); }
            o.Value = v;
            if (o.Key == "upscaler_mode" || o.Key == "texture_detail")
            {
                Ops.ReadGraphicsInto(cur, cfg); cfg.Save();
                RefreshSettings(); RefreshHome();
            }
        }
        catch (Exception ex) { Error(ex.Message); }
    }


    string PresetLabel(string p) => p switch { "bas" => "Qualité basse", "moyen" => "Qualité moyenne", "eleve" => "Qualité élevée", "ultra" => "Qualité ultra", _ => "Qualité personnalisée" };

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

        SetPills("preset", cfg.Preset);
        if (!run) presetChangedWhileRunning = false;
        presetDesc.Text = cfg.Preset switch
        {
            "bas" => $"Series S, rendu à 33 % puis {UpscalerName}, textures deux crans plus bas, {(PcProfile.PresetStreaming("bas", gpu) > 0 ? "streaming limité, " : "")}génération d'images coupée au départ. Le préréglage de performances de larp. Environ 22 à 30 i/s sur une carte de 8 Go.",
            "moyen" => $"Series S, rendu à 50 % puis {UpscalerName}, textures un cran plus bas, {(PcProfile.PresetStreaming("moyen", gpu) > 0 ? "streaming limité, " : "")}génération d'images coupée au départ. Environ 25 i/s sur une carte de 12 Go.",
            "eleve" => $"Comme sur Xbox Series X : rendu à 67 % puis {UpscalerName}, textures pleines. Environ 30 i/s sur une carte de 16 Go avec un bon processeur.",
            "ultra" => $"Series X rendue en natif 100 % ({UpscalerName} en anticrénelage seul). Seulement pour les très grosses configurations.",
            "perso" => "Tes propres réglages, modifiés à la main.",
            _ => "Choisis un préréglage selon ton PC, tu pourras affiner ensuite.",
        } + $"\n« Conseillé » : le préréglage adapté à ton PC ({PcProfile.RecommendReason(gpu, cpu, Pc)})."
          + (run && presetChangedWhileRunning ? "\nLe jeu est lancé : ce préréglage s'appliquera au prochain lancement." : "")
          + (cur != null && Ops.NotLaunched(cur) && Ops.PresetIds.Contains(cfg.Preset) ? "\nCette version n'a pas encore été lancée : le préréglage s'appliquera après ta première partie." : "");
        // « (conseillé) » a cote du prereglage adapte au PC (il peut changer si on force AMD / NVIDIA).
        foreach (var rb in groups["preset"])
        {
            string id = (string)rb.Tag, name = id switch { "bas" => "Bas", "moyen" => "Moyen", "eleve" => "Élevé", "ultra" => "Ultra", _ => "Personnalisé" };
            rb.Content = id == Recommended ? name + "  (conseillé)" : name;
        }
        SetPills("console", cfg.SeriesS ? "s" : "x");
        SetPills("prompts", cfg.Prompts);
        syncing = true;
        switches["pad"].IsChecked = cfg.PadOnly;
        switches["rumble"].IsChecked = cfg.TriggerRumble;
        switches["cores"].IsChecked = cfg.CoresTitle;
        switches["fast"].IsChecked = cfg.FastCompile;
        switches["wait"].IsChecked = cfg.PipelineWait;
        RefreshPerfHelp();
        RefreshPad();
        syncing = false;
        if (hardwarePanel.Visibility == Visibility.Visible) RefreshSupportTab();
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
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Dossier qui contient tes versions de larp (chaque version = un dossier avec bin\\larp.exe)", SelectedPath = Root };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        cfg.VersionsRoot = Config.Rel(dlg.SelectedPath);
        LoadInstalls();
        if (cur != null) Ops.ReadGraphicsInto(cur, cfg);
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
            var dest = Ops.SetSavesAside(cur);
            // Repartir de zero : la partie VODKA ne doit pas revenir toute seule au prochain "Jouer".
            cfg.LastEngine = "larp"; cfg.Save();
            MessageBox.Show(dest == null ? "Aucune save à mettre de côté." : "Saves déplacées dans :\n" + dest, "Scarlett Launcher");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Scarlett Launcher : erreur"); }
    }
}

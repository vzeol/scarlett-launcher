// Accueil commun aux deux moteurs, et navigation entre les pages.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ScarlettLauncher;

public partial class MainWin
{
    // ---------------- Navigation (les regles sont dans Navigation.cs)
    readonly Navigation nav = new();

    void Show(Page p) { nav.Go(p); ShowCurrent(); }

    void Open(Page p) { userChose = true; nav.Open(p); ShowCurrent(); }

    void Back() { nav.Back(vodkaHost?.Attached == true); ShowCurrent(); }

    void ShowCurrent()
    {
        var p = nav.Current;
        bool embedding = p == Page.VodkaPage, home = p == Page.Home || p == Page.Larp;
        F<StackPanel>("VodkaNav").Visibility = embedding ? Visibility.Visible : Visibility.Collapsed;
        F<Grid>("Footer").Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        if (vodkaHost != null)
        {
            MinWidth = embedding ? FitWidth(820) : menuMinWidth;
            MinHeight = embedding ? FitHeight(600) : menuMinHeight;
        }
        foreach (Page n in Enum.GetValues(typeof(Page))) F<FrameworkElement>(n.ToString()).Visibility = n == p ? Visibility.Visible : Visibility.Collapsed;
        switch (p)
        {
            case Page.Home: if (!MenuLocked) MenuSay(""); RefreshMenu(); break;
            case Page.Larp: RefreshLarp(); break;
            case Page.Upd: FillUpdatePage(); break;
            case Page.Setup: RefreshSetup(); break;
            case Page.Journal: RefreshJournal(true); break;
            case Page.Set: if (tab == Tab.Hardware) RefreshSupportTab(); break;
        }
        // Au clavier, on repart du premier bouton de la page affichee.
        if (IsActive && !embedding)
        {
            UpdateLayout();
            F<FrameworkElement>(p.ToString()).MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    // Jamais plus grand que l'ecran (petits ecrans, mise a l'echelle de Windows a 125 ou 150 %).
    static double FitWidth(double w) => Math.Min(w, SystemParameters.WorkArea.Width - 20);
    static double FitHeight(double h) => Math.Min(h, SystemParameters.WorkArea.Height - 20);

    // Depuis l'accueil commun : les reglages de Scarlett. Depuis larp : les siens.
    void OpenSettings()
    {
        bool fromMenu = nav.Current == Page.Home;
        Open(Page.Set);
        if (fromMenu) ShowTab(Tab.Scarlett);
        else if (tab == Tab.Scarlett) ShowTab(Tab.Game);
        F<ScrollViewer>("Set").ScrollToTop();
    }

    void EnterLarp()
    {
        if (NeedsSetup) Open(Page.Setup);
        else Show(Page.Larp);
    }

    // ---------------- Cartes des moteurs
    static readonly SolidColorBrush PinkBrush = new(Color.FromRgb(0xFF, 0x4F, 0x8B));
    static readonly SolidColorBrush SoftBrush = new(Color.FromRgb(0xC9, 0xC2, 0xD6));
    static readonly SolidColorBrush EdgeBrush = new(Color.FromRgb(0x35, 0x2E, 0x42));

    sealed class EngineCard
    {
        readonly Button button;
        readonly TextBlock advised, version, state, action;

        public EngineCard(Button button, string title, string badge, string brand, Action click)
        {
            this.button = button;
            TextBlock Line(double size, double top, Brush color = null) =>
                new() { FontSize = size, Margin = new Thickness(0, top, 0, 0), Foreground = color ?? SoftBrush };

            var head = new DockPanel { LastChildFill = false };
            head.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 19, FontWeight = FontWeights.SemiBold });
            var tag = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x36)),
                Child = new TextBlock { Text = badge, Foreground = SoftBrush, FontSize = 11.5, FontWeight = FontWeights.SemiBold },
            };
            DockPanel.SetDock(tag, Dock.Right);
            head.Children.Add(tag);

            var top = new StackPanel();
            top.Children.Add(head);
            var line = Line(13.5, 8); line.Text = brand;
            top.Children.Add(line);
            // Toujours a sa place (invisible si l'autre moteur est conseille) : les deux cartes restent alignees.
            advised = Line(12.5, 3, PinkBrush); advised.Text = "★  Conseillé pour ta carte";
            top.Children.Add(advised);
            top.Children.Add(version = Line(12.5, 10));
            top.Children.Add(state = Line(12.5, 3));
            action = Line(13.5, 10, Brushes.White);
            action.FontWeight = FontWeights.SemiBold; action.HorizontalAlignment = HorizontalAlignment.Right;

            var body = new DockPanel();
            DockPanel.SetDock(action, Dock.Bottom);
            body.Children.Add(action);
            body.Children.Add(top);
            button.Content = body;
            button.Click += (s, e) => click();
            AutomationProperties.SetName(button, title);
        }

        // installed : version installee (null = pas installe).
        public void Set(bool recommended, string installed, EngineStatus status, string newVersion, string actionText)
        {
            var (text, color) = StatusLine(status, newVersion);
            button.BorderBrush = recommended ? PinkBrush : EdgeBrush;
            advised.Visibility = recommended ? Visibility.Visible : Visibility.Hidden;
            version.Text = installed == null ? "Pas encore installé" : installed == "" ? "Installé" : "Version : " + installed;
            state.Text = text; state.Foreground = color;
            action.Text = actionText + "  →";
            AutomationProperties.SetHelpText(button, $"{(recommended ? "Conseillé pour ta carte. " : "")}{version.Text}. {text}. {actionText}");
        }
    }

    EngineCard larpCard, vodkaCard;
    bool rememberChoice; // case « Retenir mon choix », gardee meme avant le clic sur une carte

    void BuildMenu()
    {
        CheckBox remember = F<CheckBox>("RememberChk"), follow = F<CheckBox>("FollowChk");
        larpCard = new EngineCard(F<Button>("LarpCard"), "Scarlett · larp", "AMD", "Pour les cartes AMD Radeon", () => ChooseLarp(remember.IsChecked == true));
        vodkaCard = new EngineCard(F<Button>("VodkaCard"), "VODKA", "NVIDIA", "Pour les cartes NVIDIA GeForce", () => OpenVodka(remember.IsChecked == true));
        // Cochee : le moteur est retenu quand on clique sur sa carte. Decochee : oublie tout de suite.
        rememberChoice = cfg.Engine == "larp" || cfg.Engine == "vodka";
        remember.Checked += (s, e) => { if (!syncing) rememberChoice = true; };
        remember.Unchecked += (s, e) => { if (syncing) return; rememberChoice = false; cfg.Engine = "ask"; cfg.Save(); };
        void Follow(bool on) { if (syncing) return; cfg.SaveFollows = on; cfg.Save(); }
        follow.Checked += (s, e) => Follow(true);
        follow.Unchecked += (s, e) => Follow(false);
        F<Button>("VodkaReplace").Click += (s, e) => ReplaceVodka(remember.IsChecked == true);
        F<Button>("MenuZip").Click += (s, e) => OpenShell(Vodka.ArchiveUrl);
    }

    void RefreshMenu()
    {
        var pc = new List<string> { gpu.Name };
        if (ShortCpuName != "") pc.Add(ShortCpuName);
        if (Pc.RamGb > 0) pc.Add($"{Math.Round(Pc.RamGb)} Go de RAM");
        F<TextBlock>("PcLine").Text = string.Join("  ·  ", pc);
        syncing = true;
        F<CheckBox>("RememberChk").IsChecked = rememberChoice;
        F<CheckBox>("FollowChk").IsChecked = cfg.SaveFollows;
        syncing = false;
        BuildSpecCard();
        RefreshCards();
    }

    // L'etat des moteurs change aussi tout seul (partie lancee, VODKA ferme) : relu regulierement tant que l'accueil est affiche.
    void RefreshCards()
    {
        var larp = EngineStatuses.Larp(Running, cur != null, Ops.CheckGame(cfg.GameExe) == null, latestError != null, latest != null, latest != null && LarpUpToDate);
        // Le nom du dossier suffit ici ; le detail est sur la page de larp (et dans l'info-bulle).
        larpCard.Set(!VendorWantsVodka, cur == null ? null : Regex.Replace(cur.Folder, @"^larp\s+", "", RegexOptions.IgnoreCase), larp, latest?.Tag,
            cur == null ? "Installer" : NeedsSetup ? "Terminer l'installation" : "Ouvrir");
        F<Button>("LarpCard").ToolTip = cur?.Label;

        bool installed = Vodka.Installed, embedded = vodkaHost?.Attached == true;
        var version = installed ? Vodka.VersionText() : null;
        var offer = Vodka.Offer();
        var vodka = EngineStatuses.Vodka(Vodka.GameOpen, embedded, Vodka.LauncherOpen, installed, offer, Vodka.IsScarlettCopy);
        vodkaCard.Set(VendorWantsVodka, version, vodka, "v" + Vodka.Version, embedded ? "Reprendre" : installed ? "Ouvrir" : "Installer");
        // La question ne revient plus apres un refus ou un echec : ce lien permet de changer d'avis.
        var replace = F<Button>("VodkaReplace");
        replace.Content = offer == VodkaOffer.Older ? $"Passer VODKA à la v{Vodka.Version}" : "Remplacer VODKA par la version sans mises à jour";
        replace.Visibility = vodka is EngineStatus.UpdateAvailable or EngineStatus.ReplaceAvailable && !AskAboutVodka(version) ? Visibility.Visible : Visibility.Collapsed;
    }

    static (string text, Brush color) StatusLine(EngineStatus s, string newVersion) => s switch
    {
        EngineStatus.NotInstalled => ("À installer avant de jouer", MutedBrush),
        EngineStatus.GameMissing => ("Il reste à choisir ton jeu", WarnBrush),
        EngineStatus.Playing => ("●  Partie en cours", OkBrush),
        EngineStatus.SessionOpen => ("●  Session ouverte", OkBrush),
        EngineStatus.OwnWindow => ("●  Ouvert dans sa fenêtre", OkBrush),
        EngineStatus.Checking => ("Recherche de mise à jour…", MutedBrush),
        EngineStatus.CheckFailed => ("Mises à jour non vérifiées", MutedBrush),
        EngineStatus.UpdateAvailable => ($"↑  {newVersion} disponible", WarnBrush),
        EngineStatus.ReplaceAvailable => ("↑  Remplacement conseillé", WarnBrush),
        EngineStatus.UpToDate => ("✓  À jour", OkBrush),
        EngineStatus.Final => ("✓  Version finale", OkBrush),
        _ => ("Version inconnue", MutedBrush),
    };

    // VODKA s'installe ou s'ouvre : on reste sur l'accueil jusqu'au bout.
    bool MenuLocked => vodkaInstalling || vodkaOpening;
    void RefreshMenuLock()
    {
        foreach (var n in new[] { "LarpCard", "VodkaCard", "VodkaReplace", "RememberChk", "FollowChk", "LogsBtn", "SetBtn" })
        {
            var c = F<Control>(n);
            c.IsEnabled = !MenuLocked;
            c.Opacity = MenuLocked ? 0.5 : 1;
        }
    }

    // Message sous les cartes ("" = rien).
    void MenuSay(string text, Brush color = null)
    {
        var t = F<TextBlock>("MenuNote");
        t.Text = text;
        t.Foreground = color ?? WarnBrush;
        t.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
        F<Button>("MenuZip").Visibility = Visibility.Collapsed;
        if (text != "") Dispatcher.BeginInvoke(new Action(t.BringIntoView));
    }
}

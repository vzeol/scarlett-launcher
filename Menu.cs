// Accueil commun aux moteurs, et navigation entre les pages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ScarlettLauncher;

public partial class MainWin
{
    // ---------------- Navigation (les regles sont dans Navigation.cs)
    readonly Navigation nav = new();

    void Show(Page p) { nav.Go(p); ShowCurrent(); }

    void Open(Page p) { userChose = true; nav.Open(p); ShowCurrent(); }

    void Back() { nav.Back(host?.Attached == true); ShowCurrent(); }

    void ShowCurrent()
    {
        var p = nav.Current;
        bool embedding = p == Page.EnginePage, home = p == Page.Home || p == Page.Larp;
        F<StackPanel>("EngineNav").Visibility = embedding ? Visibility.Visible : Visibility.Collapsed;
        F<Grid>("Footer").Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        if (host != null)
        {
            MinWidth = embedding ? FitWidth(hosted.MinSize.Width) : menuMinWidth;
            MinHeight = embedding ? FitHeight(hosted.MinSize.Height) : menuMinHeight;
        }
        foreach (Page n in Enum.GetValues(typeof(Page))) F<FrameworkElement>(n.ToString()).Visibility = n == p ? Visibility.Visible : Visibility.Collapsed;
        switch (p)
        {
            case Page.Home: if (!MenuLocked) MenuSay(""); RefreshMenu(); break;
            case Page.Larp: RefreshLarp(); break;
            case Page.Upd: FillUpdatePage(); break;
            case Page.Setup: RefreshSetup(); break;
            case Page.Journal: RefreshJournal(true); break;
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
        else if (tab == Tab.Scarlett) ShowTab(Tab.Launcher);
        F<ScrollViewer>("Set").ScrollToTop();
    }

    void EnterLarp()
    {
        if (NeedsSetup) { Open(Page.Setup); return; }
        Show(Page.Larp);
        Dispatcher.BeginInvoke(new Action(LarpNotice), DispatcherPriority.Background); // une fois la page affichee
    }

    // ---------------- Cartes des moteurs
    static readonly SolidColorBrush PinkBrush = new(Color.FromRgb(0xFF, 0x4F, 0x8B));
    static readonly SolidColorBrush SoftBrush = new(Color.FromRgb(0xC9, 0xC2, 0xD6));
    static readonly SolidColorBrush EdgeBrush = new(Color.FromRgb(0x35, 0x2E, 0x42));

    sealed class EngineCard
    {
        readonly Button button;
        readonly string news;
        readonly TextBlock advised, version, state, action;
        readonly StackPanel why = new() { Margin = new Thickness(0, 3, 0, 0) };
        string[] reasons = { };

        // news : « Nouveau » ou « Obsolète », pour aider a choisir (vide : rien).
        public EngineCard(Button button, string title, string news, string badge, string brand, Action click)
        {
            this.button = button;
            this.news = news;
            TextBlock Line(double size, double top, Brush color = null) =>
                new() { FontSize = size, Margin = new Thickness(0, top, 0, 0), Foreground = color ?? SoftBrush };

            var head = new DockPanel { LastChildFill = false };
            head.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 19, FontWeight = FontWeights.SemiBold });
            void Tag(string text, Brush color)
            {
                var tag = new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x36)),
                    Child = new TextBlock { Text = text, Foreground = color, FontSize = 11.5, FontWeight = FontWeights.SemiBold },
                };
                DockPanel.SetDock(tag, Dock.Right);
                head.Children.Add(tag);
            }
            Tag(badge, SoftBrush);
            if (news != "") Tag(news, news == Obsolete ? WarnBrush : OkBrush);

            var top = new StackPanel();
            top.Children.Add(head);
            var line = Line(13.5, 8); line.Text = brand;
            top.Children.Add(line);
            advised = Line(12.5, 3, PinkBrush); advised.Text = "★  Conseillé pour ta carte";
            top.Children.Add(advised);
            top.Children.Add(why);
            // Poses en bas : alignes d'une carte a l'autre, meme si une seule dit pourquoi la choisir.
            var bottom = new StackPanel();
            bottom.Children.Add(version = Line(12.5, 10));
            bottom.Children.Add(state = Line(12.5, 3));
            bottom.Children.Add(action = Line(13.5, 10, Brushes.White));
            action.FontWeight = FontWeights.SemiBold; action.HorizontalAlignment = HorizontalAlignment.Right;

            var body = new DockPanel();
            DockPanel.SetDock(bottom, Dock.Bottom);
            body.Children.Add(bottom);
            body.Children.Add(top);
            button.Content = body;
            button.Click += (s, e) => click();
            AutomationProperties.SetName(button, title);
        }

        // installed : version installee (null = pas installe). reasons : pourquoi choisir ce moteur, montre s'il est conseille.
        public void Set(bool recommended, string installed, EngineStatus status, string newVersion, string actionText, params string[] reasons)
        {
            var (text, color) = StatusLine(status, newVersion);
            button.BorderBrush = recommended ? PinkBrush : EdgeBrush;
            advised.Visibility = recommended ? Visibility.Visible : Visibility.Collapsed;
            ShowReasons(recommended ? reasons : new string[0]);
            version.Text = installed == null ? "Pas encore installé" : installed == "" ? "Installé" : "Version : " + installed;
            state.Text = text; state.Foreground = color;
            action.Text = actionText + "  →";
            AutomationProperties.SetHelpText(button, $"{(recommended ? "Conseillé pour ta carte. " : "")}{string.Concat(this.reasons.Select(r => r + ". "))}{(news == "" ? "" : news + ". ")}{version.Text}. {text}. {actionText}");
        }

        void ShowReasons(string[] list)
        {
            if (list.SequenceEqual(reasons)) return; // relu chaque seconde
            reasons = list;
            why.Children.Clear();
            foreach (var reason in list)
            {
                var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
                line.Children.Add(new TextBlock { Text = "✓", Foreground = OkBrush, FontSize = 12.5, Width = 19 });
                line.Children.Add(new TextBlock { Text = reason, Foreground = Brushes.White, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
                why.Children.Add(line);
            }
        }
    }

    const string New = "Nouveau", Obsolete = "Obsolète";
    EngineCard larpCard, wingvinCard, suspectCard, vodkaCard;
    bool rememberChoice; // case « Retenir mon choix », gardee meme avant le clic sur une carte

    void BuildMenu()
    {
        CheckBox remember = F<CheckBox>("RememberChk"), follow = F<CheckBox>("FollowChk");
        larpCard = new EngineCard(F<Button>("LarpCard"), "Scarlett · larp", "", "AMD", "Pour les cartes AMD Radeon", () => ChooseLarp(remember.IsChecked == true));
        wingvinCard = new EngineCard(F<Button>("WingVinCard"), "WingVIn", New, "AMD", "Pour les Radeon RX 6000, 7000 et 9000", () => OpenSelfUpdating(WingVin, remember.IsChecked == true));
        suspectCard = new EngineCard(F<Button>("SuspectCard"), "Suspect", New, "NVIDIA", "Pour les cartes NVIDIA GeForce", () => OpenSelfUpdating(Suspect, remember.IsChecked == true));
        vodkaCard = new EngineCard(F<Button>("VodkaCard"), "VODKA", Obsolete, "NVIDIA", "Plus développé : Suspect le remplace", () => OpenVodka(remember.IsChecked == true));
        // Cochee : le moteur est retenu quand on clique sur sa carte. Decochee : oublie tout de suite.
        rememberChoice = cfg.Engine is "larp" or "vodka" or "wingvin" or "suspect";
        remember.Checked += (s, e) => { if (!syncing) rememberChoice = true; };
        remember.Unchecked += (s, e) => { if (syncing) return; rememberChoice = false; cfg.Engine = "ask"; cfg.Save(); };
        void Follow(bool on) { if (syncing) return; cfg.SaveFollows = on; cfg.Save(); RefreshCards(); }
        follow.Checked += (s, e) => Follow(true);
        follow.Unchecked += (s, e) => Follow(false);
        F<Button>("VodkaReplace").Click += (s, e) => ReplaceVodka(remember.IsChecked == true);
        F<Button>("OthersBtn").Click += (s, e) => ToggleOthers();
        F<Button>("MenuManual").Click += (s, e) => OpenShell(manualUrl);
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
        RefreshCards();
    }

    // L'etat des moteurs change aussi tout seul (partie lancee, fenetre fermee) : relu regulierement tant que l'accueil est affiche.
    void RefreshCards()
    {
        var larp = EngineStatuses.Larp(Running, cur != null, Ops.CheckGame(cfg.GameExe) == null, latestError != null, latest != null, latest != null && LarpUpToDate);
        // Le nom du dossier suffit ici ; le detail est sur la page de larp (et dans l'info-bulle).
        larpCard.Set(Vendor == "amd" && !WingVinAdvised, cur == null ? null : Regex.Replace(cur.Folder, @"^larp\s+", "", RegexOptions.IgnoreCase), larp, latest?.Tag,
            cur == null ? "Installer" : NeedsSetup ? "Terminer l'installation" : "Ouvrir");
        F<Button>("LarpCard").ToolTip = cur?.Label;

        bool Embedded(GuestEngine g) => host?.Attached == true && hosted.Id == g.Id;
        string Action(GuestEngine g) => Embedded(g) ? "Reprendre" : g.Installed ? "Ouvrir" : "Installer";

        EngineStatus SetSelfUpdating(EngineCard card, SelfUpdatingEngine g, bool advised, params string[] reasons)
        {
            var state = EngineStatuses.SelfUpdating(g.GameOpen, Embedded(g), g.LauncherOpen, g.Installed);
            card.Set(advised, g.Installed ? g.VersionText() : null, state, null, Action(g), reasons);
            return state;
        }
        var wingvin = SetSelfUpdating(wingvinCard, WingVin, WingVinAdvised, WhyWingVin);
        var suspect = SetSelfUpdating(suspectCard, Suspect, IsNvidia, WhySuspect);

        var version = Vodka.Installed ? Vodka.VersionText() : null;
        var offer = Vodka.Offer();
        var status = EngineStatuses.Vodka(Vodka.GameOpen, Embedded(vodka), Vodka.LauncherOpen, Vodka.Installed, offer, Vodka.IsScarlettCopy);
        vodkaCard.Set(false, version, status, "v" + Vodka.Version, Action(vodka));

        bool Open(EngineStatus s) => s is EngineStatus.Playing or EngineStatus.SessionOpen or EngineStatus.OwnWindow;
        bool isAmd = Vendor == "amd"; // carte inconnue ou Intel : tout est devant
        var engines = new List<(string card, bool shown, bool front)>
        {
            ("WingVinCard", WingVinShown, !IsNvidia || Open(wingvin)),
            ("LarpCard", true, !IsNvidia || cur != null),
            ("SuspectCard", true, !isAmd || Suspect.Installed || Open(suspect)),
            ("VodkaCard", VodkaShown, !isAmd || Open(status)),
        };
        if (IsNvidia) engines = engines.OrderByDescending(e => e.card == "SuspectCard").ToList(); // le conseille d'abord
        ArrangeCards(engines.Where(e => e.shown && e.front).Select(e => F<Button>(e.card)).ToList(), engines.Where(e => e.shown && !e.front).Select(e => F<Button>(e.card)).ToList());

        // La question ne revient plus apres un refus ou un echec : ce lien permet de changer d'avis.
        var replace = F<Button>("VodkaReplace");
        replace.Content = offer == VodkaOffer.Older ? $"Passer VODKA à la v{Vodka.Version}" : "Remplacer VODKA par la version sans mises à jour";
        replace.Visibility = status is EngineStatus.UpdateAvailable or EngineStatus.ReplaceAvailable && !AskAboutVodka(version) && F<Button>("VodkaCard").IsVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    // Devant : les moteurs pour cette carte graphique, et ceux qui sont deja installes ou ouverts. Les autres sont replies sous un lien.
    bool othersOpen;
    public void ToggleOthers() { othersOpen = !othersOpen; RefreshCards(); }

    void ArrangeCards(List<Button> front, List<Button> others)
    {
        WrapPanel main = F<WrapPanel>("Cards"), folded = F<WrapPanel>("OtherCards");
        if (!main.Children.Cast<Button>().SequenceEqual(front) || !folded.Children.Cast<Button>().SequenceEqual(others))
        {
            main.Children.Clear(); folded.Children.Clear();
            front.ForEach(c => main.Children.Add(c)); others.ForEach(c => folded.Children.Add(c));
        }
        // Quatre cartes : deux par deux, plutot que trois et une.
        main.MaxWidth = front.Count == 4 ? 2 * (front[0].Width + front[0].Margin.Left + front[0].Margin.Right) : double.PositiveInfinity;
        folded.Visibility = othersOpen ? Visibility.Visible : Visibility.Collapsed;
        var link = F<Button>("OthersBtn");
        link.Content = $"Moteurs pour les cartes {(IsNvidia ? "AMD" : "NVIDIA")}  {(othersOpen ? "▴" : "▾")}";
        link.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
        EngineStatus.SelfUpdated => ("✓  Gère ses mises à jour", OkBrush),
        _ => ("Version inconnue", MutedBrush),
    };

    // Un moteur s'installe ou s'ouvre : on reste sur l'accueil jusqu'au bout.
    bool MenuLocked => guestInstalling || guestOpening;
    void RefreshMenuLock()
    {
        foreach (var n in new[] { "LarpCard", "WingVinCard", "SuspectCard", "VodkaCard", "OthersBtn", "VodkaReplace", "RememberChk", "FollowChk", "LogsBtn", "SetBtn" })
        {
            var c = F<Control>(n);
            c.IsEnabled = !MenuLocked;
            c.Opacity = MenuLocked ? 0.5 : 1;
        }
    }

    static void OpenShell(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    // Message sous les cartes ("" = rien).
    void MenuSay(string text, Brush color = null)
    {
        var t = F<TextBlock>("MenuNote");
        t.Text = text;
        t.Foreground = color ?? WarnBrush;
        t.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
        F<Button>("MenuManual").Visibility = Visibility.Collapsed;
        if (text != "") Dispatcher.BeginInvoke(new Action(t.BringIntoView));
    }

    // Sous un echec d'installation : de quoi la faire a la main.
    string manualUrl;
    void OfferManual(string label, string url)
    {
        manualUrl = url;
        var b = F<Button>("MenuManual");
        b.Content = label;
        b.Visibility = Visibility.Visible;
    }
}

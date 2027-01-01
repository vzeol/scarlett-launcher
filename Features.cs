// Fonctions "confort" : fenetre redimensionnable, assistant, journal, saves, stockage, controles, outils.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace ScarlettLauncher;

public partial class MainWin
{
    static readonly SolidColorBrush MutedBrush = new(Color.FromRgb(0x9A, 0x93, 0xA8));
    static readonly SolidColorBrush OkBrush = new(Color.FromRgb(0x6B, 0xE0, 0x9E));
    static readonly SolidColorBrush BadBrush = new(Color.FromRgb(0xFF, 0x6B, 0x6B));
    static readonly SolidColorBrush WarnBrush = new(Color.FromRgb(0xFF, 0xB4, 0x54));

    string BackupDir => Path.Combine(Config.Dir, "Sauvegardes");

    Button SmallBtn(string text, Action onClick, Panel into)
    {
        var b = new Button { Content = text, Style = (Style)root.FindResource("Btn"), Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 6, 12, 6) };
        b.Click += (s, e) => { try { onClick(); } catch (Exception ex) { MessageBox.Show(ex.Message, "Scarlett Launcher : erreur"); } };
        into.Children.Add(b);
        return b;
    }

    // ---------------- Fenetre : redimensionnable, plus grande, taille retenue
    void InitWindow()
    {
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 40, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
        });
        foreach (var n in new[] { "MinBtn", "MaxBtn", "CloseBtn", "EngineBack", "EngineSeparate" }) WindowChrome.SetIsHitTestVisibleInChrome(F<Button>(n), true);
        MinWidth = FitWidth(540); MinHeight = FitHeight(600);
        Width = FitWidth(cfg.WinW > 0 ? cfg.WinW : 780);
        Height = FitHeight(cfg.WinH > 0 ? cfg.WinH : 900);
        if (Program.Capturing) ShowInTaskbar = false; // pas de fermeture par erreur depuis la barre des taches
#if TEST
        WindowStartupLocation = WindowStartupLocation.Manual; Left = -6000; ShowActivated = false; ShowInTaskbar = false;
#else
        if (!Program.Capturing) Loaded += (s, e) => KeepTitleOnScreen();
#endif
        if (cfg.WinMax) WindowState = WindowState.Maximized;
        F<Button>("MaxBtn").Click += (s, e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        StateChanged += (s, e) =>
        {
            // Sans bordure Windows, une fenetre agrandie deborde de l'ecran de quelques pixels.
            root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            F<Button>("MaxBtn").Content = WindowState == WindowState.Maximized ? "❐" : "☐";
        };
        Closing += (s, e) =>
        {
            if (Program.Capturing) return;
            cfg.WinMax = WindowState == WindowState.Maximized;
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            cfg.WinW = Math.Round(b.Width); cfg.WinH = Math.Round(b.Height);
            cfg.Save();
        };
    }

    // Ecrans avec des echelles differentes : la fenetre est centree avec l'echelle de l'ecran principal, et sa barre de titre peut
    // se retrouver au-dessus de l'ecran. On la recentre alors sur le sien.
    void KeepTitleOnScreen()
    {
        if (WindowState != WindowState.Normal) return;
        var area = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea; // pixels
        var title = PointToScreen(new Point(0, 0));
        if (title.Y >= area.Top && title.Y < area.Bottom - 40) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        Top = (area.Top + Math.Max(0, (area.Height - ActualHeight * scale) / 2)) / scale;
    }

    // ---------------- Assistant de premier lancement
    bool NeedsSetup => Ops.CheckGame(cfg.GameExe) != null || cur == null;

    void RefreshSetup()
    {
        var p = F<StackPanel>("SetupPanel");
        p.Children.Clear();
        var back = new Button { Content = "← Retour", Style = (Style)root.FindResource("Link"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(back, "SetupBack");
        back.Click += (s, e) => Back();
        p.Children.Add(back);
        p.Children.Add(new TextBlock { Text = "Bienvenue", FontSize = 30, FontWeight = FontWeights.Bold });
        p.Children.Add(new TextBlock { Text = "Quelques étapes et tu peux jouer. Tout se change plus tard dans les réglages.", Foreground = MutedBrush, FontSize = 13, Margin = new Thickness(0, 4, 0, 18) });

        var gameErr = Ops.CheckGame(cfg.GameExe);
        Step(p, 1, "Ton jeu", gameErr == null ? cfg.GameExe : "Sélectionne game_scarlett_master.exe DANS le dossier de ton jeu : celui qui est rangé avec MicrosoftGame.Config et les fichiers .rpf, pas une copie posée à côté.",
            gameErr == null, gameErr == null ? "Changer" : "Choisir le .exe du jeu", () => { PickGame(); RefreshSetup(); });

        bool gpuOk = Vendor == "amd" || Vendor == "nvidia";
        Step(p, 2, "Ta carte graphique", gpuOk ? $"{gpu.Name} : les versions {(Vendor == "amd" ? "AMD" : Vendor == "intel" ? "Intel Arc" : "NVIDIA")} de larp seront utilisées."
            : $"{gpu.Name} : carte non prise en charge officiellement. Tu peux forcer AMD ou NVIDIA dans les réglages.", gpuOk, null, null);

        Step(p, 3, "larp, le moteur qui fait tourner le jeu", cur != null ? $"Installé : {cur.Label}. La qualité de l'image se règle dans le jeu, avec F10." : "Pas encore installé. Le launcher télécharge la bonne version pour ta carte.",
            cur != null, cur != null ? null : "Installer larp", async () => { Open(Page.Upd); await CheckUpdates(); });

        Step(p, 4, "Raccourci sur le bureau", HasShortcut ? "Le launcher s'ouvre depuis ton bureau." : "Pour ouvrir le launcher sans aller le chercher dans ses dossiers.",
            HasShortcut, HasShortcut ? null : "Créer le raccourci", () => { SetShortcut(true); RefreshSetup(); });

        var go = new Button { Content = "Terminer : ouvrir larp  →", Style = (Style)root.FindResource("Btn"), Foreground = Brushes.White, Padding = new Thickness(26, 12, 26, 12), FontSize = 15, Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = gameErr == null && cur != null };
        go.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x4F, 0x8B));
        go.Click += (s, e) => { Show(Page.Larp); RefreshAll(); };
        p.Children.Add(go);
        var skip = new Button { Content = "Passer", Style = (Style)root.FindResource("Link"), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        skip.Click += (s, e) => { Show(Page.Larp); RefreshAll(); };
        p.Children.Add(skip);
    }

    StackPanel StepCard(Panel into, int n, string title, string text, bool ok)
    {
        var b = new Border { Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x19, 0x26)), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 10) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var badge = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = ok ? new SolidColorBrush(Color.FromRgb(0x1F, 0x4A, 0x36)) : new SolidColorBrush(Color.FromRgb(0x3A, 0x1E, 0x33)), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        badge.Child = new TextBlock { Text = ok ? "✓" : n.ToString(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = ok ? OkBrush : new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0xA8)), FontWeight = FontWeights.Bold };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = MutedBrush, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(sp, 1);
        g.Children.Add(badge); g.Children.Add(sp);
        b.Child = g;
        into.Children.Add(b);
        return sp;
    }

    void Step(Panel into, int n, string title, string text, bool ok, string button, Action onClick)
    {
        var sp = StepCard(into, n, title, text, ok);
        if (button != null)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            SmallBtn(button, onClick, w);
            sp.Children.Add(w);
        }
    }

    // ---------------- Journal integre
    bool journalErrorsOnly;
    string lastJournal = "";

    void BuildJournalButtons()
    {
        var w = F<WrapPanel>("JrnButtons");
        SmallBtn("Créer un rapport de bug (zip)", async () => await MakeReport(), w);
        SmallBtn("Ouvrir le dossier des logs", () => { if (cur != null) { Directory.CreateDirectory(cur.LogsDir); Process.Start("explorer.exe", $"\"{cur.LogsDir}\""); } }, w);
        SmallBtn("Guide de dépannage de larp", () => OpenShell(LarpGuide), w);
        Button filter = null;
        filter = SmallBtn("Erreurs seulement", () =>
        {
            journalErrorsOnly = !journalErrorsOnly;
            filter.Content = journalErrorsOnly ? "Tout afficher" : "Erreurs seulement";
            RefreshJournal(true);
        }, w);
    }

    void RefreshJournal(bool force)
    {
        var sub = F<TextBlock>("JrnSub");
        if (cur == null) { sub.Text = "Aucune version de larp installée : pas encore de journal. Les autres moteurs ont les leurs dans leur propre fenêtre."; F<TextBlock>("JrnText").Text = ""; return; }
        var err = Path.Combine(cur.LogsDir, "play.log.err");
        var main = Path.Combine(cur.LogsDir, "play.log");
        var file = File.Exists(err) && (!File.Exists(main) || File.GetLastWriteTime(err) >= File.GetLastWriteTime(main)) ? err : main;
        if (!File.Exists(file)) { sub.Text = "Pas encore de journal : lance le jeu une fois."; F<TextBlock>("JrnText").Text = ""; return; }
        string text;
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var take = (int)Math.Min(fs.Length, 600_000);
            fs.Seek(fs.Length - take, SeekOrigin.Begin);
            var buf = new byte[take];
            int got = fs.Read(buf, 0, take);
            text = Encoding.UTF8.GetString(buf, 0, got);
        }
        catch { return; }
        var lines = Regex.Replace(text, @"\x1B\[[0-9;]*m", "").Replace("\r", "").Split('\n').Skip(1) // sans les codes de couleur de larp
            .Select(l => Regex.Replace(l, @"^\d{4}-\d\d-\d\dT(\d\d:\d\d:\d\d)\.\d+Z\s+", "$1  "))
            .Where(l => l.Trim() != "");
        if (journalErrorsOnly) lines = lines.Where(l => Regex.IsMatch(l, @"\b(WARN|ERROR|panic|crash|failed)\b", RegexOptions.IgnoreCase));
        var shown = string.Join("\n", lines.ToList() is var all ? all.Skip(Math.Max(0, all.Count - 400)) : lines);
        sub.Text = $"{cur.Folder}  ·  {Path.GetFileName(file)}  ·  modifié à {File.GetLastWriteTime(file):HH:mm:ss}" + (Running ? "  ·  en direct" : "");
        if (!force && shown == lastJournal) return;
        lastJournal = shown;
        var sv = F<ScrollViewer>("JrnScroll");
        bool atEnd = sv.VerticalOffset >= sv.ScrollableHeight - 4;
        F<TextBlock>("JrnText").Text = shown == "" ? "(rien à afficher)" : shown;
        if (atEnd || force) sv.ScrollToEnd();
    }

    async Task MakeReport()
    {
        var st = F<TextBlock>("JrnStatus");
        if (cur == null) { st.Text = "Installe d'abord une version de larp."; return; }
        st.Text = "Création du rapport…";
        var install = cur;
        var before = DateTime.Now.AddSeconds(-2);
        var psi = new ProcessStartInfo(Path.Combine(install.Dir, "bin", "larp.exe"), "zip-logs")
        {
            WorkingDirectory = install.Dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        psi.EnvironmentVariables["LARP_DATA_DIR"] = Path.Combine(install.Dir, "data");
        psi.EnvironmentVariables["LARP_CACHE_DIR"] = Path.Combine(install.Dir, "cache");
        string outText;
        try
        {
            using var p = Process.Start(psi);
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            if (!await Task.Run(() => p.WaitForExit(60000)))
            {
                p.Kill();
                st.Text = "La création du rapport a dépassé 60 secondes.";
                return;
            }
            outText = string.Join("\n", await Task.WhenAll(output, errors));
        }
        catch (Exception ex) { st.Text = "Impossible de créer le rapport. " + ex.Message; return; }
        var m = Regex.Match(outText, @"[A-Za-z]:\\[^\r\n""]+?\.zip");
        var zip = m.Success ? m.Value.Trim() : null;
        if (!File.Exists(zip) && Directory.Exists(install.LogsDir))
            zip = Directory.EnumerateFiles(install.LogsDir, "larp-logs-*.zip")
                .Where(f => File.GetLastWriteTime(f) >= before).OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
        if (zip != null && File.Exists(zip))
        {
            int added = 0;
            try { added = await Task.Run(() => AddSessionsToZip(install, zip)); } catch { }
            st.Text = "Rapport créé : " + zip + (added > 0 ? $" (avec les journaux des {added} parties d'avant)" : "") + ". Relis le contenu du ZIP avant de le partager.";
            Process.Start("explorer.exe", $"/select,\"{zip}\"");
        }
        else st.Text = "Rapport non trouvé. Sortie de larp : " + outText.Trim();
    }

    // ---------------- Journaux des parties precedentes
    // larp ecrase logs\play.log et play.log.err a chaque lancement. Juste avant de lancer, on met de cote ceux de la
    // partie d'avant dans logs\parties\<date>, en gardant les 3 dernieres : un rapport reste possible apres avoir relance.
    const int KeptSessions = 3;
    static string SessionsDir(Install i) => Path.Combine(i.LogsDir, "parties");

    static void ArchiveLastSession(Install i)
    {
        try
        {
            var files = new[] { "play.log", "play.log.err" }.Select(f => Path.Combine(i.LogsDir, f))
                .Where(f => File.Exists(f) && new FileInfo(f).Length > 0).ToList();
            if (files.Count == 0) return;
            var when = files.Max(File.GetLastWriteTime);
            var dir = Path.Combine(SessionsDir(i), when.ToString("yyyy-MM-dd HH'h'mm'm'ss"));
            if (Directory.Exists(dir)) return; // deja mise de cote (relance sans avoir joue)
            Directory.CreateDirectory(dir);
            foreach (var f in files) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
            foreach (var old in Directory.GetDirectories(SessionsDir(i)).OrderByDescending(d => d, StringComparer.Ordinal).Skip(KeptSessions))
                try { Directory.Delete(old, true); } catch { }
        }
        catch { }
    }

    // Ajoute les parties mises de cote au ZIP cree par larp (dossier "parties-precedentes" dans le ZIP).
    static int AddSessionsToZip(Install i, string zip)
    {
        var root = SessionsDir(i);
        if (!Directory.Exists(root)) return 0;
        var dirs = Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.Ordinal).Take(KeptSessions).ToList();
        if (dirs.Count == 0) return 0;
        using var z = ZipFile.Open(zip, ZipArchiveMode.Update);
        foreach (var d in dirs)
            foreach (var f in Directory.GetFiles(d))
                z.CreateEntryFromFile(f, $"parties-precedentes/{Path.GetFileName(d)}/{Path.GetFileName(f)}", CompressionLevel.Optimal);
        return dirs.Count;
    }

    // ---------------- Arret du jeu sur une erreur : on le dit, et le journal est a un clic.
    const string LarpGuide = Release.Home + "/src/branch/main/docs/troubleshooting-and-crashes.md";
    bool closedByPlayer;
    string failedExit, failedDir; // dernier arret sur une erreur, et la version de larp concernee
    string launchError; // premiere ligne d'erreur du script de larp

    void WatchLaunch(Process game)
    {
        launchError = null;
        game.ErrorDataReceived += (s, e) => { if (game == gameProc && launchError == null && !string.IsNullOrWhiteSpace(e.Data)) launchError = Regex.Replace(e.Data.Trim(), @"^.*launch\.ps1 : ", ""); };
        game.BeginErrorReadLine();
    }

    void NoteExit()
    {
        // Lance avant que Scarlett soit rouvert : on ne connait pas son code de sortie.
        if (gameProc == null || !gameProc.HasExited || gameProc.ExitCode == 0 || closedByPlayer) return;
        gameProc.WaitForExit(); // ses dernieres lignes d'erreur arrivent apres sa fin
        failedDir = cur?.Dir;
        if (launchError != null && cur != null && !(File.GetLastWriteTime(Path.Combine(cur.LogsDir, "play.log")) > launchedAt)) { failedExit = "larp n'a pas démarré : " + launchError; return; }
        failedExit = $"{(unchecked((uint)gameProc.ExitCode) is 0x887A0005 or 0x887A0006 ? "La carte graphique a décroché" : "Le jeu s'est arrêté sur une erreur")} (code {(gameProc.ExitCode is > 0 and < 256 ? gameProc.ExitCode + "" : "0x" + gameProc.ExitCode.ToString("X8"))})";
    }

    // ---------------- Fermeture propre, temps de jeu
    DateTime? sessionStart;
    string sessionFolder;

    async Task CloseGameNicely()
    {
        // larp ne sait pas se fermer sur demande : si on ferme sa fenetre, il en recree une et le jeu continue.
        // On arrete donc le jeu directement, apres avoir demande de sauvegarder.
        var ok = MessageBox.Show("Fermer le jeu ?\n\nSauvegarde d'abord en jeu et attends que l'icône de sauvegarde disparaisse : "
            + "ce qui n'est pas sauvegardé sera perdu.\n\n(Tu peux aussi quitter depuis le menu du jeu.)",
            "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        F<Button>("PlayBtn").IsEnabled = false;
        F<TextBlock>("Status").Text = "Fermeture du jeu…";
        closedByPlayer = true; // pas de « le jeu s'est arrete » apres
        foreach (var p in Ops.Larps())
        {
            try
            {
                p.Kill();
                await Task.Run(() => p.WaitForExit(10000));
            }
            catch { }
        }
        F<Button>("PlayBtn").IsEnabled = true;
        RefreshPlay();
    }

    void OnRunningChanged(bool running)
    {
        if (running)
        {
            sessionStart = DateTime.Now; sessionFolder = cur?.Folder;
            if (cfg.DiscordStatus)
            {
                Live.Target = "larp";
                // Ligne legere : temps de jeu cumule sur cette version (le chrono de la partie, Discord l'affiche seul).
                var h = cur != null && cfg.Playtime.TryGetValue(cur.Folder, out var mins) ? (int)(mins / 60) : 0;
                var parts = new List<string>();
                if (h >= 1) parts.Add($"{h} h de jeu");
                Presence.Start(string.Join(" · ", parts), DateTime.Now);
            }
            return;
        }
        Presence.Stop();
        NoteExit();
        if (sessionStart is DateTime t && sessionFolder != null)
        {
            var minutes = (DateTime.Now - t).TotalMinutes;
            cfg.Playtime[sessionFolder] = (cfg.Playtime.TryGetValue(sessionFolder, out var m) ? m : 0) + minutes;
            cfg.Save();
        }
        sessionStart = null;
    }

    string PlaytimeText()
    {
        if (cur == null || !cfg.Playtime.TryGetValue(cur.Folder, out var m) || m < 1) return "";
        var h = (int)(m / 60);
        return h > 0 ? $"  ·  {h} h {(int)(m % 60):00} de jeu" : $"  ·  {(int)m} min de jeu";
    }

    // ---------------- Saves : sauvegarde, restauration
    string BackupSaves(bool auto)
    {
        if (cur == null) return null;
        var saves = Path.Combine(cur.DataDir, "saves");
        if (!Directory.Exists(saves) || !Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories).Any()) return null;
        Directory.CreateDirectory(BackupDir);
        var zip = Path.Combine(BackupDir, $"{(auto ? "auto_" : "")}{cur.Folder}_{DateTime.Now:yyyy-MM-dd_HH'h'mm'm'ss}.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var top in new[] { "saves", "storage" })
            {
                var dir = Path.Combine(cur.DataDir, top);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    z.CreateEntryFromFile(f, f.Substring(cur.DataDir.Length + 1).Replace('\\', '/'));
            }
        }
        if (auto)
            foreach (var old in Directory.GetFiles(BackupDir, "auto_*.zip").OrderByDescending(File.GetLastWriteTime).Skip(10))
                try { File.Delete(old); } catch { }
        return zip;
    }

    void AutoBackup()
    {
        if (!cfg.AutoBackup) return;
        try { BackupSaves(true); } catch { }
    }

    // Partie larp choisie a la main : celle d'un autre moteur ne doit pas la remplacer au prochain « Jouer », ni plus tard sans demander.
    void LarpSavesChosen() { Saves.Forget(SaveSides().Select(s => s.TitleData)); cfg.LastEngine = "larp"; cfg.Save(); }

    void RestoreSaves()
    {
        if (cur == null) return;
        if (Running) { MessageBox.Show("Ferme le jeu d'abord.", "Scarlett Launcher"); return; }
        Directory.CreateDirectory(BackupDir);
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisis une sauvegarde", Filter = "Sauvegardes (*.zip)|*.zip", InitialDirectory = BackupDir };
        if (dlg.ShowDialog(this) != true) return;
        var ok = MessageBox.Show($"Restaurer « {Path.GetFileName(dlg.FileName)} » dans « {cur.Folder} » ?\n\nTes saves actuelles sont d'abord mises de côté (rien n'est supprimé).",
            "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        try { Ops.RestoreSaves(cur, dlg.FileName, LarpSavesChosen); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { MessageBox.Show(ex.Message, "Scarlett Launcher : sauvegarde pas restaurée"); return; }
        MessageBox.Show("Sauvegarde restaurée.", "Scarlett Launcher");
        RefreshExtras();
    }

    // Reglage d'un fichier lu au demarrage du jeu.
    static Ops.GameOption StartOption(string file, string key, string label, string help, string def, params string[] values)
    {
        var o = new Ops.GameOption { Key = key, Label = label, Help = help, File = file, Value = Ops.ReadFlat(file, key) ?? def, Values = values.ToList() };
        if (!o.Values.Contains(o.Value)) o.Values.Insert(0, o.Value);
        return o;
    }

    static string ShowValue(string key, string v) => key is "fsr_fg_version" or "stream_budget" && v == "default" ? "Par défaut" : v;

    // ---------------- Onglet launcher : saves, stockage, outils
    TextBlock savesInfo;
    StackPanel storageList;
    readonly Dictionary<string, (long total, long cache)> sizes = new();

    void BuildExtras()
    {
        BuildJournalButtons();
        var panel = launcherPanel;
        Target = launcherPanel;

        Section("SAUVEGARDES");
        var w = new WrapPanel();
        panel.Children.Add(w);
        SmallBtn("Sauvegarder maintenant", () =>
        {
            var z = BackupSaves(false);
            MessageBox.Show(z == null ? "Aucune save à sauvegarder." : "Sauvegarde créée :\n" + z, "Scarlett Launcher");
            RefreshExtras();
        }, w);
        SmallBtn("Restaurer une sauvegarde…", RestoreSaves, w);
        SmallBtn("Ouvrir le dossier des saves", () => { if (cur != null) { var d = Path.Combine(cur.DataDir, "saves"); Directory.CreateDirectory(d); Process.Start("explorer.exe", $"\"{d}\""); } }, w);
        SmallBtn("Ouvrir les sauvegardes", () => { Directory.CreateDirectory(BackupDir); Process.Start("explorer.exe", $"\"{BackupDir}\""); }, w);
        SmallBtn("Repartir de zéro (saves de côté)", () => { SavesAside(); RefreshExtras(); }, w);
        savesInfo = Muted("", panel, 0);
        Row("autobackup", "Sauvegarde automatique avant chaque partie", "Garde les 10 dernières dans le dossier Sauvegardes du launcher", v => { cfg.AutoBackup = v; cfg.Save(); });

        Section("STOCKAGE");
        storageList = new StackPanel();
        panel.Children.Add(storageList);

        Section("OUTILS");
        var t = new WrapPanel();
        panel.Children.Add(t);
        SmallBtn("Relancer l'assistant de configuration", () => Open(Page.Setup), t);
        Row("testver", "Me proposer aussi les versions bêta de larp", "Plus récentes mais parfois des bugs. Sinon seules les versions stables sont proposées. Toutes restent au choix dans la liste des versions", v => { cfg.TestVersions = v; cfg.Save(); _ = CheckUpdates(); });

        // Onglet Scarlett (tous les moteurs)
        Target = scarlettPanel;
        Row("autoupd", "Installer tout seul les mises à jour du launcher", "Au démarrage, jamais pendant une partie", v => { cfg.AutoUpdateLauncher = v; cfg.Save(); });
        Row("shortcut", "Raccourci sur le bureau", "Pour ouvrir le launcher sans aller le chercher. Suit le launcher si tu déplaces son dossier", v => { if (!SetShortcut(v)) RefreshExtras(); });
        if (Presence.Available)
            Row("discord", "Afficher « Joue à Scarlett » sur Discord", "Pendant une partie, avec larp ou VODKA (WingVIn et Suspect ont le leur). Laisse Scarlett ouvert. Marche avec l'appli Discord (ou Serein) ouverte sur ce PC", v => { cfg.DiscordStatus = v; cfg.Save(); });
    }

    void RefreshExtras()
    {
        if (savesInfo == null) return;
        syncing = true;
        switches["autobackup"].IsChecked = cfg.AutoBackup;
        switches["autoupd"].IsChecked = cfg.AutoUpdateLauncher;
        switches["shortcut"].IsChecked = HasShortcut;
        switches["testver"].IsChecked = cfg.TestVersions;
        if (switches.ContainsKey("discord")) switches["discord"].IsChecked = cfg.DiscordStatus;
        syncing = false;

        var n = Directory.Exists(BackupDir) ? Directory.GetFiles(BackupDir, "*.zip") : new string[0];
        var last = n.OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
        savesInfo.Text = n.Length == 0 ? "Aucune sauvegarde pour l'instant." : $"{n.Length} sauvegarde(s), la dernière le {File.GetLastWriteTime(last):dd/MM à HH:mm}.";

        storageList.Children.Clear();
        bool run = Running;
        foreach (var i in installs)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bool isCur = cur != null && i.Dir == cur.Dir;
            sp.Children.Add(new TextBlock { Text = i.Folder + (isCur ? "  (utilisée)" : ""), FontSize = 13.5 });
            var size = new TextBlock { FontSize = 12, Foreground = MutedBrush, Text = "Calcul de la taille…" };
            sp.Children.Add(size);
            g.Children.Add(sp);
            var bw = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(bw, 1);
            var inst = i;
            SmallBtn("Ouvrir", () => Process.Start("explorer.exe", $"\"{inst.Dir}\""), bw);
            var clr = SmallBtn("Vider le cache", () => ClearCache(inst), bw);
            clr.IsEnabled = !run;
            clr.ToolTip = "Si tu as des bugs graphiques : le cache de shaders va à la corbeille, il se reconstruit au prochain lancement (quelques minutes).";
            if (!isCur) { var del = SmallBtn("Supprimer", () => DeleteInstall(inst), bw); del.IsEnabled = !run; }
            g.Children.Add(bw);
            storageList.Children.Add(g);
            FillSize(inst.Dir, size);
        }
    }

    void FillSize(string dir, TextBlock into)
    {
        void Show((long total, long cache) s) => into.Text = $"{Go(s.total)} au total, dont {Go(s.cache)} de cache de shaders";
        if (sizes.TryGetValue(dir, out var known)) { Show(known); return; }
        // Calcul en arriere-plan, affichage renvoye au fil de l'interface.
        Task.Run(() => (DirSize(dir), DirSize(Path.Combine(dir, "cache")))).ContinueWith(t =>
            Dispatcher.BeginInvoke(new Action(() => { sizes[dir] = t.Result; Show(t.Result); })));
    }

    static long DirSize(string d)
    {
        if (!Directory.Exists(d)) return 0;
        try { return Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } }); }
        catch { return 0; }
    }

    static string Go(long b) => b >= 1L << 30 ? $"{b / 1073741824.0:0.0} Go" : $"{b / 1048576} Mo";

    static void ToRecycleBin(string dir) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    void ClearCache(Install i)
    {
        var c = Path.Combine(i.Dir, "cache");
        if (!Directory.Exists(c)) { MessageBox.Show("Pas de cache pour cette version.", "Scarlett Launcher"); return; }
        var ok = MessageBox.Show($"Envoyer le cache de shaders de « {i.Folder} » à la corbeille ?\n\nIl se reconstruit tout seul au prochain lancement (quelques minutes). Utile en cas de bugs graphiques.",
            "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        ToRecycleBin(c);
        sizes.Remove(i.Dir);
        RefreshExtras();
    }

    void DeleteInstall(Install i)
    {
        var ok = MessageBox.Show($"Envoyer la version « {i.Folder} » à la corbeille ?\n\nSes saves partent avec elle : fais une sauvegarde avant si tu y tiens. Tu peux la récupérer depuis la corbeille.",
            "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ok != MessageBoxResult.Yes) return;
        ToRecycleBin(i.Dir);
        sizes.Remove(i.Dir);
        LoadInstalls();
        cfg.Save();
        RefreshAll();
    }

    // ---------------- Raccourci bureau (le launcher reste portable : rien d'autre n'est ecrit hors de son dossier)
    static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Scarlett Launcher.lnk");
    static bool HasShortcut => File.Exists(ShortcutPath);

    static object OpenLnk(string lnk, out Type lt)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        var sh = Activator.CreateInstance(t);
        var l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
        lt = l.GetType();
        return l;
    }

    static void WriteShortcut()
    {
        var exe = SelfUpdate.ExePath;
        var l = OpenLnk(ShortcutPath, out var lt);
        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, l, new object[] { exe });
        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, l, new object[] { Path.GetDirectoryName(exe) });
        lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, l, new object[] { exe + ",0" });
        lt.InvokeMember("Description", BindingFlags.SetProperty, null, l, new object[] { "Scarlett Launcher" });
        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
    }

    // Si le dossier du launcher a ete deplace, le raccourci existant est repointe vers le nouvel emplacement.
    static void FixShortcut()
    {
#if !TEST
        try
        {
            if (Program.Capturing || !HasShortcut) return;
            var l = OpenLnk(ShortcutPath, out var lt);
            var target = lt.InvokeMember("TargetPath", BindingFlags.GetProperty, null, l, null) as string ?? "";
            if (!string.Equals(target, SelfUpdate.ExePath, StringComparison.OrdinalIgnoreCase) && !File.Exists(target)) WriteShortcut();
        }
        catch { }
#endif
    }

    bool SetShortcut(bool on)
    {
        try
        {
            if (on) WriteShortcut();
            else if (HasShortcut) File.Delete(ShortcutPath);
            return true;
        }
        catch (Exception ex) { MessageBox.Show("Impossible de modifier le raccourci : " + ex.Message, "Scarlett Launcher"); return false; }
    }

    async Task MaybeAutoUpdate()
    {
        if (!cfg.AutoUpdateLauncher || !SelfUpdate.IsNewer(selfInfo) || Running || busy || guestInstalling || GuestInGame) return;
        try { selfBusy = true; RefreshSelf(); await SelfUpdate.DownloadAndSwap(selfInfo); Application.Current.Shutdown(); }
        catch (Exception ex) { selfBusy = false; selfError = "échec : " + ex.Message; RefreshSelf(); }
    }

    // ---------------- Petite fenetre de question aux couleurs du launcher (le premier bouton est le principal).
    // Renvoie l'index du bouton choisi, ou -1 si on ferme (Echap).
    public int Ask(string title, string text, params string[] buttons)
    {
        int result = -1;
        var w = MakeAsk(title, text, buttons, n => result = n);
        askOpen = true;
        try { w.ShowDialog(); } finally { askOpen = false; }
        return result;
    }

    // Verification : rend la fenetre de question en PNG sans l'afficher a l'ecran.
    public void CaptureAsk(string png) => CaptureAsk(png, "Nouvelle version de larp", "larp v1.2.1 (version stable) est disponible pour ta carte AMD.\nTu utilises : larp v1.2.0.\n\nElle s'installe à côté : ta version actuelle, tes réglages et tes saves sont gardés, tu peux revenir en arrière.",
        new[] { "Voir la nouvelle version", "Plus tard", "Ignorer cette version" });

    void CaptureAsk(string png, string title, string text, string[] buttons)
    {
        var w = MakeAsk(title, text, buttons, n => { });
        w.Owner = null; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = 0; w.ShowActivated = false;
        w.Show(); w.UpdateLayout();
        var el = (FrameworkElement)w.Content;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth), (int)Math.Ceiling(el.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(el);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var fs = File.Create(png)) enc.Save(fs);
        w.Close();
    }

    Window MakeAsk(string title, string text, string[] buttons, Action<int> onPick)
    {
        var w = new Window
        {
            Owner = IsVisible ? this : null,
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            FontFamily = FontFamily, Title = "Scarlett Launcher",
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 20), LineHeight = 19 });
        var bw = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Length; i++)
        {
            int n = i;
            var b = new Button { Content = buttons[i], Style = (Style)root.FindResource("Btn"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 8, 16, 8) };
            if (i == 0) { b.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x4F, 0x8B)); b.Foreground = Brushes.White; }
            b.Click += (s, e) => { onPick(n); w.Close(); };
            bw.Children.Add(b);
        }
        // Le bouton principal en dernier, a droite, comme dans Windows.
        var first = bw.Children[0]; bw.Children.RemoveAt(0); bw.Children.Add(first);
        sp.Children.Add(bw);
        w.Content = new Border
        {
            Width = 480, Padding = new Thickness(24, 20, 24, 20), CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x19, 0x26)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x33, 0x48)), BorderThickness = new Thickness(1),
            Child = sp,
        };
        w.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
        w.MouseLeftButtonDown += (s, e) => { try { w.DragMove(); } catch { } };
        return w;
    }

    string SelfNotes()
    {
        // Notes ecrites pour les utilisateurs : puces lisibles, sans la mise en forme GitHub.
        var lines = Regex.Replace(selfInfo?.Notes ?? "", @"\r", "").Split('\n')
            .Select(l => Regex.Replace(l.Trim(), @"\*\*|`|^#+\s*", ""))
            .Where(l => l != "")
            .Select(l => Regex.IsMatch(l, @"^[-*•]\s") ? "•  " + l.Substring(2).Trim() : l)
            .Take(8).ToList();
        var notes = lines.Count == 0 ? "Corrections et petites améliorations." : string.Join("\n", lines);
        return notes.Length > 600 ? notes.Substring(0, 600) + "…" : notes;
    }

    // Une seule fois, au lancement : nouvelle version du launcher (puis de larp, si c'est sa page). Jamais de recherche en fond.
    async Task StartupNotices()
    {
        if (Program.Capturing || Running || busy || MenuLocked || askOpen) return;
        if (SelfUpdate.IsNewer(selfInfo) && !selfBusy && cfg.IgnoredSelf != selfInfo.Tag)
        {
            var r = Ask("Nouvelle version du launcher", $"La version {selfInfo.Tag} est disponible (tu as la v{V(SelfUpdate.Current)}).\n\nCe qui change :\n{SelfNotes()}\n\nÇa prend quelques secondes : le launcher se ferme et se rouvre tout seul.",
                "Mettre à jour", "Plus tard", "Ignorer cette version");
            if (r == 0) { await OnSelfUpdate(true); return; }
            if (r == 2) { cfg.IgnoredSelf = selfInfo.Tag; cfg.Save(); }
        }
        LarpNotice();
    }

    // Nouvelle version de larp : une fois par ouverture de Scarlett, et seulement sur la page de larp (sa carte l'annonce deja sur l'accueil).
    // Seulement si une version est deja installee : sinon l'assistant s'en occupe.
    bool larpNoticeDone;
    void LarpNotice()
    {
        if (larpNoticeDone || nav.Current != Page.Larp || Program.Capturing || Running || busy || MenuLocked || askOpen) return;
        if (latest != null && cur != null && InstalledLatest == null && latest.NewerThan(cur.Tag) && cfg.IgnoredLarp != latest.Tag)
        {
            larpNoticeDone = true;
            var r = Ask("Nouvelle version de larp", $"larp {latest.Tag} ({(latest.Stable ? "version stable" : "version bêta")}) est disponible pour ta carte {(Vendor == "amd" ? "AMD" : Vendor == "intel" ? "Intel Arc" : "NVIDIA")}.\nTu utilises : {cur.Label}.\n\nElle s'installe à côté : ta version actuelle, tes réglages et tes saves sont gardés, tu peux revenir en arrière.",
                "Voir la nouvelle version", "Plus tard", "Ignorer cette version");
            if (r == 0) { shown = latest; Open(Page.Upd); }
            if (r == 2) { cfg.IgnoredLarp = latest.Tag; cfg.Save(); RefreshUpdPill(); }
        }
    }

    // ---------------- Accueil : changer de version installee d'un clic
    System.Windows.Controls.Primitives.Popup homeVerPop;

    void ShowVersionMenu()
    {
        var btn = F<Button>("VerBtn");
        var list = new StackPanel();
        string Kind(Install i) { var r = releases.FirstOrDefault(x => Release.Same(x.Tag, i.Tag)); return r == null ? "" : "  ·  " + r.Kind; }
        foreach (var i in installs)
        {
            var inst = i;
            bool active = cur != null && i.Dir == cur.Dir;
            var g = new Grid { Width = 300 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = active ? "✓" : "", Foreground = OkBrush, FontSize = 13 });
            var t = new TextBlock { Text = i.Label + Kind(i), Foreground = Brushes.White, FontSize = 13, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal };
            Grid.SetColumn(t, 1); g.Children.Add(t);
            var b = new Button { Content = g, Style = (Style)root.FindResource("Btn"), Background = Brushes.Transparent, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 1, 0, 1), IsEnabled = !Running || active };
            b.Click += (s, e) => { homeVerPop.IsOpen = false; if (!active) { SelectInstall(inst); RefreshAll(); } };
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(b);
            if (!active)
            {
                // Corbeille : supprimer une version qu'on n'utilise pas (confirmation, part dans la corbeille Windows).
                var del = new Button { Content = "🗑", Style = (Style)root.FindResource("Btn"), Background = Brushes.Transparent, Foreground = MutedBrush, Padding = new Thickness(8, 6, 8, 6), ToolTip = "Supprimer cette version", IsEnabled = !Running };
                del.Click += (s, e) => { homeVerPop.IsOpen = false; DeleteInstall(inst); };
                Grid.SetColumn(del, 1);
                row.Children.Add(del);
            }
            list.Children.Add(row);
        }
        if (Running) list.Children.Add(new TextBlock { Text = "Ferme le jeu pour changer de version.", Foreground = MutedBrush, FontSize = 11.5, Margin = new Thickness(10, 4, 10, 2) });
        var more = new Button { Content = "+  Installer une autre version…", Style = (Style)root.FindResource("Link"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 8, 10, 4) };
        more.Click += (s, e) => { homeVerPop.IsOpen = false; OnUpdPill(); };
        list.Children.Add(more);
        homeVerPop = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = btn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4,
            StaysOpen = false, AllowsTransparency = true,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x1D, 0x2C)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x33, 0x48)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Child = list,
            },
        };
        homeVerPop.IsOpen = true;
    }

    // ---------------- Choix de la version de larp (liste deroulante : stables puis versions de test)
    Button verBtn;
    System.Windows.Controls.Primitives.Popup verPop;
    StackPanel verList;
    DateTime verClosedAt;

    void BuildVersionPicker()
    {
        var head = F<StackPanel>("UpdHead");
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        row.Children.Add(new TextBlock { Text = "Version à installer :", Foreground = MutedBrush, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        verBtn = new Button { Style = (Style)root.FindResource("Btn"), Padding = new Thickness(14, 7, 14, 7) };
        verList = new StackPanel();
        verPop = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = verBtn,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            VerticalOffset = 4,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x1D, 0x2C)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x33, 0x48)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Child = new ScrollViewer { Content = verList, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            },
        };
        verPop.Closed += (s, e) => verClosedAt = DateTime.Now;
        // Un clic sur le bouton pendant que la liste est ouverte la ferme (sans la rouvrir aussitot).
        verBtn.Click += (s, e) => { if ((DateTime.Now - verClosedAt).TotalMilliseconds > 250) verPop.IsOpen = true; };
        row.Children.Add(verBtn);
        row.Children.Add(verPop);
        head.Children.Insert(0, row);
    }

    void RefreshVersionPicker()
    {
        if (verBtn == null || shown == null) return;
        verBtn.Content = $"{shown.Tag}  ·  {shown.Kind}   ▾";
        verList.Children.Clear();
        void Group(string title, string help, IEnumerable<Release> rs)
        {
            var l = rs.ToList();
            if (l.Count == 0) return;
            verList.Children.Add(new TextBlock { Text = title, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0xA8)), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, verList.Children.Count == 0 ? 4 : 12, 8, 0) });
            verList.Children.Add(new TextBlock { Text = help, Foreground = MutedBrush, FontSize = 11.5, Margin = new Thickness(8, 1, 8, 4) });
            foreach (var r in l) verList.Children.Add(VersionItem(r));
        }
        Group("STABLES", "Versions officielles : le meilleur choix pour jouer.", releases.Where(r => r.Stable));
        Group("BÊTA", "Plus récentes, mais parfois des bugs.", releases.Where(r => !r.Stable));
    }

    // Verification : la liste deroulante s'affiche dans sa propre fenetre, on la rend a part.
    public void CaptureVersionList(string png)
    {
        if (verPop?.Child is not FrameworkElement el) return;
        el.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        el.Arrange(new Rect(el.DesiredSize));
        el.UpdateLayout();
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth), (int)Math.Ceiling(el.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(el);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(png);
        enc.Save(fs);
    }

    Button VersionItem(Release r)
    {
        var inst = InstalledOf(r);
        string state = inst == null ? "" : cur != null && inst.Dir == cur.Dir ? "utilisée" : "installée";
        var g = new Grid { Width = 380 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = r.Tag, FontSize = 13.5, Foreground = Brushes.White, FontWeight = r == shown ? FontWeights.Bold : FontWeights.Normal });
        if (r == latest && (cur == null || latest.NewerThan(cur.Tag) || Release.Same(latest.Tag, cur.Tag))) left.Children.Add(new TextBlock { Text = "  conseillée", FontSize = 12, Foreground = OkBrush, VerticalAlignment = VerticalAlignment.Center });
        var right = new TextBlock { Text = r.Published.ToString("dd/MM") + (state != "" ? "  ·  " + state : ""), FontSize = 12, Foreground = state == "utilisée" ? OkBrush : MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 1);
        g.Children.Add(left); g.Children.Add(right);
        var b = new Button { Content = g, Style = (Style)root.FindResource("Btn"), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 1, 0, 1),
            Background = r == shown ? new SolidColorBrush(Color.FromRgb(0x3A, 0x1E, 0x33)) : Brushes.Transparent };
        b.Click += (s, e) => { shown = r; verPop.IsOpen = false; FillUpdatePage(); };
        return b;
    }
}

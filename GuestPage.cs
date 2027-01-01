// Moteurs invites (WingVIn, Suspect, VODKA) dans Scarlett : copie de la sauvegarde, ouverture et integration de leur fenetre, rangement a
// cote de l'heure, fermeture. Ce qui est propre a chacun est dans VodkaPage.cs et SelfUpdatingPage.cs, et sa fenetre dans EngineHost.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ScarlettLauncher;

public partial class MainWin
{
    readonly VodkaEngine vodka = new();
    GuestEngine[] Guests => SelfUpdating.Cast<GuestEngine>().Append(vodka).ToArray();
    bool GuestInGame => Guests.Any(g => g.GameOpen);
    GuestEngine hosted; // moteur dont la fenetre est dans Scarlett (host), ou le dernier a l'avoir ete
    bool guestInstalling, userChose, guestOpening;

    void ChooseLarp(bool remember)
    {
        if (guestInstalling || guestOpening) return;
        userChose = true;
        cfg.Engine = remember ? "larp" : "ask"; cfg.Save();
        EnterLarp();
    }

    // ---------------- La sauvegarde suit le moteur
    // Copies de secours des sauvegardes remplacees, a cote du launcher : elles restent meme si une version de larp
    // ou un autre moteur est desinstalle.
    static string SavesBackupRoot => Path.Combine(Config.Dir, "sauvegardes-avant-copie");

    // Moteur de la derniere partie lancee d'ici, ou null si c'est « to ». Tant que rien n'est note, celui qui a la partie la plus recente ;
    // mais jamais vers larp, ou un vieux dossier ne doit pas revenir tout seul.
    SaveSide LastPlayed(string to)
    {
        if (cfg.LastEngine == to) return null;
        var larp = cur == null ? null : new SaveSide("larp", cur.DataDir);
        if (cfg.LastEngine == "larp" && larp != null) return larp;
        if (Guests.FirstOrDefault(g => g.Id == cfg.LastEngine) is GuestEngine last) return new SaveSide(last.Name, last.TitleData);
        if (to == "larp") return null;
        return SaveSides(to).OrderByDescending(s => Saves.Newest(s.TitleData)).FirstOrDefault();
    }

    // Tous les dossiers ou peut se trouver une partie : chaque version de larp, et chaque moteur (sauf « except »).
    List<SaveSide> SaveSides(string except = null)
    {
        var all = new List<SaveSide>();
        if (except != "larp") all.AddRange(installs.OrderByDescending(i => i == cur).Select(i => new SaveSide(i == cur ? "larp" : i.Folder, i.DataDir)));
        foreach (var g in Guests.Where(g => g.Id != except))
            try { all.AddRange(g.SaveTargets); } catch (IOException) { } // ses donnees sont sur un disque debranche
        return all;
    }

    // Amene a « to » la bonne partie. D'abord la suite sure de la sienne, ou qu'elle soit (jouee hors de Scarlett, ou avec une autre version de
    // larp). Puis celle du dernier moteur lance d'ici, avec une question si on ne sait pas laquelle est la bonne. Renvoie d'ou elle vient, ou null.
    SaveSide BringSave(string id, SaveSide to)
    {
        SaveSide came = null;
        Saves.FinishInterrupted(to.TitleData, SavesBackupRoot);
        if (Saves.LatestSequel(SaveSides(), to) is SaveSide sequel && Saves.Carry(sequel, to, SavesBackupRoot, AskWhichSave)) came = sequel;
        if (LastPlayed(id) is SaveSide last && Saves.Carry(last, to, SavesBackupRoot, AskWhichSave)) came = last;
        return came;
    }

    // On ne sait pas si l'une est la suite de l'autre. Reponses dans l'ordre : garder, prendre l'autre. Fermer la question : on ne lance rien.
    bool? AskWhichSave(SaveSide newer, SaveSide here)
    {
        var (title, text, buttons) = SaveQuestion(newer.Name, Saves.Newest(newer.TitleData), here.Name, Saves.Newest(here.TitleData));
        int answer = Ask(title, text, buttons);
        if (answer == 1 && (GuestInGame || Ops.Larps().Length > 0)) { MenuSay("Le jeu a été lancé entre-temps : ferme-le, puis recommence."); return null; }
        return answer switch { 0 => false, 1 => true, _ => null };
    }

    static (string title, string text, string[] buttons) SaveQuestion(string newer, DateTime newerUtc, string here, DateTime hereUtc)
    {
        string When(DateTime utc) => utc.ToLocalTime().ToString("d MMMM 'à' HH:mm", CultureInfo.GetCultureInfo("fr-FR"));
        return ("Quelle partie veux-tu garder ?",
            $"Tu as une partie dans {here} et une autre dans {newer}. Scarlett n'est pas sûr que l'une soit la suite de l'autre.\n\n•  {here} : jouée le {When(hereUtc)}\n•  {newer} : jouée le {When(newerUtc)}, la plus récente\n\n"
            + $"Tu vas jouer avec {here}. Si tu prends la partie {newer}, celle de {here} est gardée dans le dossier « {Path.GetFileName(SavesBackupRoot)} », à côté de Scarlett.\n\n"
            + "Pour garder deux parties séparées, décoche « Copier ma sauvegarde quand je change de moteur » sur l'accueil.",
            new[] { $"Garder celle de {here}", $"Prendre celle de {newer}" });
    }

    public void CaptureSaveAsk(string png)
    {
        var (title, text, buttons) = SaveQuestion("Suspect", new DateTime(2027, 1, 2, 20, 15, 0, DateTimeKind.Utc), "larp", new DateTime(2026, 12, 31, 5, 55, 0, DateTimeKind.Utc));
        CaptureAsk(png, title, text, buttons);
    }

    // Avant de lancer larp : ramene la sauvegarde du moteur invite si on vient de jouer avec lui (et seulement dans ce cas) et si elle est
    // plus recente. Renvoie false si l'utilisateur prefere ne pas lancer.
    string broughtToLarp;
    bool CarrySavesToLarp()
    {
        broughtToLarp = null;
        if (!cfg.SaveFollows) return true;
        try
        {
            if (BringSave("larp", new SaveSide("larp", cur.DataDir)) is SaveSide from) broughtToLarp = from.Name;
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            return MessageBox.Show("Ta dernière sauvegarde n'a pas pu être ramenée : " + ex.Message
                + "\n\nTa partie larp n'a pas été touchée. Lancer quand même avec elle ?", "Scarlett Launcher",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }
    }

    // On passe sur un moteur invite : la sauvegarde du dernier moteur utilise le suit, si ce n'etait pas deja lui (une partie plus
    // ancienne mais voulue n'est pas ecrasee sans qu'on ait joue ailleurs entre-temps).
    // Jamais pendant une partie : il ecrit dans ces fichiers. Si la copie echoue, rien n'a change.
    void SwitchTo(GuestEngine engine)
    {
        if (engine.GameOpen) return;
        if (cfg.SaveFollows)
        {
            try { foreach (var to in engine.SaveTargets) BringSave(engine.Id, to); }
            catch (Exception ex) when (ex is not OperationCanceledException) { throw new IOException("ta sauvegarde n'a pas pu être copiée (" + ex.Message.TrimEnd('.') + "). Réessaie, ou décoche « Copier ma sauvegarde quand je change de moteur ».", ex); }
        }
        cfg.LastEngine = engine.Id; cfg.Save();
    }

    // ---------------- Ouverture
    // Ce qui est commun avant d'ouvrir un moteur. Faux : c'est deja regle (session reprise), ou la personne vient d'etre prevenue.
    bool ReadyToOpen(GuestEngine engine, bool remember, bool byUser)
    {
        if (guestInstalling || guestOpening) return false;
        if (byUser) userChose = true;
        // Le launcher est en train de se mettre a jour (il va se fermer et se rouvrir) : on attend.
        if (selfBusy) { MenuSay("Le launcher se met à jour, il va se rouvrir : réessaie dans un instant."); return false; }
        if (PlayingElsewhere(engine)) return false;
        bool attached = host?.Attached == true;
        if (attached && hosted.Id != engine.Id) { MenuSay($"{hosted.Name} est encore ouvert dans Scarlett : ferme-le avant d'ouvrir {engine.Name}."); return false; }
        cfg.Engine = remember ? engine.Id : "ask"; cfg.Save();
        if (attached)
        {
            // La session reste ouverte derriere l'accueil si la copie echoue.
            try { SwitchTo(engine); }
            catch (OperationCanceledException) { return false; } // question sur la sauvegarde fermee sans repondre
            catch (Exception ex) { MenuSay($"Impossible de reprendre {engine.Name} : " + ex.Message, BadBrush); return false; }
            host.Restore();
            Show(Page.EnginePage);
            return false;
        }
        if (engine.GameOpen) { MenuSay($"Le jeu tourne déjà avec {engine.Name}."); return false; }
        return true;
    }

    // Partie en cours avec un autre moteur (Scarlett rouvert pendant une partie, par exemple) : pas de deuxieme jeu en meme temps,
    // ni de copie d'une sauvegarde en train d'etre ecrite.
    bool PlayingElsewhere(GuestEngine engine)
    {
        var playing = Ops.Larps().Length > 0 ? "larp" : Guests.FirstOrDefault(g => g.Id != engine.Id && g.GameOpen)?.Name;
        if (playing != null) MenuSay($"Le jeu tourne déjà avec {playing} : ferme-le avant d'ouvrir {engine.Name}.");
        return playing != null;
    }

    // Installe un moteur avec la barre de progression de l'accueil, verrouille jusqu'au bout. Renvoie l'erreur, ou null.
    async Task<Exception> InstallGuest(Func<IProgress<(int pct, string msg)>, Task> install)
    {
        var bar = F<ProgressBar>("MenuBar");
        guestInstalling = true;
        RefreshMenuLock();
        bar.Value = 0; bar.Visibility = Visibility.Visible;
        try
        {
            await install(new Progress<(int pct, string msg)>(p => { if (guestInstalling) { bar.Value = p.pct; MenuSay(p.msg, SoftBrush); } }));
            return null;
        }
        catch (Exception ex) { return ex; }
        finally
        {
            guestInstalling = false;
            bar.Visibility = Visibility.Collapsed;
            RefreshMenuLock();
            RefreshCards();
        }
    }

    // prepare : ce que le moteur attend a sa premiere ouverture. start : ouvre son launcher.
    async Task OpenGuest(GuestEngine engine, Action prepare, Func<Process> start)
    {
        if (PlayingElsewhere(engine)) return; // lancee pendant l'installation
        try
        {
            Directory.CreateDirectory(engine.TitleData);
            SwitchTo(engine);
            prepare();
            bool already = engine.LauncherOpen;
            using var process = already ? null : start();
            // Scarlett reste ouvert, comme avec larp. La sauvegarde reviendra vers larp au prochain « Jouer » ici.
            MenuSay(already ? $"{engine.Name} est déjà ouvert : lance ta partie depuis sa fenêtre." : $"Ouverture de {engine.Name}…", SoftBrush);
            guestOpening = true;
            RefreshMenuLock();
            if (process != null)
            {
                await Embed(engine, process);
                if (host == null) MenuSay(process.HasExited ? $"{engine.Name} s'est fermé." : $"{engine.Name} est ouvert dans sa propre fenêtre.", SoftBrush);
            }
            else if (engine.LauncherVisible && !inTray) ToTray();
        }
        catch (OperationCanceledException) { } // question sur la sauvegarde fermee sans repondre
        catch (Exception ex)
        {
            if (host != null) LeaveGuest();
            MenuSay($"{engine.Name} n'a pas pu s'ouvrir : " + ex.Message, BadBrush);
        }
        finally
        {
            guestOpening = false;
            RefreshMenuLock();
            RefreshCards();
        }
    }

    // ---------------- Scarlett a cote de l'heure
    // Pendant un moteur invite, Scarlett se range a cote de l'heure (comme Discord) : un clic sur son icone le ramene.
    System.Windows.Forms.NotifyIcon tray;
    bool inTray;
    int guestGone;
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
            inTray = true; guestGone = 0;
            Hide();
#if !TEST
            tray.ShowBalloonTip(5000, "Scarlett est toujours là", cfg.DiscordStatus && Vodka.LauncherOpen ? "Il s'est rangé à côté de l'heure, pour ton statut Discord." : "Il s'est rangé à côté de l'heure.", System.Windows.Forms.ToolTipIcon.None);
#endif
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

    // Moteur ferme pour de bon (une quinzaine de secondes, le temps qu'une fenetre laisse la place au jeu) : Scarlett revient a
    // l'ecran, sans prendre la main sur ce que la personne fait. Appele toutes les 3 secondes.
    void TrayTick()
    {
        if (!inTray || Guests.Any(g => g.GameOpen || g.LauncherOpen)) guestGone = 0;
        else if (++guestGone >= 5) { guestGone = 0; FromTray(false); }
    }

    // ---------------- Fenetre integree
    EngineHost host;
    readonly MinimizeWithGame gameMinimize = new();
    double menuMinWidth, menuMinHeight;

    // La fenetre integree suit Scarlett, et inversement (une fois par seconde).
    void EngineWindowTick()
    {
        if (gameMinimize.Following && gameMinimize.Tick(WindowState == WindowState.Minimized, hosted.GameOpen)) SystemCommands.RestoreWindow(this);
        if (host == null) return;
        bool shown = nav.Current == Page.EnginePage;
        if (!host.Attached)
        {
            ReleaseGuestWindow();
            if (!shown) return;
            Show(Page.Home);
            // Apres une mise a jour, par exemple : il se relance tout seul, et Scarlett n'integre que ce qu'il a ouvert.
            if (hosted.LauncherVisible) MenuSay($"{hosted.Name} s'est rouvert dans sa propre fenêtre.", SoftBrush);
            return;
        }
        if (!shown || WindowState == WindowState.Minimized) return;
        switch (host.Check())
        {
            case EngineWindow.InPlace: host.RefreshLayout(); break;
            case EngineWindow.Minimized: WindowState = WindowState.Minimized; gameMinimize.Minimized(); break;
            // Son bouton « agrandir » vaut pour la fenetre entiere, dans les deux sens.
            case EngineWindow.Maximized: WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
        }
    }

    bool leaving; // Scarlett est deja cache, le moteur a ete prie de se fermer

    void OnClosingGuest(object sender, System.ComponentModel.CancelEventArgs e)
    {
        guestInstall?.Cancel();
        if (guestInstalling && !Vodka.TryStopInstall())
        {
            e.Cancel = true;
            MenuSay("Les fichiers de VODKA sont en cours de remplacement : attends la fin avant de fermer Scarlett.");
            return;
        }
        if (!leaving && host?.Attached == true && !host.Responding
            && MessageBox.Show($"{hosted.Name} ne répond plus. Si tu fermes Scarlett maintenant, sa fenêtre se fermera aussi.\n\nFermer quand même ?",
                "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        // Ouvert dans Scarlett, il se ferme avec lui. Sauf pendant une partie, et sauf si Scarlett ne se ferme que pour se mettre a jour.
        if (!leaving && host?.Attached == true && host.Responding && !hosted.GameOpen && !selfBusy)
        {
            e.Cancel = true;
            leaving = true;
            Dispatcher.BeginInvoke(new Action(CloseWithGuest)); // une fenetre ne peut ni se cacher ni se refermer pendant cet evenement
            return;
        }
        ReleaseGuestWindow();
    }

    // Sans bloquer : sa fenetre previent la notre en se fermant, et attendrait une reponse.
    async void CloseWithGuest()
    {
        Hide();
        host?.AskToClose();
        // Encore la apres 5 secondes : il finit quelque chose ou pose une question. Sa fenetre lui est rendue, a lui de voir.
        for (int i = 0; i < 50 && host?.Attached == true; i++) await Task.Delay(100);
        Close();
    }

    async Task Embed(GuestEngine engine, Process process)
    {
        // La fenetre est d'abord masquee. Ne rattacher que celle du processus lance ici.
        for (int attempt = 0; attempt < 150; attempt++) // 30 secondes au plus : Suspect montre d'abord son logo, et un antivirus peut le retenir
        {
            if (process.HasExited || !IsVisible || nav.Current != Page.Home) return;
            var hwnd = EngineHost.FindWindow(process.Id, engine.WindowClass);
            // Sur un PC lent, la fenetre est visible avant de repondre : on lui laisse le temps.
            if (hwnd == IntPtr.Zero || !EngineHost.Responds(hwnd))
            {
                await Task.Delay(200);
                continue;
            }

            menuMinWidth = MinWidth;
            menuMinHeight = MinHeight;
            host = new EngineHost();
            hosted = engine;
            F<Border>("EnginePage").Child = host;
            Show(Page.EnginePage);
            UpdateLayout();
            if (host.Attach(hwnd, process.Id)) return;
            LeaveGuest();
            if (EngineHost.Responds(hwnd)) break; // vrai refus, pas une lenteur
        }
        // Un autre niveau de privileges ou un DPI incompatible laisse le moteur autonome.
        if (engine.LauncherVisible && !inTray) ToTray();
    }

    void ReleaseGuestWindow()
    {
        if (host == null) return;
        host.Detach();
        F<Border>("EnginePage").Child = null;
        host.Dispose();
        host = null;
        MinWidth = menuMinWidth;
        MinHeight = menuMinHeight;
    }

    void LeaveGuest()
    {
        ReleaseGuestWindow();
        Show(Page.Home);
    }
}

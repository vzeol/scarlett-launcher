// Passage d'un moteur a l'autre, et page de VODKA : installer, ouvrir, integrer sa fenetre, la suivre, la rendre en fermant.
// Les fichiers de VODKA sont geres dans Vodka.cs, sa fenetre dans VodkaHost.cs.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ScarlettLauncher;

public partial class MainWin
{
    // ---------------- Moteurs : larp (cartes AMD, ce launcher) ou VODKA (cartes NVIDIA, son propre launcher)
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

    void ChooseLarp(bool remember)
    {
        if (vodkaInstalling || vodkaOpening) return;
        userChose = true;
        cfg.Engine = remember ? "larp" : "ask"; cfg.Save();
        EnterLarp();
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
#if !TEST
            tray.ShowBalloonTip(5000, "Scarlett est toujours là", cfg.DiscordStatus ? "Il s'est rangé à côté de l'heure, pour ton statut Discord." : "Il s'est rangé à côté de l'heure.", System.Windows.Forms.ToolTipIcon.None);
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

    VodkaHost vodkaHost;
    readonly MinimizeWithGame gameMinimize = new();
    double menuMinWidth, menuMinHeight;
    bool vodkaInstalling, userChose, vodkaOpening;

    // La fenetre integree suit Scarlett, et inversement (une fois par seconde).
    void VodkaWindowTick()
    {
        if (gameMinimize.Following && gameMinimize.Tick(WindowState == WindowState.Minimized, Vodka.GameOpen)) SystemCommands.RestoreWindow(this);
        if (vodkaHost == null) return;
        bool shown = nav.Current == Page.VodkaPage;
        if (!vodkaHost.Attached)
        {
            ReleaseVodkaWindow();
            if (shown) Show(Page.Home);
            return;
        }
        if (!shown || WindowState == WindowState.Minimized) return;
        switch (vodkaHost.Check())
        {
            case VodkaWindow.InPlace: vodkaHost.RefreshLayout(); break;
            case VodkaWindow.Minimized: WindowState = WindowState.Minimized; gameMinimize.Minimized(); break;
            // Son bouton « agrandir » vaut pour la fenetre entiere, dans les deux sens.
            case VodkaWindow.Maximized: WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
        }
    }

    void OnClosingVodka(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (vodkaInstalling && !Vodka.TryStopInstall())
        {
            e.Cancel = true;
            MenuSay("Les fichiers de VODKA sont en cours de remplacement : attends la fin avant de fermer Scarlett.");
            return;
        }
        if (vodkaHost?.Attached == true && !vodkaHost.Responding
            && MessageBox.Show("VODKA ne répond plus. Si tu fermes Scarlett maintenant, sa fenêtre se fermera aussi.\n\nFermer quand même ?",
                "Scarlett Launcher", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        ReleaseVodkaWindow();
    }

    async Task EmbedVodka(Process process)
    {
        // La fenetre Tauri est d'abord masquee. Ne rattacher que celle du processus lance ici.
        for (int attempt = 0; attempt < 50; attempt++)
        {
            if (process.HasExited || !IsVisible || nav.Current != Page.Home) return;
            var hwnd = VodkaHost.FindWindow(process.Id);
            // Sur un PC lent, la fenetre est visible avant de repondre : on lui laisse le temps.
            if (hwnd == IntPtr.Zero || !VodkaHost.Responds(hwnd))
            {
                await Task.Delay(200);
                continue;
            }

            menuMinWidth = MinWidth;
            menuMinHeight = MinHeight;
            vodkaHost = new VodkaHost();
            F<Border>("VodkaPage").Child = vodkaHost;
            Show(Page.VodkaPage);
            UpdateLayout();
            if (vodkaHost.Attach(hwnd, process.Id)) return;
            LeaveVodka();
            if (VodkaHost.Responds(hwnd)) break; // vrai refus, pas une lenteur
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
        Show(Page.Home);
    }

    // On passe sur VODKA : la sauvegarde de larp le suit si la derniere partie lancee d'ici n'etait pas VODKA (une partie
    // VODKA plus ancienne mais voulue n'est pas ecrasee par larp sans qu'on y ait joue entre-temps).
    // Jamais pendant une partie VODKA : il ecrit dans ces fichiers. Si la copie echoue, rien n'a change.
    void SwitchToVodka()
    {
        if (Vodka.GameOpen) return;
        if (cur != null && cfg.SaveFollows && cfg.LastEngine != "vodka")
        {
            try { Vodka.CarrySaves(cur.DataDir, Vodka.TitleData, SavesBackupRoot); }
            catch (Exception ex) { throw new IOException("ta sauvegarde de larp n'a pas pu être copiée (" + ex.Message.TrimEnd('.') + "). Réessaie, ou décoche « Copier ma sauvegarde quand je change de moteur ».", ex); }
        }
        cfg.LastEngine = "vodka"; cfg.Save();
    }

    bool vodkaReplaceFailed; // depuis l'ouverture de Scarlett : on ne redemande pas a chaque clic

    // La question n'est posee que si la personne n'a pas deja choisi de garder cette version.
    bool AskAboutVodka(string installed) => !vodkaReplaceFailed && cfg.IgnoredVodka != installed;

    // Reponses dans l'ordre : remplacer, garder.
    static (string title, string text, string[] buttons) ReplaceQuestion(VodkaOffer offer, string installed)
    {
        const string kept = "\n\nTes mods, tes réglages et tes sauvegardes sont gardés.";
        return offer == VodkaOffer.Older
            ? ("Mettre à jour VODKA ?", $"Tu as la {installed}, la v{Vodka.Version} est la dernière. VODKA n'est plus maintenu : la version installée par Scarlett ne cherche donc plus de mises à jour." + kept,
                new[] { "Mettre à jour", "Garder la mienne" })
            : ("Remplacer VODKA ?", "VODKA n'est plus maintenu, mais le tien cherche encore des mises à jour à une adresse abandonnée. Si quelqu'un la reprenait, il pourrait te proposer un faux programme.\n\n"
                + $"Scarlett peut le remplacer par la même version ({installed}), qui ne cherche plus de mises à jour." + kept,
                new[] { "Remplacer", "Garder la mienne" });
    }

    public void CaptureVodkaAsk(string png, VodkaOffer offer, string installed)
    {
        var (title, text, buttons) = ReplaceQuestion(offer, installed);
        CaptureAsk(png, title, text, buttons);
    }

    // Lien de l'accueil, apres un refus ou un echec : la question est posee de nouveau.
    void ReplaceVodka(bool remember)
    {
        vodkaReplaceFailed = false;
        cfg.IgnoredVodka = ""; cfg.Save();
        OpenVodka(remember, onlyReplace: true);
    }

    async void OpenVodka(bool remember, bool byUser = true, bool onlyReplace = false)
    {
        if (vodkaInstalling || vodkaOpening) return;
        if (byUser) userChose = true;
        // Le launcher est en train de se mettre a jour (il va se fermer et se rouvrir) : on attend.
        if (selfBusy) { MenuSay("Le launcher se met à jour, il va se rouvrir : réessaie dans un instant."); return; }
        // Scarlett rouvert pendant une partie larp : pas de deuxieme jeu en meme temps.
        if (Ops.Larps().Length > 0) { MenuSay("Le jeu tourne déjà avec larp : ferme-le avant d'ouvrir VODKA."); return; }
        cfg.Engine = remember ? "vodka" : "ask"; cfg.Save();
        if (vodkaHost?.Attached == true)
        {
            // La session reste ouverte derriere l'accueil si la copie echoue.
            try { SwitchToVodka(); }
            catch (Exception ex) { MenuSay("Impossible de reprendre VODKA : " + ex.Message, BadBrush); return; }
            vodkaHost.Restore();
            Show(Page.VodkaPage);
            return;
        }
        if (Vodka.GameOpen) { MenuSay("Le jeu tourne déjà avec VODKA."); return; }
        var installed = Vodka.Installed;
        var previousVersion = installed ? Vodka.VersionText() : null;
        var offer = Vodka.LauncherOpen ? VodkaOffer.None : Vodka.Offer();
        bool update = false;
        if (offer != VodkaOffer.None && AskAboutVodka(previousVersion))
        {
            var (title, text, buttons) = ReplaceQuestion(offer, previousVersion);
            int answer = Ask(title, text, buttons);
            if (answer < 0) return;
            update = answer == 0;
            if (!update)
            {
                cfg.IgnoredVodka = previousVersion; cfg.Save();
                if (onlyReplace) { RefreshCards(); return; }
            }
        }
        if (!installed || update)
        {
            var bar = F<ProgressBar>("MenuBar");
            vodkaInstalling = true;
            RefreshMenuLock();
            bar.Value = 0; bar.Visibility = Visibility.Visible;
            try
            {
                await Vodka.Install(new Progress<(int pct, string msg)>(p => { if (vodkaInstalling) { bar.Value = p.pct; MenuSay(p.msg, SoftBrush); } }), previousVersion);
            }
            catch (Exception ex)
            {
                vodkaReplaceFailed = update;
                MenuSay(update ? "VODKA n'a pas été remplacé : " + ex.Message + (Vodka.Installed ? "\nTu peux toujours l'ouvrir en cliquant sur sa carte." : "")
                    : "VODKA n'a pas pu s'installer : " + ex.Message + "\nRéessaie ou télécharge le ZIP pour une installation manuelle.", BadBrush);
                if (!update) F<Button>("MenuZip").Visibility = Visibility.Visible;
                return;
            }
            finally
            {
                vodkaInstalling = false;
                bar.Visibility = Visibility.Collapsed;
                RefreshMenuLock();
                RefreshCards();
            }
        }
        try
        {
            // Le dossier de donnees que le launcher de VODKA utilise vraiment (il peut avoir ete change chez lui).
            var td = Vodka.TitleData;
            Directory.CreateDirectory(td);
            SwitchToVodka();
            // Premiere ouverture de VODKA : il reprend les reglages d'image de la version larp actuelle.
            var ini = Path.Combine(td, "settings.ini");
            if (cur != null && !File.Exists(ini) && File.Exists(cur.SettingsIni)) File.Copy(cur.SettingsIni, ini);
            bool already = Vodka.LauncherOpen;
            using var process = already ? null : Process.Start(new ProcessStartInfo(Vodka.LauncherExe) { UseShellExecute = true, WorkingDirectory = Vodka.Dir });
            // Scarlett reste ouvert, comme avec larp : il affiche le statut Discord pendant la partie (VodkaTick).
            // La sauvegarde reviendra vers larp au prochain "Jouer" ici.
            MenuSay(already ? "VODKA est déjà ouvert : lance ta partie depuis sa fenêtre." : "Ouverture de VODKA…", SoftBrush);
            vodkaOpening = true;
            RefreshMenuLock();
            if (process != null)
            {
                await EmbedVodka(process);
                if (vodkaHost == null) MenuSay(process.HasExited ? "VODKA s'est fermé." : "VODKA est ouvert dans sa propre fenêtre.", SoftBrush);
            }
            else if (Vodka.LauncherVisible && !inTray) ToTray();
        }
        catch (Exception ex)
        {
            if (vodkaHost != null) LeaveVodka();
            MenuSay("VODKA n'a pas pu s'ouvrir : " + ex.Message, BadBrush);
        }
        finally
        {
            vodkaOpening = false;
            RefreshMenuLock();
            RefreshCards();
        }
    }
}

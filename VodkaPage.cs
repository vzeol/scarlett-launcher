// Ce qui est propre a VODKA : question de remplacement, installation, ouverture, statut Discord. Le reste est dans GuestPage.cs.
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ScarlettLauncher;

public partial class MainWin
{
    // Remplace par Suspect : sa carte ne reste que pour qui l'a deja (meme abime : elle sert alors a le reparer).
    static bool VodkaShown => Vodka.Installed || Vodka.VersionText() != "";

    // Partie VODKA en cours : meme statut Discord que pour larp. On attend que le titre soit charge, car vodka.exe
    // tourne aussi pour ses taches de preparation. Marche aussi si VODKA a ete ouvert sans passer par Scarlett.
    // (WingVIn et Suspect ont leur propre statut Discord.) Appele toutes les 3 secondes.
    bool vodkaShown;
    int vodkaWait;
    void VodkaPresenceTick(bool larpRunning)
    {
        if (larpRunning) vodkaShown = false; // le statut est celui de larp
        bool game = Vodka.GameOpen;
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
        if (!ReadyToOpen(vodka, remember, byUser)) return;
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
        if ((!installed || update) && await InstallGuest(prog => Vodka.Install(prog, previousVersion)) is Exception failure)
        {
            vodkaReplaceFailed = update;
            RefreshCards(); // le lien pour changer d'avis
            MenuSay(update ? "VODKA n'a pas été remplacé : " + failure.Message + (Vodka.Installed ? "\nTu peux toujours l'ouvrir en cliquant sur sa carte." : "")
                : "VODKA n'a pas pu s'installer : " + failure.Message + "\nRéessaie ou télécharge le ZIP pour une installation manuelle.", BadBrush);
            if (!update) OfferManual("Télécharger le ZIP de VODKA", Vodka.ArchiveUrl);
            return;
        }
        await OpenGuest(vodka, () =>
        {
            // Premiere ouverture : il reprend les reglages d'image de la version larp actuelle.
            var ini = Path.Combine(Vodka.TitleData, "settings.ini");
            if (cur != null && !File.Exists(ini) && File.Exists(cur.SettingsIni)) File.Copy(cur.SettingsIni, ini);
        }, () => Process.Start(new ProcessStartInfo(Vodka.LauncherExe) { UseShellExecute = true, WorkingDirectory = Vodka.Dir }));
    }
}

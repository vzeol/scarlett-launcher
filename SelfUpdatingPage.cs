// Moteurs qui cherchent eux-memes leurs mises a jour (WingVIn, Suspect) : a qui les conseiller, installation et ouverture.
// Le reste est dans GuestPage.cs, leurs fichiers dans WingVin.cs et Suspect.cs.
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ScarlettLauncher;

public partial class MainWin
{
    bool IsNvidia => Vendor == "nvidia";
    WingVin WingVin => new(Root); // suivent le dossier des versions, modifiable dans les reglages
    Suspect Suspect => new(Root, IsNvidia);
    SelfUpdatingEngine[] SelfUpdating => new SelfUpdatingEngine[] { WingVin, Suspect };

    // La carte de WingVIn n'est montree que si la carte graphique lui convient, ou s'il est deja la.
    bool WingVinShown => WingVin.Supports(gpu) || WingVin.Installed;
    // Nettement plus rapide que larp sur ces cartes : c'est lui qu'on y conseille.
    bool WingVinAdvised => !IsNvidia && WingVin.Supports(gpu);
    // Mesure sur un meme PC, sans compter la generation d'images (larp 1.4.2, WingVIn 0.1.22) : 39,8 contre 29,6 images/s, premiere preparation en 3 min contre 11.
    string[] WhyWingVin => Why(cur != null ? "larp" : null,
        "Plus fluide : environ 40 images/s au lieu de 30 avec larp, sur une RX 7900 XTX",
        "Premier lancement bien plus court");
    // Mesures des joueurs NVIDIA sous Windows (PortWatch, 01/01/2027) : 0,03 plantage par heure avec Suspect, 0,2 avec la suite de VODKA. Une version presque chaque jour.
    string[] WhySuspect => Why(Vodka.Installed ? "VODKA" : cur != null ? "larp" : null,
        "Stable : très peu de plantages chez les joueurs NVIDIA",
        "Bien suivi : mis à jour très souvent");

    // from : le moteur que le joueur a deja, dont la partie suivra.
    string[] Why(string from, params string[] reasons) =>
        from != null && cfg.SaveFollows ? reasons.Append($"Ta partie {from} te suit").ToArray() : reasons;

    CancellationTokenSource guestInstall; // installation en cours, annulee si on ferme Scarlett

    async void OpenSelfUpdating(SelfUpdatingEngine engine, bool remember, bool byUser = true)
    {
        if (!ReadyToOpen(engine, remember, byUser)) return;
        if (!engine.Installed)
        {
            using var stop = guestInstall = new CancellationTokenSource();
            var failure = await InstallGuest(prog => engine.Install(prog, stop.Token));
            guestInstall = null;
            if (failure != null)
            {
                MenuSay($"{engine.Name} n'a pas pu s'installer : {failure.Message}\nRéessaie, ou télécharge-le sur sa page et mets ses fichiers ici : {engine.Folder}", BadBrush);
                OfferManual($"Ouvrir la page de {engine.Name}", engine.PageUrl);
                return;
            }
        }
        var game = Ops.CheckGame(cfg.GameExe) == null ? Path.GetDirectoryName(cfg.GameExe) : null;
        await OpenGuest(engine, () => engine.WriteFirstConfig(game, cfg.DiscordStatus), engine.Start);
    }
}

// Moteur qui a son propre launcher : Scarlett l'installe, ouvre sa fenetre et lui fait suivre la sauvegarde.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ScarlettLauncher;

public abstract class GuestEngine
{
    public abstract string Id { get; }          // valeur gardee dans launcher.json (Engine, LastEngine)
    public abstract string Name { get; }        // nom affiche
    public abstract string LauncherExe { get; }
    public abstract string WindowClass { get; } // classe Win32 de la fenetre de son launcher
    public abstract string TitleData { get; }   // dossier qui contient « saves »
    public abstract bool Installed { get; }
    public abstract bool GameOpen { get; }      // le jeu tourne avec ce moteur
    public abstract bool LauncherOpen { get; }
    public abstract bool LauncherVisible { get; }
    public virtual System.Windows.Size MinSize => new(820, 600); // de la fenetre de Scarlett quand il est dedans
    // Ou deposer la sauvegarde qui arrive d'un autre moteur.
    public virtual SaveSide[] SaveTargets => new[] { new SaveSide(Name, TitleData) };

    // Un des programmes de ce nom passe-t-il ce test ? (Faux si Windows ne laisse pas le lire, ou s'il vient de se fermer.)
    protected static bool AnyOpen(string program, Func<Process, bool> test)
    {
        bool found = false;
        foreach (var p in Ops.Named(program))
            using (p)
                try { found |= test(p); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
        return found;
    }
}

// Moteur que Scarlett installe une fois (version verifiee), et qui cherche ensuite ses mises a jour lui-meme : WingVIn, Suspect.
public abstract class SelfUpdatingEngine : GuestEngine
{
    public abstract string Folder { get; }   // ou Scarlett l'installe
    public abstract string PageUrl { get; }  // page de son auteur, pour une installation a la main
    public abstract string VersionText();
    public abstract Task Install(IProgress<(int pct, string msg)> prog, CancellationToken cancel);
    // Premiere ouverture : ce que Scarlett sait deja (le jeu, le statut Discord). Un reglage existant n'est jamais touche.
    public abstract void WriteFirstConfig(string gameDir, bool discordStatus);
    public abstract Process Start();
}

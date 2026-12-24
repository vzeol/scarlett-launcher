// Regles de l'interface, sans fenetre ni fichier : pages, chemin de retour, etat de chaque moteur.
// L'affichage est dans Menu.cs (accueil) et MainWindow.cs (autres pages).
using System.Collections.Generic;
using System.Linq;

namespace ScarlettLauncher;

// Chaque page porte le nom de son element XAML.
public enum Page { Home, Larp, VodkaPage, Upd, Set, Journal, Setup }

// Onglets des reglages.
public enum Tab { Game, Keys, Launcher, Hardware, Scarlett }

// Trois pages principales : l'accueil commun, larp et VODKA. Les autres s'ouvrent par-dessus, et « Retour » ramene
// a la page d'ou elles ont ete ouvertes.
public sealed class Navigation
{
    readonly Stack<Page> trail = new();
    public Page Current { get; private set; } = Page.Home;

    // Page des versions ouverte depuis l'assistant : on y revient apres l'installation.
    public bool FromSetup => Current == Page.Upd && trail.Count > 0 && trail.Peek() == Page.Setup;

    public static bool IsMain(Page p) => p is Page.Home or Page.Larp or Page.VodkaPage;

    // Page principale : le chemin repart de zero.
    public void Go(Page p)
    {
        if (IsMain(p)) trail.Clear();
        Current = p;
    }

    // Par-dessus la page actuelle. Si elle est deja dans le chemin, on y revient : jamais de boucle.
    public void Open(Page p)
    {
        if (IsMain(p)) { Go(p); return; }
        if (trail.Contains(p)) while (trail.Pop() != p) { }
        else if (p != Current) trail.Push(Current);
        Current = p;
    }

    // La fenetre VODKA a pu se fermer entre-temps : dans ce cas, retour a l'accueil commun.
    public void Back(bool vodkaAttached)
    {
        var p = trail.Count > 0 ? trail.Pop() : Page.Home;
        Go(p == Page.VodkaPage && !vodkaAttached ? Page.Home : p);
    }
}

public enum EngineStatus { NotInstalled, GameMissing, Playing, SessionOpen, OwnWindow, Checking, CheckFailed, UpdateAvailable, ReplaceAvailable, UpToDate, Final, UnknownVersion }

public static class EngineStatuses
{
    public static EngineStatus Larp(bool running, bool installed, bool gameFound, bool checkFailed, bool checkDone, bool upToDate) =>
        running ? EngineStatus.Playing
        : !installed ? EngineStatus.NotInstalled
        : !gameFound ? EngineStatus.GameMissing
        : checkFailed ? EngineStatus.CheckFailed
        : !checkDone ? EngineStatus.Checking
        : upToDate ? EngineStatus.UpToDate
        : EngineStatus.UpdateAvailable;

    public static EngineStatus Vodka(bool running, bool embedded, bool launcherOpen, bool installed, VodkaOffer offer, bool scarlettCopy) =>
        running ? EngineStatus.Playing
        : embedded ? EngineStatus.SessionOpen
        : launcherOpen ? EngineStatus.OwnWindow
        : !installed ? EngineStatus.NotInstalled
        : offer == VodkaOffer.Older ? EngineStatus.UpdateAvailable
        : offer == VodkaOffer.SelfUpdating ? EngineStatus.ReplaceAvailable
        : scarlettCopy ? EngineStatus.Final // VODKA n'est plus developpe : il n'y aura pas de version suivante
        : EngineStatus.UnknownVersion;
}

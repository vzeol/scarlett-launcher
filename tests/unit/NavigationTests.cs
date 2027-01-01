// Regles de navigation et etat des moteurs (Navigation.cs), sans fenetre.
namespace ScarlettLauncher;

static class NavigationTests
{
    static void Is(string what, object got, object want) => VodkaTests.Check(what, Equals(got, want), $"{got} au lieu de {want}");

    public static void Run()
    {
        var n = new Navigation();
        Is("depart sur l'accueil", n.Current, Page.Home);
        n.Open(Page.Set); n.Back(false);
        Is("reglages ouverts depuis l'accueil : retour a l'accueil", n.Current, Page.Home);
        n.Go(Page.Larp); n.Open(Page.Set); n.Open(Page.Journal); n.Back(false);
        Is("journal ouvert depuis les reglages : retour aux reglages", n.Current, Page.Set);
        n.Back(false);
        Is("puis retour a larp", n.Current, Page.Larp);
        n.Open(Page.Journal);
        for (int i = 0; i < 5; i++) { n.Open(Page.Set); n.Open(Page.Journal); }
        n.Back(false);
        Is("aller-retour journal et reglages : jamais de boucle", n.Current, Page.Larp);

        n.Go(Page.Home); n.Open(Page.Setup); n.Open(Page.Upd);
        Is("versions ouvertes depuis l'assistant", n.FromSetup, true);
        n.Back(false); Is("retour a l'assistant", n.Current, Page.Setup);
        n.Back(false); Is("puis a l'accueil", n.Current, Page.Home);

        n.Go(Page.EnginePage); n.Open(Page.Set); n.Back(true);
        Is("VODKA toujours ouvert : retour a sa page", n.Current, Page.EnginePage);
        n.Open(Page.Set); n.Back(false);
        Is("VODKA ferme entre-temps : retour a l'accueil", n.Current, Page.Home);
        n.Back(false); Is("retour sans chemin : accueil", n.Current, Page.Home);
        n.Open(Page.Setup); n.Go(Page.Home); n.Open(Page.Upd);
        Is("une page principale oublie l'ancien chemin", n.FromSetup, false);

        Is("larp absent", EngineStatuses.Larp(running: false, installed: false, gameFound: true, checkFailed: false, checkDone: true, upToDate: false), EngineStatus.NotInstalled);
        Is("jeu a choisir", EngineStatuses.Larp(false, true, false, false, true, true), EngineStatus.GameMissing);
        Is("larp en jeu", EngineStatuses.Larp(true, true, true, false, true, false), EngineStatus.Playing);
        Is("mises a jour injoignables", EngineStatuses.Larp(false, true, true, true, false, false), EngineStatus.CheckFailed);
        Is("recherche en cours", EngineStatuses.Larp(false, true, true, false, false, false), EngineStatus.Checking);
        Is("larp a mettre a jour", EngineStatuses.Larp(false, true, true, false, true, false), EngineStatus.UpdateAvailable);
        Is("larp a jour", EngineStatuses.Larp(false, true, true, false, true, true), EngineStatus.UpToDate);

        const VodkaOffer none = VodkaOffer.None;
        Is("VODKA absent", EngineStatuses.Vodka(running: false, embedded: false, launcherOpen: false, installed: false, offer: none, scarlettCopy: false), EngineStatus.NotInstalled);
        Is("VODKA en jeu", EngineStatuses.Vodka(true, true, true, true, none, true), EngineStatus.Playing);
        Is("VODKA integre", EngineStatuses.Vodka(false, true, true, true, none, true), EngineStatus.SessionOpen);
        Is("VODKA dans sa fenetre", EngineStatuses.Vodka(false, false, true, true, VodkaOffer.SelfUpdating, false), EngineStatus.OwnWindow);
        Is("version de VODKA illisible ou plus recente", EngineStatuses.Vodka(false, false, false, true, none, false), EngineStatus.UnknownVersion);
        Is("VODKA plus ancien", EngineStatuses.Vodka(false, false, false, true, VodkaOffer.Older, false), EngineStatus.UpdateAvailable);
        Is("VODKA officiel", EngineStatuses.Vodka(false, false, false, true, VodkaOffer.SelfUpdating, false), EngineStatus.ReplaceAvailable);
        Is("VODKA de Scarlett", EngineStatuses.Vodka(false, false, false, true, none, true), EngineStatus.Final);

        Is("WingVIn absent", EngineStatuses.SelfUpdating(running: false, embedded: false, launcherOpen: false, installed: false), EngineStatus.NotInstalled);
        Is("WingVIn en jeu", EngineStatuses.SelfUpdating(true, true, true, true), EngineStatus.Playing);
        Is("WingVIn integre", EngineStatuses.SelfUpdating(false, true, true, true), EngineStatus.SessionOpen);
        Is("WingVIn dans sa fenetre", EngineStatuses.SelfUpdating(false, false, true, true), EngineStatus.OwnWindow);
        Is("WingVIn installe", EngineStatuses.SelfUpdating(false, false, false, true), EngineStatus.SelfUpdated);

        Is("0.9.1 : a mettre a jour", Vodka.OfferFor("v0.9.1", false), VodkaOffer.Older);
        Is("0.9.2-rc.1 : a mettre a jour", Vodka.OfferFor("v0.9.2-rc.1", false), VodkaOffer.Older);
        Is("remplacement coupe avant la fin : repropose", Vodka.OfferFor("v0.9.1", true), VodkaOffer.Older);
        Is("0.9.2 officielle : a remplacer", Vodka.OfferFor("v0.9.2", false), VodkaOffer.SelfUpdating);
        Is("0.9.2 de Scarlett : rien a proposer", Vodka.OfferFor("v0.9.2", true), none);
        Is("version plus recente : on n'y touche pas", Vodka.OfferFor("v0.9.3", false), none);
        Is("version illisible : on n'y touche pas", Vodka.OfferFor("", false), none);
    }
}

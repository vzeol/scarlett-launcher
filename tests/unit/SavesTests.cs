// Copie des sauvegardes d'un moteur a l'autre (Saves.cs), avec de faux fichiers ranges comme les vrais.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace ScarlettLauncher;

static class SavesTests
{
    const string Game = @"saves\0009000000000001\00000000-0000-0000-0000-00007952987a";
    static void Check(string what, bool ok, string detail = "") => VodkaTests.Check("sauvegardes, " + what, ok, detail);

    // Une sauvegarde du jeu, a son compteur. Comme les moteurs, n'en garde qu'une version.
    static void Put(string titleData, string name, int counter, DateTime when, string content)
    {
        var dir = Path.Combine(titleData, Game, name);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var file = Path.Combine(dir, "v" + counter, "0"); Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, content); File.SetLastWriteTime(file, when);
    }
    static void Play(string titleData, int counter, DateTime when, string content)
    {
        Put(titleData, "Player~333dc56ddffd8ea0", counter, when, content + " profil"); Put(titleData, "SARC0015~f3ad35e1a05a7da0", counter, when, content);
    }
    static string Read(string dir) => !Directory.Exists(dir) ? "<aucun>" : string.Join("|", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        .Select(f => f.Substring(dir.Length + 1) + "=" + File.ReadAllText(f)).OrderBy(x => x, StringComparer.Ordinal));

    public static void Run(string root)
    {
        root = Path.Combine(root, "saves");
        int n = 0; string A = null, B = null, C = null, backups = null; int asked = 0;
        void New() { var d = Path.Combine(root, "" + n++); A = Path.Combine(d, "a"); B = Path.Combine(d, "b"); C = Path.Combine(d, "c"); backups = Path.Combine(d, "secours"); asked = 0; }
        // « oui » : prendre la plus recente, « non » : garder, « rien » : question fermee.
        string Carry(string from, string to, string answer = "pas de question prevue", Action during = null, bool onlyIfSure = false)
        {
            bool? Ask(SaveSide newer, SaveSide here) { asked++; during?.Invoke(); return answer == "oui" ? true : answer == "non" ? false : answer == "rien" ? null : throw new InvalidDataException(answer); }
            try { return Saves.Carry(new SaveSide("A", from), new SaveSide("B", to, onlyIfSure), backups, Ask) ? "copie" : "rien"; }
            catch (OperationCanceledException) { return "annule"; }
            catch (Exception ex) { return "erreur : " + ex.Message; }
        }
        string Saved(string titleData) => Read(Path.Combine(titleData, "saves"));
        bool Clean() => Directory.GetDirectories(Path.GetDirectoryName(A)).All(d => Directory.GetDirectories(d).All(x => !Path.GetFileName(x).Contains(".scarlett-")));
        bool Kept(string saved) => Directory.Exists(backups) && Directory.GetDirectories(backups).Any(d => Read(d) == saved);
        var now = DateTime.Now;

        New(); Check("rien nulle part", Carry(A, B) == "rien" && !Directory.Exists(B));
        Play(A, 5, now.AddHours(-3), "partie");
        Check("premiere copie", Carry(A, B) == "copie" && Saved(A) == Saved(B) && !Directory.Exists(backups) && Clean());
        Check("deuxieme fois : rien a faire", Carry(A, B) == "rien" && Carry(B, A) == "rien");

        // Aller-retour normal entre trois moteurs : jamais de question.
        Play(B, 9, now.AddHours(-2), "suite"); var first = Saved(A);
        Check("suite jouee ailleurs : revient sans question", Carry(B, A) == "copie" && Saved(A) == Saved(B) && Kept(first) && asked == 0);
        Play(A, 12, now.AddHours(-1.5), "encore");
        Check("vers un troisieme, puis retour au deuxieme", Carry(A, C) == "copie" && Carry(C, B) == "copie" && Saved(B) == Saved(A) && asked == 0);
        Play(C, 20, now.AddHours(-1), "troisieme");
        Check("un moteur laisse de cote plusieurs fois se rattrape", Carry(C, A) == "copie" && Carry(A, B) == "copie" && Saved(B) == Saved(C) && asked == 0);

        // Nouvelle partie commencee ailleurs, ou partie que Scarlett n'a jamais vue.
        void Fresh() { New(); Play(A, 2, now, "nouvelle partie"); Play(B, 2691, now.AddDays(-1), "soixante heures"); }
        Fresh(); var hours = Saved(B);
        Check("nouvelle partie contre une ancienne : question, et on garde", Carry(A, B, "non") == "rien" && asked == 1 && Saved(B) == hours);
        Check("question fermee : rien n'est copie, rien n'est lance", Carry(A, B, "rien") == "annule" && Saved(B) == hours && !Directory.Exists(backups));
        Check("question acceptee : remplacee, l'ancienne est dans le dossier de secours", Carry(A, B, "oui") == "copie" && Saved(B) == Saved(A) && Kept(hours) && Clean());
        New(); Play(A, 900, now, "vingt heures"); Play(B, 225, now.AddDays(-1), "partie faite avant Scarlett"); var mine = Saved(B);
        Check("partie jamais vue, meme plus courte : question", Carry(A, B, "non") == "rien" && asked == 1 && Saved(B) == mine);
        New(); Play(A, 2691, now.AddDays(-1), "soixante heures"); Play(B, 2, now, "nouvelle partie"); mine = Saved(B);
        Check("la plus ancienne ne remplace pas la plus recente", Carry(A, B) == "rien" && Saved(B) == mine && asked == 0);
        Play(A, 2700, now.AddMinutes(5), "suite des soixante heures");
        Check("partie gardee, puis retour vers l'autre : question", Carry(A, B, "non") == "rien" && asked == 1 && Saved(B) == mine);
        New(); Put(A, "SettingsProfileSettings~0b4e25fca06268d0", 1, now, "reglages"); Play(B, 2691, now.AddDays(-1), "soixante heures");
        Check("moteur ouvert sans y jouer (reglages seuls) : question", Carry(A, B, "non") == "rien" && asked == 1);

        // Joue des deux cotes a partir de la meme partie.
        New(); Play(A, 100, now.AddHours(-5), "commun"); Carry(A, B);
        Play(B, 104, now.AddHours(-2), "cote b"); Play(A, 130, now.AddHours(-1), "cote a"); mine = Saved(B);
        Check("les deux ont avance : question", Carry(A, B, "non") == "rien" && asked == 1 && Saved(B) == mine);
        Check("les deux ont avance, question acceptee", Carry(A, B, "oui") == "copie" && Kept(mine));
        Play(A, 131, now, "apres");
        Check("apres ce choix, plus de question", Carry(A, B) == "copie" && asked == 2);

        // A et B au pas ; C a sa propre partie, gardee, puis jouee : elle n'est la suite d'aucune des deux.
        New(); Play(A, 300, now.AddHours(-5), "a"); Carry(A, B); Play(C, 4000, now.AddHours(-4), "c");
        Check("partie d'un troisieme moteur : question dans tous les sens", Carry(A, C) == "rien" && Carry(C, A, "non") == "rien" && Carry(C, B, "non") == "rien" && asked == 2);

        // Nouvelle partie commencee dans un moteur que Scarlett a vu bien plus loin.
        New(); Play(A, 100, now.AddHours(-9), "a"); Carry(A, B); Play(B, 910, now.AddHours(-5), "b"); Carry(B, C); Play(B, 150, now, "nouvelle partie"); mine = Saved(A);
        Check("compteurs qui ont baisse : nouvelle partie, question", Carry(B, A, "non") == "rien" && asked == 1 && Saved(A) == mine);

        // Joue sans passer par Scarlett, ou retour a une ancienne version de larp : on retrouve la suite, ou qu'elle soit.
        SaveSide[] All() => new[] { new SaveSide("A", A), new SaveSide("B", B), new SaveSide("C", C) };
        string Sequel(string to) => Saves.LatestSequel(All(), new SaveSide("", to))?.Name;
        New(); Play(A, 100, now.AddHours(-9), "a"); Check("suite : aucune au depart", Sequel(A) == null && Sequel(B) == null); Carry(A, B); Carry(A, C);
        Check("suite : aucune quand tout est au pas", Sequel(A) == null && Sequel(B) == null);
        Play(B, 120, now.AddHours(-3), "b"); Play(C, 110, now.AddHours(-2), "c");
        Check("suite : la plus recente de celles qui sont sures", Sequel(A) == "C" && Sequel(B) == null && Sequel(C) == null);
        Play(C, 5, now, "nouvelle partie");
        Check("suite : jamais une nouvelle partie", Sequel(A) == "B");
        Saves.Forget(All().Select(x => x.TitleData));
        Check("partie choisie a la main : plus aucune suite sure", Sequel(A) == null && Carry(B, A, "non") == "rien" && asked == 1);

        // Copie de secours remise a la main : elle n'est pas remplacee de nouveau.
        New(); Play(A, 300, now.AddHours(-9), "a"); Carry(A, B); Play(B, 360, now.AddHours(-5), "b"); Carry(B, A); var old = Directory.GetDirectories(backups).Single();
        Check("historique des parties remplacees", File.ReadAllText(Path.Combine(backups, "historique.txt")).Contains("B a pris la partie de A. Son ancienne partie est dans « " + Path.GetFileName(old) + " »"), File.ReadAllText(Path.Combine(backups, "historique.txt")));
        Directory.Delete(Path.Combine(A, "saves"), true); Ops.CopyDir(old, Path.Combine(A, "saves")); mine = Saved(A);
        Check("ancienne partie remise a la main : elle reste", Sequel(A) == null && Carry(B, A, "non") == "rien" && asked == 1 && Saved(A) == mine);
        Play(A, 310, now, "suite de l'ancienne");
        Check("puis jouee : question, des deux cotes", Carry(A, B, "non") == "rien" && asked == 2 && Carry(B, A) == "rien");

        // Nouvelle partie, transmise a un deuxieme moteur puis jouee longtemps : elle n'a rien a voir avec celle d'avant.
        New(); Play(A, 100, now.AddHours(-9), "partie 1"); Carry(A, B); Play(B, 3, now.AddHours(-6), "partie 2"); Carry(B, C); Play(C, 130, now.AddHours(-1), "partie 2, trois heures"); mine = Saved(A);
        Check("nouvelle partie devenue longue : question", Sequel(A) == null && Carry(C, A, "non") == "rien" && asked == 1 && Saved(A) == mine);

        // La lignee suit le dossier, et vaut pour tous les Scarlett.
        New(); Play(A, 10, now.AddHours(-3), "a"); Carry(A, B); Directory.Move(B, C); Play(C, 20, now, "apres un deplacement");
        Check("dossier deplace : toujours la suite", Carry(C, A) == "copie" && asked == 0);
        File.WriteAllText(Path.Combine(A, "scarlett-lignee.txt"), "n'importe quoi"); Play(C, 30, now.AddMinutes(1), "x"); Play(A, 25, now.AddSeconds(30), "y");
        Check("lignee abimee : question, pas d'erreur", Carry(C, A, "non") == "rien" && asked == 1);

        // Moteur de Suspect qui ne sera pas lance : jamais de question pour lui.
        Fresh(); hours = Saved(B);
        Check("sans certitude et sans question : sa partie reste", Carry(A, B, onlyIfSure: true) == "rien" && asked == 0 && Saved(B) == hours);

        // Fichiers en lecture seule : ne bloquent rien.
        New(); Play(A, 10, now.AddHours(-3), "a"); Carry(A, B); Play(A, 11, now, "b");
        foreach (var d in new[] { A, B }) foreach (var f in Directory.GetFiles(Path.Combine(d, "saves"), "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.ReadOnly);
        Check("fichiers en lecture seule", Carry(A, B) == "copie" && Saved(A) == Saved(B) && Clean());
        foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); // pour pouvoir effacer le dossier de test

        // Horloge du PC qui recule : la lignee compte plus que l'heure.
        New(); Play(A, 100, now.AddHours(-1), "a"); Carry(A, B); Play(B, 130, now.AddHours(-3), "jouee avec une horloge en retard");
        Check("horloge en retard : la suite revient quand meme", Carry(B, A) == "copie" && Saved(A) == Saved(B) && asked == 0);

        // On a joue pendant que la question etait affichee.
        Fresh(); string played = null;
        var result = Carry(A, B, "oui", () => { Play(B, 2800, now.AddMinutes(1), "deux heures de plus"); played = Saved(B); });
        Check("partie jouee pendant la question : rien n'est remplace", result.StartsWith("erreur") && Saved(B) == played, result);

        // Nouvelle version de larp : sa copie garde la lignee.
        New(); Play(A, 50, now.AddHours(-3), "ancienne version"); Carry(A, B); Saves.Note(A); Ops.CopyDir(A, C);
        Play(B, 60, now.AddHours(-1), "suite");
        Check("nouvelle version de larp : pas de question", Carry(B, C) == "copie" && asked == 0 && Saved(C) == Saved(B));

        // Sauvegarde manuelle effacee dans le jeu : c'est toujours la suite.
        New(); Play(A, 10, now.AddHours(-2), "x"); Put(A, "SARC0001~f3a9b4e1a0576c97", 3, now.AddHours(-2), "manuelle"); Carry(A, B);
        Play(B, 11, now, "y"); Directory.Delete(Path.Combine(B, Game, "SARC0001~f3a9b4e1a0576c97"), true);
        Check("sauvegarde manuelle effacee : pas de question", Carry(B, A) == "copie" && asked == 0 && Saved(A) == Saved(B));

        // Ce qu'un moteur range a cote reste chez lui.
        New(); Play(B, 10, now.AddDays(-2), "wingvin"); Carry(B, A);
        var own = Path.Combine(B, Game + ".playthroughs", "Partie 2", "SARC0015~f3ad35e1a05a7da0", "v7", "0"); Directory.CreateDirectory(Path.GetDirectoryName(own)); File.WriteAllText(own, "autre partie");
        Play(A, 20, now, "larp");
        Check("parties separees de WingVIn gardees", Carry(A, B) == "copie" && File.ReadAllText(own) == "autre partie" && Saved(B).Contains("v20\\0=larp") && !Saved(B).Contains("=wingvin"), Saved(B));
        Play(B, 21, now.AddMinutes(1), "wingvin 2");
        Check("et elles ne partent pas vers larp", Carry(B, A) == "copie" && !Saved(A).Contains("playthroughs") && Saved(A).Contains("=wingvin 2"), Saved(A));
        New(); Directory.CreateDirectory(Path.Combine(A, "saves", "ailleurs")); File.WriteAllText(Path.Combine(A, "saves", "ailleurs", "x"), "x"); Play(B, 5, now.AddDays(-1), "b"); mine = Saved(B);
        Check("dossier inconnu, pas une sauvegarde du jeu : rien", Carry(A, B) == "rien" && Saved(B) == mine);

        // Cle USB : l'heure des fichiers copies est arrondie a deux secondes pres.
        New(); Play(A, 5, now.AddHours(-3), "partie"); Carry(A, B);
        foreach (var f in Directory.GetFiles(B, "*", SearchOption.AllDirectories)) File.SetLastWriteTime(f, File.GetLastWriteTime(f).AddSeconds(-1.9));
        Check("heure arrondie par le disque : pas de copie en boucle", Carry(A, B) == "rien");
        Play(A, 6, now, "suite");
        Check("heure arrondie par le disque : pas de question", Carry(A, B) == "copie" && asked == 0);

        // Erreurs : rien n'a bouge.
        foreach (var locked in new[] { "source", "destination" })
        {
            New(); Play(B, 10, now.AddDays(-1), "b"); Carry(B, A); Play(A, 20, now, "a"); string a = Saved(A), b = Saved(B);
            using (File.Open(Directory.GetFiles(locked == "source" ? A : B, "0", SearchOption.AllDirectories).Last(), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) result = Carry(A, B);
            Check(locked + " tenue par un jeu : erreur, rien n'a change", result.StartsWith("erreur") && Saved(A) == a && Saved(B) == b, result);
            Check(locked + " liberee : la copie repart", Carry(A, B) == "copie" && Saved(A) == Saved(B) && Kept(b) && Clean());
        }
        // Lecture permise mais renommage impossible : l'ancienne reste en place.
        New(); Play(B, 10, now.AddDays(-1), "b"); Carry(B, A); Play(A, 20, now, "a"); mine = Saved(B);
        using (File.Open(Directory.GetFiles(B, "0", SearchOption.AllDirectories).Last(), FileMode.Open, FileAccess.Read, FileShare.Read)) { result = Carry(A, B); Check("fichier ouvert par un moteur : erreur, l'ancienne reste", result.StartsWith("erreur") && Saved(B) == mine, result); }
        Check("puis la copie repart", Carry(A, B) == "copie" && Saved(A) == Saved(B));

        // Scarlett coupe entre les deux renommages.
        New(); Play(B, 10, now.AddDays(-1), "b"); mine = Saved(B); Directory.Move(Path.Combine(B, "saves"), Path.Combine(B, "saves.scarlett-ancienne"));
        Check("coupure : l'ancienne sauvegarde revient", Carry(A, B) == "rien" && Saved(B) == mine && Clean());
        New(); Play(B, 11, now, "neuve"); Play(A, 10, now.AddDays(-1), "ancienne"); Directory.Move(Path.Combine(A, "saves"), Path.Combine(B, "saves.scarlett-ancienne")); mine = Saved(B);
        Check("coupure apres la mise en place : l'ancienne va au dossier de secours", Carry(A, B) == "rien" && Saved(B) == mine && Directory.GetDirectories(backups).Length == 1 && Clean());

        Restore(Path.Combine(root, "restauration"), now);
    }

    // Remettre une sauvegarde gardee en ZIP dans larp.
    static void Restore(string root, DateTime now)
    {
        var larp = new Install { Dir = Path.Combine(root, "larp v1") };
        string Zip(string name, params (string path, string text)[] files)
        {
            var file = Path.Combine(root, name); using var z = ZipFile.Open(file, ZipArchiveMode.Create);
            foreach (var (path, text) in files) { using var w = new StreamWriter(z.CreateEntry(path).Open()); w.Write(text); }
            return file;
        }
        int swaps = 0;
        string Try(string zip, Action before = null) { try { Ops.RestoreSaves(larp, zip, () => { swaps++; before?.Invoke(); }); return null; } catch (IOException ex) { return ex.Message; } catch (InvalidDataException ex) { return ex.Message; } }
        Play(larp.DataDir, 7, now, "partie en place"); File.WriteAllText(larp.SettingsIni, "mes reglages"); var before = Read(larp.DataDir);
        File.WriteAllText(Path.Combine(root, "abime.zip"), "pas un zip");
        Check("restaurer un ZIP sans sauvegarde : refuse, rien n'a bouge", Try(Zip("autre.zip", ("photos/a.jpg", "x"), ("storage/b", "x")))?.Contains("ne contient pas") == true && Read(larp.DataDir) == before);
        Check("restaurer un ZIP abime : refuse, rien n'a bouge", Try(Path.Combine(root, "abime.zip")) != null && Read(larp.DataDir) == before);
        Check("restaurer un ZIP piege (chemin qui sort du dossier) : refuse", Try(Zip("piege.zip", ("saves/a", "x"), ("saves/../../../dehors", "x"))) != null && Read(larp.DataDir) == before && !File.Exists(Path.Combine(root, "dehors")));
        Check("refuse : la lignee n'est pas touchee", swaps == 0);
        // Un programme tient un fichier extrait : l'ancienne partie revient.
        FileStream held = null; var blocked = Try(Zip("tenu.zip", ("saves/a", "x")), () => held = File.Open(Path.Combine(larp.DataDir, @".scarlett-restauration\saves\a"), FileMode.Open, FileAccess.Read, FileShare.Read)); held.Dispose();
        Check("restauration bloquee : l'ancienne partie est remise en place", blocked != null && Read(Path.Combine(larp.DataDir, "saves")).Contains("=partie en place"), blocked);
        foreach (var d in Directory.GetDirectories(larp.Dir, "saves-mises-de-cote-*")) Directory.Delete(d, true);
        Check("restaurer : la sauvegarde choisie, l'autre de cote, les reglages gardes", Try(Zip("bon.zip", ("saves/0009/x/v1/0", "ancienne"), ("storage/cloudcache/c", "y"))) == null
            && Read(Path.Combine(larp.DataDir, "saves")) == @"0009\x\v1\0=ancienne" && File.ReadAllText(larp.SettingsIni) == "mes reglages" && File.Exists(Path.Combine(larp.DataDir, @"storage\cloudcache\c"))
            && Directory.GetDirectories(larp.Dir, "saves-mises-de-cote-*").Any(d => Read(d).Contains("=partie en place")), Read(larp.DataDir));
    }
}

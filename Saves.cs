// La sauvegarde suit le moteur : celle du dernier moteur utilise est copiee vers celui qu'on ouvre. Aucune partie n'est jamais effacee : celle
// qui est remplacee est d'abord copiee dans un dossier de secours. Et elle n'est remplacee sans question que si Scarlett sait que la nouvelle en
// est la suite ; au moindre doute, c'est la personne qui choisit.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ScarlettLauncher;

// Un moteur, et le dossier qui contient ses « saves ».
public sealed class SaveSide
{
    public readonly string Name, TitleData;
    public readonly bool OnlyIfSure; // ne jamais poser de question pour lui : sans certitude, sa partie reste
    public SaveSide(string name, string titleData, bool onlyIfSure = false) { Name = name; TitleData = titleData; OnlyIfSure = onlyIfSure; }
}

public static class Saves
{
    // Tous les moteurs rangent les sauvegardes du jeu dans « saves\<joueur>\<jeu>\<sauvegarde>\v<compteur> ». Ce qu'un moteur met a cote lui
    // appartient et ne voyage pas : WingVIn y garde ses parties separees et ses pages de sauvegardes.
    const string Game = "00000000-0000-0000-0000-00007952987a";

    // Dossiers des sauvegardes du jeu, relatifs a « saves ».
    static List<string> GameDirs(string titleData)
    {
        var saves = Path.Combine(titleData, "saves");
        return !Directory.Exists(saves) ? new() : Directory.GetDirectories(saves).Select(user => Path.Combine(Path.GetFileName(user), Game))
            .Where(rel => Directory.Exists(Path.Combine(saves, rel))).ToList();
    }

    // Derniere sauvegarde du jeu (heure universelle), ou MinValue s'il n'y en a pas.
    public static DateTime Newest(string titleData) =>
        GameDirs(titleData).SelectMany(rel => Directory.EnumerateFiles(Path.Combine(titleData, "saves", rel), "*", SearchOption.AllDirectories))
            .Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max();

    // Ou en est une partie : sa derniere ecriture, et les compteurs du profil et de la sauvegarde automatique, que tous les moteurs font monter
    // a chaque ecriture et qui suivent la partie quand on la copie. (Les sauvegardes manuelles ne disent rien : on peut en effacer.)
    struct State
    {
        public long Ticks;
        public int Player, Auto;
        public override string ToString() => $"{Ticks}:{Player}:{Auto}";
        public static State Parse(string text) { var p = text.Split(':'); return new() { Ticks = long.Parse(p[0]), Player = int.Parse(p[1]), Auto = int.Parse(p[2]) }; }
        // Certains disques (FAT, cle USB) arrondissent l'heure des fichiers a deux secondes.
        public bool Is(State other) => Player == other.Player && Auto == other.Auto && Math.Abs(Ticks - other.Ticks) <= 2 * TimeSpan.TicksPerSecond;
        public bool Follows(State older) => Player >= older.Player && Auto >= older.Auto;
    }

    static State Look(string titleData)
    {
        var state = new State { Ticks = Newest(titleData).Ticks };
        foreach (var save in GameDirs(titleData).SelectMany(rel => Directory.GetDirectories(Path.Combine(titleData, "saves", rel))))
        {
            int Counter(int best) => Directory.GetDirectories(save).Select(d => Regex.Match(Path.GetFileName(d), @"^v(\d{1,9})$")).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value)).Append(best).Max();
            switch (Path.GetFileName(save).Split('~')[0]) { case "Player": state.Player = Counter(state.Player); break; case "SARC0015": state.Auto = Counter(state.Auto); break; }
        }
        return state;
    }

    // ---- Lignee : les etats par lesquels une partie est passee, un par ligne, dans un fichier a cote de « saves ». Elle suit donc le dossier s'il
    // est deplace ou recopie (nouvelle version de larp), et vaut pour tous les Scarlett du PC.
    const int Remembered = 60;
    static string LineageFile(string titleData) => Path.Combine(titleData, "scarlett-lignee.txt");

    static List<State> Lineage(string titleData)
    {
        try { return File.ReadAllLines(LineageFile(titleData)).Select(State.Parse).ToList(); }
        // Absente ou illisible : partie inconnue, donc une question au besoin.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException or OverflowException) { return new(); }
    }

    static void Write(string titleData, IEnumerable<State> states)
    {
        try { File.WriteAllLines(LineageFile(titleData), states.Select(s => s.ToString())); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { try { File.Delete(LineageFile(titleData)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    // Les deux dossiers ont maintenant la meme partie, celle de « from ».
    static void Join(string from, string to, State now)
    {
        var states = Lineage(from);
        if (states.Count > 0 && !now.Follows(states.Last())) states.Clear(); // compteurs qui ont baisse : c'est une autre partie
        if (states.Count == 0 || !states.Last().Is(now)) states.Add(now);
        states = states.Skip(states.Count - Remembered).ToList();
        Write(from, states);
        Write(to, states);
    }

    // Avant de recopier un dossier entier : la copie connaitra sa lignee.
    public static void Note(string titleData)
    {
        if (Newest(titleData) != DateTime.MinValue) Join(titleData, titleData, Look(titleData));
    }

    // Partie choisie a la main (restauree, ou repartie de zero) : plus aucune autre n'en est la suite.
    public static void Forget(IEnumerable<string> titleDatas)
    {
        foreach (var dir in titleDatas) if (File.Exists(LineageFile(dir))) File.Delete(LineageFile(dir));
    }

    // « coming » (dans from) est-elle a coup sur la suite de « here » (dans to) ? Elle est passee par la, et ses compteurs n'ont jamais baisse
    // (sinon, c'est une nouvelle partie commencee au meme endroit). Et « here » n'est pas un etat depasse de son propre dossier : ce serait une
    // ancienne sauvegarde remise a la main, qu'il ne faut pas remplacer de nouveau.
    static bool Sequel(string from, State coming, string to, State here)
    {
        List<State> states = Lineage(from), own = Lineage(to);
        bool putBack = own.Count > 0 && !own.Last().Is(here) && own.Any(s => s.Is(here));
        return !putBack && states.Any(s => s.Is(here)) && coming.Follows(here) && coming.Follows(states.Last());
    }

    // Parmi ces dossiers, celui qui a la suite sure la plus avancee de la partie de « to » ; null s'il n'y en a pas. Sert quand on a joue sans passer
    // par Scarlett, ou quand on revient a une ancienne version de larp.
    public static SaveSide LatestSequel(IEnumerable<SaveSide> others, SaveSide to)
    {
        var here = Look(to.TitleData);
        if (here.Ticks == 0) return null;
        return others.Where(o => !string.Equals(o.TitleData, to.TitleData, StringComparison.OrdinalIgnoreCase)).Select(side => (side, state: Look(side.TitleData)))
            .Where(o => o.state.Ticks != 0 && !o.state.Is(here) && Sequel(o.side.TitleData, o.state, to.TitleData, here))
            .OrderByDescending(o => o.state.Ticks).Select(o => o.side).FirstOrDefault();
    }

    // takeNewer : pose la question quand on ne sait pas si la partie qui arrive est la suite de celle qui est la. Vrai : la prendre ; faux :
    // garder celle qui est la ; null : ne rien faire du tout (OperationCanceledException).
    // Renvoie vrai si une sauvegarde a ete copiee. En cas d'erreur, rien n'a change.
    public static bool Carry(SaveSide from, SaveSide to, string backupRoot, Func<SaveSide, SaveSide, bool?> takeNewer)
    {
        var dst = Path.Combine(to.TitleData, "saves");
        FinishInterrupted(to.TitleData, backupRoot);
        State coming = Look(from.TitleData), here = Look(to.TitleData);
        if (coming.Ticks == 0) return false;
        if (coming.Is(here))
        {
            // Deja la meme partie : les deux gardent la lignee la mieux connue.
            bool known = Lineage(from.TitleData).Count >= Lineage(to.TitleData).Count;
            Join(known ? from.TitleData : to.TitleData, known ? to.TitleData : from.TitleData, coming);
            return false;
        }
        bool next = here.Ticks == 0 || Sequel(from.TitleData, coming, to.TitleData, here);
        if (!next)
        {
            // Celle qui est la est deja plus loin, ou plus recente : elle reste.
            if (to.OnlyIfSure || coming.Ticks <= here.Ticks || Sequel(to.TitleData, here, from.TitleData, coming)) return false;
            if (takeNewer(from, to) is not bool take) throw new OperationCanceledException();
            if (!take) return false;
            // La question a pu rester ouverte pendant qu'on jouait.
            if (!Look(from.TitleData).Is(coming)) throw Changing(from);
            if (!Look(to.TitleData).Is(here)) throw Changing(to);
        }

        // Tout est prepare et relu a cote, puis mis en place d'un coup : jamais de dossier a moitie copie.
        string tmp = dst + Copying, kept = null;
        if (Directory.Exists(tmp)) Ops.DeleteDir(tmp); // le notre : reste d'une copie coupee
        if (Directory.Exists(dst))
        {
            Ops.CopyDir(dst, tmp);
            var backup = Path.Combine(backupRoot, $"saves-{to.Name}-{Stamp()}");
            for (int n = 2; Directory.Exists(backup); n++) backup = Path.Combine(backupRoot, $"saves-{to.Name}-{Stamp()}-{n}");
            Ops.CopyDir(dst, backup);
            if (!Same(dst, backup)) throw Changing(to);
            kept = Path.GetFileName(backup);
        }
        foreach (var rel in GameDirs(from.TitleData))
        {
            string source = Path.Combine(from.TitleData, "saves", rel), target = Path.Combine(tmp, rel);
            if (Directory.Exists(target)) Ops.DeleteDir(target);
            Ops.CopyDir(source, target);
            if (!Same(source, target)) throw Changing(from);
        }

        var old = dst + Replaced;
        bool hadDst = Directory.Exists(dst);
        if (hadDst) Directory.Move(dst, old);
        try { Directory.Move(tmp, dst); }
        catch { if (hadDst && !Directory.Exists(dst)) Directory.Move(old, dst); throw; }
        Ops.TryDeleteDir(old); // elle est dans le dossier de secours
        Join(from.TitleData, to.TitleData, coming);
        if (kept != null) Tell(backupRoot, $"{DateTime.Now:dd/MM/yyyy HH:mm}  {to.Name} a pris la partie de {from.Name}. Son ancienne partie est dans « {kept} ».");
        return true;
    }

    const string Copying = ".scarlett-copie", Replaced = ".scarlett-ancienne";
    static string Stamp() => DateTime.Now.ToString("yyyy-MM-dd_HH'h'mm'm'ss");
    static IOException Changing(SaveSide side) => new($"la partie {side.Name} change pendant la copie : ferme le jeu");

    // Pour retrouver une partie remplacee : un historique lisible, a cote des copies de secours.
    static void Tell(string backupRoot, string line)
    {
        try { File.AppendAllText(Path.Combine(backupRoot, "historique.txt"), line + "\r\n", new UTF8Encoding(true)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // la partie, elle, est bien en place
    }

    // Une copie precedente a ete coupee entre les deux renommages : d'abord remettre l'ancienne en place si la sauvegarde manque ; sinon la
    // ranger avec les copies de secours (jamais effacee sans copie).
    public static void FinishInterrupted(string titleData, string backupRoot)
    {
        var dst = Path.Combine(titleData, "saves");
        var old = dst + Replaced;
        if (!Directory.Exists(old)) return;
        if (!Directory.Exists(dst)) { Directory.Move(old, dst); return; }
        var kept = Path.Combine(backupRoot, "saves-interrompue-" + Stamp());
        Ops.CopyDir(old, kept);
        if (Same(old, kept)) Ops.DeleteDir(old);
    }

    // Memes fichiers, memes contenus. (Quelques Mo au plus.)
    static bool Same(string a, string b)
    {
        List<string> Files(string dir) => Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => f.Substring(dir.Length)).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var files = Files(a);
        return files.SequenceEqual(Files(b)) && files.All(f => File.ReadAllBytes(a + f).SequenceEqual(File.ReadAllBytes(b + f)));
    }
}

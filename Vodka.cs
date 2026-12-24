// Scarlett installe VODKA a part, ouvre son launcher et fait suivre la sauvegarde d'un moteur a l'autre.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScarlettLauncher;

// Ce que Scarlett propose pour le VODKA installe. Il n'est plus developpe : 0.9.2 est sa derniere version, et la copie
// de Scarlett est la meme, sans la recherche de mises a jour (l'adresse abandonnee pourrait etre reprise par n'importe qui).
public enum VodkaOffer { None, Older, SelfUpdating }

public static class Vodka
{
    public const string Version = "0.9.2";
    public const string ArchiveUrl = "https://dl.ashenone.fr/vodka/" + Version + "/vodka-win64-scarlett.zip";
    const string ArchiveSha256 = "953bc040120996a39b2fea36fc3757148dd1090a93be6f99549fcb90518a5ec4";
    const int ArchiveSize = 29136597;
    const string CopyMark = "MODIFICATIONS.md"; // present seulement dans la copie de Scarlett

#if TEST
    static string Local => Path.Combine(Ops.TestHome, "Local");
    static string Roaming => Path.Combine(Ops.TestHome, "Roaming");
#else
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
#endif
    public static string Dir => Path.Combine(Local, "VODKA");
    public static string Exe => Path.Combine(Dir, "vodka.exe");
    public static string LauncherExe => Path.Combine(Dir, "vodka-launcher.exe");
    public static bool Installed => File.Exists(Exe) && File.Exists(LauncherExe);
    // Le jeu tourne avec VODKA / la fenetre de son launcher est ouverte.
    public static bool GameOpen => IsOpen("vodka");
    public static bool LauncherOpen => IsOpen("vodka-launcher");
    public static bool LauncherVisible
    {
        get
        {
            bool seen = false;
            foreach (var p in Ops.Named("vodka-launcher"))
                using (p) try { seen |= p.MainWindowHandle != IntPtr.Zero; } catch { }
            return seen;
        }
    }
    static bool IsOpen(string name)
    {
        var ps = Ops.Named(name);
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }

    static string Home => Path.Combine(Roaming, "app.skuza.vodka");
    static string ConfigFile => Path.Combine(Home, "launcher-config.json");

    // Dossiers de donnees et de cache, ceux que le launcher de VODKA a choisis (sinon ses valeurs par defaut).
    public static (string data, string cache) Paths()
    {
        string data = Path.Combine(Home, "data"), cache = Path.Combine(Home, "cache");
        try
        {
            if (File.Exists(ConfigFile)
                && new JavaScriptSerializer().DeserializeObject(File.ReadAllText(ConfigFile)) is Dictionary<string, object> root
                && root.TryGetValue("paths", out var p) && p is Dictionary<string, object> paths)
            {
                if (paths.TryGetValue("dataDir", out var d) && d is string ds && ds != "") data = ds;
                if (paths.TryGetValue("cacheDir", out var c) && c is string cs && cs != "") cache = cs;
            }
        }
        catch { }
        return (data, cache);
    }

    public static string TitleData => Path.Combine(Paths().data, "7952987A");

    public static string VersionText() => VersionText(Dir);

    static string VersionText(string directory)
    {
        try
        {
            var log = Path.Combine(directory, "CHANGELOG.md");
            if (File.Exists(log))
                foreach (var l in File.ReadLines(log).Take(40))
                {
                    var m = Regex.Match(l, @"^##\s*\[?v?(\d+\.\d+(?:\.\d+)?(?:-[0-9a-z.]+)?)", RegexOptions.IgnoreCase); // ## v0.7.5, ## [0.8], ## v0.8.0-rc.1
                    if (m.Success) return "v" + m.Groups[1].Value;
                }
        }
        catch { }
        return "";
    }

    // La version de Scarlett, sans recherche de mises a jour.
    public static bool IsScarlettCopy => File.Exists(Path.Combine(Dir, CopyMark));

    public static VodkaOffer Offer() => Installed ? OfferFor(VersionText(), IsScarlettCopy) : VodkaOffer.None;

    // Version illisible ou plus recente : on n'y touche pas.
    public static VodkaOffer OfferFor(string installed, bool scarlettCopy)
    {
        var parts = installed.TrimStart('v').Split('-');
        if (!System.Version.TryParse(parts[0], out var current)) return VodkaOffer.None;
        var target = System.Version.Parse(Version);
        if (current < target || (current == target && parts.Length > 1)) return VodkaOffer.Older;
        return current == target && !scarlettCopy ? VodkaOffer.SelfUpdating : VodkaOffer.None;
    }

    // Trois cas seulement : premiere installation, VODKA a remplacer (voir VodkaOffer), dossier abime a reparer.
    // Le plan reunit ce que les tests remplacent ; Scarlett n'utilise que ses valeurs par defaut.
    internal sealed class InstallPlan
    {
#if TEST
        // Jamais le vrai serveur : « adresse|empreinte|taille » d'un ZIP local, ou une adresse qui ne repond pas.
        static readonly string[] zip = (Environment.GetEnvironmentVariable("SCARLETT_TEST_ZIP") ?? "http://127.0.0.1:9/|" + ArchiveSha256 + "|" + ArchiveSize).Split('|');
        public string Url = zip[0], Sha256 = zip[1];
        public int Size = int.Parse(zip[2]);
#else
        public string Url = ArchiveUrl, Sha256 = ArchiveSha256;
        public int Size = ArchiveSize;
#endif
        public TimeSpan Wait = TimeSpan.FromSeconds(30); // sans rien recevoir du serveur
        public Func<bool> InUse = () => GameOpen || LauncherOpen;
        public Action<string, string, string> Replace = File.Replace; // (nouveau, cible, ancien fichier garde)
    }

    // Annulable pendant le telechargement, jamais pendant le remplacement des fichiers.
    static readonly object gate = new();
    static CancellationTokenSource installing;
    static Task fileWork = Task.CompletedTask;
    static bool replacing;

    public static Task Install(IProgress<(int pct, string msg)> prog, string previousVersion) =>
        InstallTo(Dir, prog, previousVersion, new InstallPlan());

    // Avant de fermer Scarlett. Faux = les fichiers de VODKA sont en cours de remplacement, il faut attendre la fin.
    public static bool TryStopInstall()
    {
        Task work;
        lock (gate)
        {
            if (replacing) return false;
            installing?.Cancel();
            work = fileWork;
        }
        // Laisse le temps d'effacer le dossier temporaire. S'il en reste un, la prochaine installation le retire.
        try { work.Wait(3000); } catch (AggregateException) { } // l'erreur est aussi recue par Install
        return true;
    }

    internal static async Task InstallTo(string destination, IProgress<(int pct, string msg)> prog, string previousVersion, InstallPlan plan)
    {
        using var stop = new CancellationTokenSource();
        lock (gate) installing = stop;
        try
        {
            prog.Report((0, $"Téléchargement de VODKA v{Version}…"));
            using var http = Release.Http();
            using var response = await Connect(http, plan, stop.Token);
            if (!response.IsSuccessStatusCode) throw new IOException($"Le serveur de VODKA n’a pas donné le fichier (erreur {(int)response.StatusCode}). Réessaie plus tard.");
            using var stream = await response.Content.ReadAsStreamAsync();
            using var zip = await Download(stream, prog, plan, stop.Token);

            prog.Report((82, "Vérification du fichier…"));
            var work = Task.Run(() => InstallFiles(zip, destination, prog, previousVersion, plan, stop.Token));
            lock (gate) fileWork = work;
            await work;
            prog.Report((100, "VODKA est installé"));
        }
        finally { lock (gate) installing = null; }
    }

    static Exception NoAnswer() => new TimeoutException("Le serveur de VODKA ne répond plus. Vérifie ta connexion, puis réessaie.");

    static async Task<System.Net.Http.HttpResponseMessage> Connect(System.Net.Http.HttpClient http, InstallPlan plan, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(plan.Wait);
        try { return await http.GetAsync(plan.Url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, limit.Token); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw NoAnswer(); }
        catch (System.Net.Http.HttpRequestException ex) { throw new IOException("Impossible de joindre le serveur de VODKA. Vérifie ta connexion, puis réessaie.", ex); }
    }

    // La taille est connue et limitee ; l'empreinte est verifiee avant toute extraction.
    static async Task<MemoryStream> Download(Stream stream, IProgress<(int pct, string msg)> prog, InstallPlan plan, CancellationToken cancel)
    {
        var zip = new MemoryStream(plan.Size);
        var buffer = new byte[65536];
        int read, last = -1;
        while ((read = await Read(stream, buffer, plan.Wait, cancel)) > 0)
        {
            if (zip.Length + read > plan.Size) throw new InvalidDataException("Le fichier VODKA est trop volumineux.");
            zip.Write(buffer, 0, read);
            int pct = (int)(zip.Length * 80 / plan.Size);
            if (pct != last)
            {
                last = pct;
                prog.Report((pct, $"Téléchargement de VODKA v{Version}… {zip.Length / 1048576} / {plan.Size / 1048576} Mo"));
            }
        }
        if (zip.Length < plan.Size) throw new IOException("Le téléchargement de VODKA s’est arrêté avant la fin. Réessaie.");
        return zip;
    }

    // Le delai de HttpClient ne couvre pas la lecture du contenu : chaque lecture a le sien.
    static async Task<int> Read(Stream stream, byte[] buffer, TimeSpan wait, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var read = stream.ReadAsync(buffer, 0, buffer.Length);
        if (await Task.WhenAny(read, Task.Delay(wait, limit.Token)) == read)
        {
            limit.Cancel();
            return await read;
        }
        _ = read.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); // lecture abandonnee
        stream.Dispose();
        cancel.ThrowIfCancellationRequested();
        throw NoAnswer();
    }

    const string StageMark = ".installation-";

    internal static void InstallFiles(Stream zip, string destination, IProgress<(int pct, string msg)> prog, string previousVersion, InstallPlan plan, CancellationToken cancel)
    {
        zip.Position = 0;
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant() != plan.Sha256)
                throw new InvalidDataException("L’empreinte du ZIP de VODKA est incorrecte. Installation annulée.");
        cancel.ThrowIfCancellationRequested();

        // Extraction a cote du dossier final, sur le meme volume.
        foreach (var rest in Directory.GetDirectories(Path.GetDirectoryName(destination), Path.GetFileName(destination) + StageMark + "*")) DropFolder(rest);
        var stage = destination + StageMark + Path.GetRandomFileName();
        try
        {
            prog.Report((88, "Installation de VODKA…"));
            zip.Position = 0;
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, true))
                archive.ExtractToDirectory(stage);
            if (!File.Exists(Path.Combine(stage, "vodka.exe")) || !File.Exists(Path.Combine(stage, "vodka-launcher.exe")))
                throw new InvalidDataException("Le programme ou le lanceur de VODKA manque dans le ZIP.");
            if (VersionText(stage) != "v" + Version)
                throw new InvalidDataException("La version de VODKA dans le ZIP est incorrecte.");
            if (plan.InUse()) throw new IOException("Ferme VODKA et son lanceur avant de continuer.");

            lock (gate)
            {
                cancel.ThrowIfCancellationRequested();
                replacing = true;
            }
            try
            {
                if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
                {
                    prog.Report((94, previousVersion == null ? "Réparation de VODKA…" : "Mise à jour de VODKA…"));
                    ReplaceFiles(stage, destination, previousVersion, plan);
                }
                else
                {
                    if (Directory.Exists(destination)) Directory.Delete(destination);
                    Directory.Move(stage, destination);
                }
            }
            finally { lock (gate) replacing = false; }
        }
        finally { DropFolder(stage); }
    }

    // Dossier temporaire a nous : s'il est tenu par un antivirus, la prochaine installation le retirera.
    static void DropFolder(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static bool SameContent(string a, string b)
    {
        using var sha = SHA256.Create();
        using var x = File.OpenRead(a);
        using var y = File.OpenRead(b);
        return x.Length == y.Length && sha.ComputeHash(x).SequenceEqual(sha.ComputeHash(y));
    }

    // Seuls les fichiers du ZIP sont geres ici. Les DLL, mods et donnees ajoutes restent en place.
    // previousVersion = null : reparation d'un dossier abime.
    static void ReplaceFiles(string stage, string destination, string previousVersion, InstallPlan plan)
    {
        if (previousVersion != null && VersionText(destination) != previousVersion)
            throw new IOException("La version installée de VODKA a changé. Réessaie.");

        var backup = destination + ".sauvegarde-" + (previousVersion ?? "reparation") + "-" + Path.GetRandomFileName();
        var started = new Stack<(string name, bool existed)>();
        var files = Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories)
            .Select(path => path.Substring(stage.Length + 1))
            .OrderBy(name => name == CopyMark ? 2 : name == "CHANGELOG.md" ? 1 : 0).ToList(); // En dernier, ce qui dit que c'est fait : une copie coupee est reproposee.
        try
        {
            foreach (var name in files)
            {
                var source = Path.Combine(stage, name);
                var target = Path.Combine(destination, name);
                var old = Path.Combine(backup, name);
                bool existed = File.Exists(target);
                if (existed && SameContent(target, source)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(existed ? old : target));
                started.Push((name, existed)); // avant d'agir : un remplacement peut echouer a moitie
                if (existed) plan.Replace(source, target, old);
                else File.Move(source, target);
            }
        }
        catch (Exception ex)
        {
            var lost = PutBack(started, destination, backup);
            if (lost.Count > 0)
                throw new IOException($"{ex.Message}\nCes fichiers n’ont pas pu être remis en place : {string.Join(", ", lost)}.\nLes originaux sont gardés dans : {backup}", ex);
            if (Directory.Exists(backup) && !Directory.EnumerateFiles(backup, "*", SearchOption.AllDirectories).Any()) DropFolder(backup);
            throw new IOException(ex.Message + "\nTes anciens fichiers ont été remis en place.", ex);
        }
    }

    // Remet les anciens fichiers, un par un : un echec n'empeche pas de remettre les autres. Renvoie ceux qui manquent.
    static List<string> PutBack(Stack<(string name, bool existed)> started, string destination, string backup)
    {
        var lost = new List<string>();
        foreach (var (name, existed) in started)
        {
            var target = Path.Combine(destination, name);
            var old = Path.Combine(backup, name);
            try
            {
                if (File.Exists(old))
                {
                    if (File.Exists(target)) File.Replace(old, target, null);
                    else File.Move(old, target);
                }
                else if (!existed) File.Delete(target);
                else if (!File.Exists(target)) lost.Add(name);
            }
            catch (IOException) { lost.Add(name); }
            catch (UnauthorizedAccessException) { lost.Add(name); }
        }
        return lost;
    }

    // ---- La sauvegarde suit le moteur : on copie la plus recente vers l'autre, l'ancienne est mise de cote avant.
    static DateTime Newest(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTime).DefaultIfEmpty().Max() : DateTime.MinValue;

    // Renvoie un message pour l'utilisateur, ou null si rien n'a ete copie.
    public static string CarrySaves(string fromTitleData, string toTitleData, string backupRoot)
    {
        var src = Path.Combine(fromTitleData, "saves");
        var dst = Path.Combine(toTitleData, "saves");
        var tmp = dst + ".scarlett-copie";
        var old = dst + ".scarlett-ancienne";
        string Stamp() => DateTime.Now.ToString("yyyy-MM-dd_HH'h'mm'm'ss");
        // Une copie precedente a ete coupee entre les deux renommages : d'abord remettre l'ancienne en place si
        // la sauvegarde manque ; sinon la ranger avec les copies de secours (jamais effacee sans copie).
        if (Directory.Exists(old))
        {
            if (!Directory.Exists(dst)) Directory.Move(old, dst);
            else { Ops.CopyDir(old, Path.Combine(backupRoot, "saves-interrompue-" + Stamp())); Directory.Delete(old, true); }
        }
        if (!Directory.Exists(src) || Newest(src) <= Newest(dst)) return null;
        if (Directory.Exists(dst)) Ops.CopyDir(dst, Path.Combine(backupRoot, "saves-" + Stamp()));
        // Copie dans un dossier a cote puis echange par renommages : jamais de melange entre deux sauvegardes,
        // ni de dossier a moitie copie (le dossier .scarlett-copie est le notre, un reste de copie coupee).
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Ops.CopyDir(src, tmp);
        // Echange par renommages : l'ancienne n'est effacee qu'une fois la nouvelle en place, et revient si ca rate.
        bool hadDst = Directory.Exists(dst);
        if (hadDst) Directory.Move(dst, old);
        try { Directory.Move(tmp, dst); }
        catch { if (hadDst && !Directory.Exists(dst)) Directory.Move(old, dst); throw; }
        try { if (hadDst) Directory.Delete(old, true); } catch { }
        return "Sauvegarde copiée vers l'autre moteur";
    }
}

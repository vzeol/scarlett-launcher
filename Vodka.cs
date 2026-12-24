// Scarlett installe VODKA a part, ouvre son launcher et fait suivre la sauvegarde d'un moteur a l'autre.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScarlettLauncher;

public static class Vodka
{
    public const string Version = "0.9.2";
    public const string ArchiveUrl = "https://dl.ashenone.fr/vodka/" + Version + "/vodka-win64.zip";
    const string ArchiveSha256 = "8661734d7297ecf32f295c882f81f193d0ed5b208aa2a840608133d46a92fb3c";
    const int ArchiveSize = 28463785;

    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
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
            foreach (var p in Process.GetProcessesByName("vodka-launcher"))
                using (p) try { seen |= p.MainWindowHandle != IntPtr.Zero; } catch { }
            return seen;
        }
    }
    static bool IsOpen(string name)
    {
        var ps = Process.GetProcessesByName(name);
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

    public static bool NeedsUpdate(string installed)
    {
        var number = installed.TrimStart('v');
        var parts = number.Split('-');
        if (!System.Version.TryParse(parts[0], out var current)) return false;
        var target = System.Version.Parse(Version);
        return current < target || (current == target && parts.Length > 1);
    }

    public static Task Install(IProgress<(int pct, string msg)> prog, string previousVersion) =>
        InstallTo(Dir, prog, previousVersion);

    internal static async Task InstallTo(string destination, IProgress<(int pct, string msg)> prog, string previousVersion)
    {
        prog.Report((0, $"Téléchargement de VODKA v{Version}…"));
        using var http = Release.Http();
        using var response = await http.GetAsync(ArchiveUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync();
        await InstallArchive(stream, destination, prog, previousVersion);
    }

    internal static async Task InstallArchive(Stream stream, string destination, IProgress<(int pct, string msg)> prog, string previousVersion)
    {
        // La version est figee. On limite la taille et on verifie le ZIP avant toute extraction.
        using var zip = new MemoryStream(ArchiveSize);
        var buffer = new byte[65536];
        int read, last = -1;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            if (zip.Length + read > ArchiveSize) throw new InvalidDataException("Le fichier VODKA est trop volumineux.");
            zip.Write(buffer, 0, read);
            int pct = (int)(zip.Length * 80 / ArchiveSize);
            if (pct != last)
            {
                last = pct;
                prog.Report((pct, $"Téléchargement de VODKA v{Version}… {zip.Length / 1048576} / {ArchiveSize / 1048576} Mo"));
            }
        }

        prog.Report((82, "Vérification du fichier…"));
        await Task.Run(() =>
        {
            zip.Position = 0;
            using var sha = SHA256.Create();
            var hash = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
            if (hash != ArchiveSha256)
                throw new InvalidDataException("L’empreinte du ZIP de VODKA est incorrecte. Installation annulée.");

            // Extraction a cote du dossier final, puis renommage sur le meme volume.
            var stage = Path.Combine(Path.GetDirectoryName(destination), Path.GetRandomFileName());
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

                if (GameOpen || LauncherOpen)
                    throw new IOException("Ferme VODKA et son lanceur avant de continuer.");
                if (previousVersion != null)
                {
                    prog.Report((94, "Mise à jour de VODKA…"));
                    UpdateFiles(stage, destination, previousVersion);
                    return;
                }
                if (Directory.Exists(destination))
                {
                    if (Directory.EnumerateFileSystemEntries(destination).Any())
                        throw new IOException("Le dossier VODKA contient déjà des fichiers. Déplace-le avant de réessayer.");
                    Directory.Delete(destination);
                }
                Directory.Move(stage, destination);
            }
            finally
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            }
        });
        prog.Report((100, previousVersion == null ? "VODKA est installé" : "VODKA est à jour"));
    }

    // Seuls les fichiers du ZIP sont geres ici. Les DLL, mods et donnees ajoutes restent en place.
    static void UpdateFiles(string stage, string destination, string previousVersion)
    {
        if (!NeedsUpdate(previousVersion) || VersionText(destination) != previousVersion)
            throw new IOException("La version installée de VODKA a changé. Réessaie.");

        var backup = destination + ".sauvegarde-" + previousVersion + "-" + Path.GetRandomFileName();
        var changed = new Stack<string>();
        var files = Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories)
            .Select(path => path.Substring(stage.Length + 1))
            .OrderBy(name => name == "CHANGELOG.md"); // La version affichee change en dernier.
        try
        {
            using var sha = SHA256.Create();
            foreach (var name in files)
            {
                var source = Path.Combine(stage, name);
                var target = Path.Combine(destination, name);
                var old = Path.Combine(backup, name);
                if (File.Exists(target))
                {
                    using (var original = File.OpenRead(target))
                    using (var incoming = File.OpenRead(source))
                        if (sha.ComputeHash(original).SequenceEqual(sha.ComputeHash(incoming))) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(old));
                    File.Replace(source, target, old);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Move(source, target);
                }
                changed.Push(name);
            }
        }
        catch
        {
            // En cas d'echec, remettre les anciens fichiers dans l'ordre inverse.
            foreach (var name in changed)
            {
                var target = Path.Combine(destination, name);
                var old = Path.Combine(backup, name);
                if (File.Exists(old)) File.Replace(old, target, null);
                else File.Delete(target);
            }
            throw;
        }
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

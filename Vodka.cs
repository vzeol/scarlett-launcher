// Moteur VODKA (git.vodka.build/skuza/vodka), conseille pour les cartes NVIDIA : un autre programme base sur larp,
// installe a part par son propre installeur, avec son propre launcher. Scarlett ne l'embarque pas : il ouvre le
// launcher de VODKA et fait suivre la sauvegarde d'un moteur a l'autre.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScarlettLauncher;

public static class Vodka
{
    public const string Page = "https://git.vodka.build/skuza/vodka/releases/latest";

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

    public static string VersionText()
    {
        try
        {
            var log = Path.Combine(Dir, "CHANGELOG.md");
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

    // ---- Installation en un clic : la derniere version publiee de VODKA-Setup.exe, verifiee avec SHA256SUMS.txt,
    // puis lancee en mode silencieux (/S, installeur NSIS : il s'installe dans %LOCALAPPDATA%\VODKA, sans droits admin).
    const string Api = "https://git.vodka.build/api/v1/repos/skuza/vodka/releases/latest";

    public static async Task InstallLatest(IProgress<(int pct, string msg)> prog)
    {
        prog.Report((0, "Recherche de la dernière version de VODKA…"));
        string setupUrl = null, sumsUrl = null, tag = "";
        long size = 0;
        using (var http = Release.Http())
        {
            var json = await http.GetStringAsync(Api);
            if (new JavaScriptSerializer().DeserializeObject(json) is Dictionary<string, object> rel)
            {
                tag = rel.TryGetValue("tag_name", out var t) ? t as string ?? "" : "";
                if (rel.TryGetValue("assets", out var a) && a is object[] assets)
                    foreach (var o in assets.OfType<Dictionary<string, object>>())
                    {
                        var name = o["name"] as string;
                        var url = o["browser_download_url"] as string;
                        if (string.Equals(name, "VODKA-Setup.exe", StringComparison.OrdinalIgnoreCase)) { setupUrl = url; size = Convert.ToInt64(o["size"]); }
                        if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sumsUrl = url;
                    }
            }
            if (setupUrl == null) throw new Exception("le fichier d'installation de VODKA est introuvable sur sa page.");

            string expected = "";
            if (sumsUrl != null)
            {
                var sums = await http.GetStringAsync(sumsUrl);
                var m = Regex.Match(sums, @"(?im)^([0-9a-f]{64})\s+\*?VODKA-Setup\.exe\s*$");
                if (m.Success) expected = m.Groups[1].Value.ToLowerInvariant();
            }

            // Dossier temporaire unique a chaque installation (pas de fichier partage entre deux launchers).
            var dir = Path.Combine(Path.GetTempPath(), "scarlett-vodka-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var setup = Path.Combine(dir, "VODKA-Setup.exe");
            try
            {
            using (var resp = await http.GetAsync(setupUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? size;
                using var s = await resp.Content.ReadAsStreamAsync();
                using var f = File.Create(setup);
                var buf = new byte[1 << 16];
                long done = 0; int read, last = -1;
                while ((read = await s.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    await f.WriteAsync(buf, 0, read);
                    done += read;
                    int pct = total > 0 ? (int)(done * 80 / total) : 40;
                    if (pct != last) { last = pct; prog.Report((pct, $"Téléchargement de VODKA {tag}…  {done / 1048576} / {Math.Max(total, done) / 1048576} Mo")); }
                }
            }
            }
            catch { TryDeleteDir(dir); throw; } // telechargement coupe : pas de fichier a moitie telecharge qui traine

            prog.Report((82, "Vérification du fichier…"));
            // Pas d'empreinte publiee = on ne lance pas un programme qu'on ne peut pas verifier.
            if (expected == "") { TryDeleteDir(dir); throw new Exception("VODKA n'a pas publié l'empreinte de son installeur, impossible de vérifier le fichier."); }
            int exit;
            // Le fichier reste ouvert en lecture seule partagee de la verification jusqu'au lancement :
            // personne ne peut le remplacer entre les deux.
            using (var guard = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string got;
                using (var sha = SHA256.Create())
                    got = BitConverter.ToString(await Task.Run(() => sha.ComputeHash(guard))).Replace("-", "").ToLowerInvariant();
                if (got != expected) { guard.Dispose(); TryDeleteDir(dir); throw new Exception("le fichier téléchargé ne correspond pas à celui publié par VODKA : installation annulée."); }

                prog.Report((88, "Installation de VODKA…"));
                using var p = Process.Start(new ProcessStartInfo(setup, "/S") { UseShellExecute = true, WorkingDirectory = dir });
                guard.Dispose();
                if (!await Task.Run(() => p.WaitForExit(5 * 60 * 1000))) { TryDeleteDir(dir); throw new Exception("l'installation de VODKA ne se termine pas."); }
                exit = p.ExitCode;
            }
            // L'installeur NSIS peut rendre la main juste avant la fin de la copie : on attend que le launcher apparaisse.
            for (int i = 0; i < 60 && !Installed; i++) await Task.Delay(500);
            TryDeleteDir(dir);
            if (exit != 0) throw new Exception($"l'installeur de VODKA a signalé une erreur (code {exit}).");
            if (!Installed) throw new Exception("l'installation de VODKA n'a pas abouti.");
            prog.Report((100, "VODKA est installé"));
        }
    }

    static void TryDeleteDir(string d) { try { Directory.Delete(d, true); } catch { } }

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

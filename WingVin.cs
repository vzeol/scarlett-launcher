// WingVIn : moteur pour les Radeon recentes, avec son propre launcher. Scarlett telecharge la version verifiee ci-dessous
// sur la page de son auteur ; ensuite, WingVIn cherche et installe lui-meme ses mises a jour (signees).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScarlettLauncher;

public sealed class WingVin : SelfUpdatingEngine
{
    public const string Version = "0.1.22";
    const string HomePage = "https://radicle.network/nodes/oak.radicle.garden/rad:z3LpR11DDTA6XyYrPfBAXGt4DGCho";
    // Le paquet est publie en parties, decrites par une liste. L'empreinte de la liste est figee ici, et la liste donne celle
    // de chaque partie et de chaque fichier : peu importe alors quel serveur les donne.
    const string Package = "/raw/rad:zzbj1A2SA56Gua1K7xVoMCgMi53D/74b2b0fe4bf528bbd935539bf8c1cba942bad7ec/";
    const string ListSha256 = "ec94ccacf9e7377f14ca939ba1466a73d1e2bbc40463cb9221ad4403d3f5247b";
    const int ListSize = 126573;
    const int PieceSize = 4 << 20; // les serveurs refusent les gros fichiers : une partie plus grande est coupee en morceaux

    readonly string dir;
    // root : dossier des versions de larp. WingVIn garde tout dans son propre dossier, sauvegardes et reglages compris.
    public WingVin(string root) { dir = Path.Combine(root, "WingVIn"); }

    public override string Id => "wingvin";
    public override string Name => "WingVIn";
    public override string LauncherExe => Path.Combine(dir, "WingVIn.exe");
    public override string WindowClass => "Window Class";
    string InstalledList => Path.Combine(dir, "installed.txt"); // tenue a jour par WingVIn
    public override bool Installed => File.Exists(LauncherExe) && File.Exists(InstalledList);
    public override string Folder => dir;
    public override string PageUrl => HomePage;

    // Fait pour les Radeon RX 6000, 7000 et 9000 : sur une autre carte, il ne demarre pas ou n'a pas ete essaye.
    public static bool Supports(GpuInfo gpu) => gpu.Vendor == "amd" && Regex.IsMatch(gpu.Name, @"\bRX\s*[679]\d{3}", RegexOptions.IgnoreCase);

    public override string VersionText()
    {
        try { return "v" + File.ReadLines(InstalledList).Take(10).First(l => l.StartsWith("version ")).Substring(8).Trim(); }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
        catch (InvalidOperationException) { return ""; } // pas de ligne « version »
    }

    string ConfigFile => Path.Combine(dir, "config.toml");

    const string Title = "7952987A";
    public override string TitleData => Path.Combine(ReadSaves().current, Title);

    // Dossier de sauvegardes en service, et tous ceux que WingVIn peut utiliser : le sien, un autre choisi dans ses reglages
    // ([paths] saves), ou celui d'un profil ([profile.NOM.paths] saves ; le profil en service est dans gui.json).
    (string current, List<string> all) ReadSaves()
    {
        var normal = Path.Combine(dir, "saves");
        var found = new Dictionary<string, string> { [""] = normal }; // profil ("" = aucun) -> dossier
        string profile = null;
        try
        {
            var gui = Path.Combine(dir, "gui.json");
            if (File.Exists(gui) && new JavaScriptSerializer().DeserializeObject(ReadShared(gui)) is Dictionary<string, object> g && g.TryGetValue("profile", out var p)) profile = p as string;
            string section = null;
            foreach (var line in File.Exists(ConfigFile) ? ReadShared(ConfigFile).Split('\n') : new string[0])
            {
                if (line.TrimStart().StartsWith("["))
                {
                    var head = Regex.Match(line, @"^\s*\[(?:profile\.(?:""([^""]+)""|'([^']+)'|([\w-]+))\.)?paths\]");
                    section = head.Success ? head.Groups[1].Value + head.Groups[2].Value + head.Groups[3].Value : null;
                    continue;
                }
                var value = Regex.Match(line, @"^\s*saves\s*=\s*(?:'''(.+?)'''|'([^']+)'|""((?:[^""\\]|\\.)+)"")");
                if (section == null || !value.Success) continue;
                var path = value.Groups[3].Success ? Regex.Replace(value.Groups[3].Value, @"\\(.)", "$1") : value.Groups[1].Value + value.Groups[2].Value;
                if (path.IndexOfAny(Path.GetInvalidPathChars()) < 0) found[section] = Path.Combine(dir, path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { } // illisible : son dossier habituel
        return (profile != null && found.TryGetValue(profile, out var own) ? own : found[""], found.Values.Append(normal).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    // WingVIn peut etre en train d'ecrire ces fichiers.
    static string ReadShared(string file)
    {
        using var f = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return f.ReadToEnd();
    }

    // Premiere ouverture : le jeu deja choisi dans Scarlett, le meme upscaler que larp, et le statut Discord (WingVIn a le sien).
    // Un reglage deja fait dans WingVIn n'est jamais touche.
    public override void WriteFirstConfig(string gameDir, bool discordStatus)
    {
        if (File.Exists(ConfigFile)) return;
        var text = "# Écrit par Scarlett à la première ouverture. Tout se change ensuite dans WingVIn.\r\n"
            + (gameDir == null ? "" : "game = \"" + gameDir.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"\r\n")
            + "\r\n[display]\r\nupscaler = \"fsr4\"\r\n"
            + "\r\n[discord]\r\nstatus = " + (discordStatus ? "true" : "false") + "\r\n";
        File.WriteAllText(ConfigFile, text, new UTF8Encoding(false));
    }

    // ---- Etat. Le launcher et le jeu sont le meme programme : c'est le verrou pose sur les sauvegardes qui dit que le jeu tourne.
    // On lit sans poser de verrou, pour ne jamais empecher une partie de demarrer.
    public override bool GameOpen => Directory.Exists(dir) && ReadSaves().all.Any(saves => Held(Path.Combine(saves, Title, "instance.lock")));

    static bool Held(string file)
    {
        const int LockViolation = 33;
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            f.ReadByte();
            return false;
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) == LockViolation) { return OwnerAlive(file + ".owner"); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // Un jeu termine peut rester coince dans le pilote graphique et garder son verrou jusqu'au redemarrage du PC. WingVIn note a cote
    // le numero du processus qui l'a pose : s'il n'existe plus, la partie est finie.
    static bool OwnerAlive(string file)
    {
        try
        {
            if (!File.Exists(file) || !int.TryParse(ReadShared(file).Trim(), out int pid)) return true;
            using var owner = Process.GetProcessById(pid);
            return !owner.HasExited;
        }
        catch (ArgumentException) { return false; } // plus aucun processus de ce numero
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
    }

    public override bool LauncherOpen => Any(p => true);
    public override bool LauncherVisible => Any(p => EngineHost.FindWindow(p.Id, WindowClass) != IntPtr.Zero);

    // Parmi les programmes lances depuis ce dossier (une autre copie de WingVIn ne compte pas).
    bool Any(Func<Process, bool> test) => AnyOpen("WingVIn", p => string.Equals(p.MainModule.FileName, LauncherExe, StringComparison.OrdinalIgnoreCase) && test(p));

    // Ouvert comme WingVIn se rouvre lui-meme : sans console, et dans ce processus (sinon il en lance un autre et se ferme).
    public override Process Start()
    {
        var start = new ProcessStartInfo(LauncherExe, "gui") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir };
        start.EnvironmentVariables["PENGVIN_NO_CONSOLE"] = "1";
        return Process.Start(start);
    }

    // ---- Installation
    // Ce que les tests remplacent ; Scarlett n'utilise que les valeurs par defaut.
    internal sealed class InstallPlan
    {
#if TEST
        // Jamais le vrai serveur : « adresse|empreinte|taille » de la liste d'un paquet local, ou une adresse qui ne repond pas.
        static readonly string[] test = (Environment.GetEnvironmentVariable("SCARLETT_TEST_WINGVIN") ?? "http://127.0.0.1:9/|" + WingVin.ListSha256 + "|" + WingVin.ListSize).Split('|');
        public string[] Servers = { test[0] };
        public string ListSha256 = test[1];
        public int ListSize = int.Parse(test[2]);
#else
        public string[] Servers = new[] { "seed.radicle.garden", "oak.radicle.garden", "iris.radicle.network" }.Select(host => "https://" + host + Package).ToArray();
        public string ListSha256 = WingVin.ListSha256;
        public int ListSize = WingVin.ListSize;
#endif
        public TimeSpan Wait = TimeSpan.FromSeconds(30); // sans rien recevoir du serveur
        internal int Server; // le dernier qui a repondu : on ne redemande pas a chaque fichier a un serveur en panne
    }

    internal sealed class Part
    {
        public string Sha256;
        public int Size, Pieces = 1;
        public readonly List<(string sha256, long size, string path)> Files = new();
    }

    const string StageMark = ".installation-";

    public override Task Install(IProgress<(int pct, string msg)> prog, CancellationToken cancel) => Install(prog, new InstallPlan(), cancel);

    // Annulable jusqu'au dernier moment : tout est prepare dans un dossier a cote, puis mis en place d'un coup.
    internal async Task Install(IProgress<(int pct, string msg)> prog, InstallPlan plan, CancellationToken cancel)
    {
        prog.Report((0, $"Téléchargement de WingVIn v{Version}…"));
        Directory.CreateDirectory(Path.GetDirectoryName(dir));
        foreach (var rest in Directory.GetDirectories(Path.GetDirectoryName(dir), Path.GetFileName(dir) + StageMark + "*")) Ops.TryDeleteDir(rest);
        var stage = dir + StageMark + Path.GetRandomFileName();
        try
        {
            using var http = Release.Http();
            var download = new Download(http, Name, plan.Wait, cancel);
            var list = new MemoryStream();
            await Fetch(download, plan, "update.txt", plan.ListSize, list, _ => { });
            if (Download.Sha256(list) != plan.ListSha256) throw new InvalidDataException("La liste des fichiers de WingVIn est incorrecte. Installation annulée.");
            var text = Encoding.UTF8.GetString(list.ToArray());
            var parts = ReadList(text);

            long all = parts.Sum(p => (long)p.Size), done = 0;
            foreach (var part in parts)
            {
                var data = new MemoryStream(part.Size);
                for (int i = 0; i < part.Pieces; i++)
                {
                    int size = Math.Min(PieceSize, part.Size - i * PieceSize);
                    await Fetch(download, plan, part.Sha256 + (part.Pieces > 1 ? "." + i : ""), size, data,
                        got => prog.Report(((int)((done + got) * 94 / all), $"Téléchargement de WingVIn v{Version}… {(done + got) / 1048576} / {all / 1048576} Mo")));
                    done += size;
                }
                await Task.Run(() => Unpack(part, data, stage, cancel));
            }
            // Ce que WingVIn lit pour savoir quelle version il est : la liste, sans sa signature.
            File.WriteAllText(Path.Combine(stage, "installed.txt"), text.Substring(0, text.LastIndexOf("\nsig ", StringComparison.Ordinal) + 1), new UTF8Encoding(false));

            prog.Report((96, "Installation de WingVIn…"));
            cancel.ThrowIfCancellationRequested();
            if (LauncherOpen) throw new IOException("Ferme WingVIn avant de continuer.");
            await Task.Run(() => PutInPlace(stage));
            prog.Report((100, "WingVIn est installé"));
        }
        finally { Ops.TryDeleteDir(stage); }
    }

    // Un serveur absent, en panne ou qui repond autre chose : on demande au suivant, et on le garde pour la suite.
    static async Task Fetch(Download download, InstallPlan plan, string name, int size, MemoryStream to, Action<int> progress)
    {
        long start = to.Length;
        for (int left = plan.Servers.Length - 1; ; left--)
            try { await download.Append(plan.Servers[plan.Server] + name, to, size, progress); return; }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException && left > 0)
            {
                to.SetLength(start);
                plan.Server = (plan.Server + 1) % plan.Servers.Length;
            }
    }

    // « part <empreinte> <taille> », « pieces <nombre> » si elle est coupee, puis ses fichiers : « file <empreinte> <taille> <chemin> ».
    internal static List<Part> ReadList(string text)
    {
        var parts = new List<Part>();
        foreach (var line in text.Split('\n'))
        {
            var w = line.Split(new[] { ' ' }, 4);
            switch (w[0])
            {
                case "part": parts.Add(new Part { Sha256 = w[1], Size = int.Parse(w[2]) }); break;
                case "pieces": parts.Last().Pieces = int.Parse(w[1]); break;
                case "file":
                    if (!Inside(w[3])) throw new InvalidDataException("La liste des fichiers de WingVIn nomme un fichier hors de son dossier : " + w[3]);
                    parts.Last().Files.Add((w[1], long.Parse(w[2]), w[3].Replace('/', '\\')));
                    break;
            }
        }
        if (parts.Count == 0) throw new InvalidDataException("La liste des fichiers de WingVIn est vide.");
        return parts;
    }

    static bool Inside(string path) => path.Split('/').All(name => name.Trim(' ', '.') != "" && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

    static void Unpack(Part part, MemoryStream data, string stage, CancellationToken cancel)
    {
        if (data.Length != part.Size || Download.Sha256(data) != part.Sha256) throw new InvalidDataException("Une partie de WingVIn est arrivée abîmée. Réessaie.");
        data.Position = 0;
        using var files = new DeflateStream(data, CompressionMode.Decompress);
        var buffer = new byte[1 << 20];
        foreach (var (sha256, size, path) in part.Files)
        {
            cancel.ThrowIfCancellationRequested();
            var target = Path.Combine(stage, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using var sha = SHA256.Create();
            using (var to = File.Create(target))
                for (long left = size; left > 0;)
                {
                    int read = files.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (read == 0) throw new InvalidDataException("Une partie de WingVIn est incomplète. Réessaie.");
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    to.Write(buffer, 0, read);
                    left -= read;
                }
            sha.TransformFinalBlock(buffer, 0, 0);
            if (Download.Hex(sha.Hash) != sha256) throw new InvalidDataException("Un fichier de WingVIn est arrivé abîmé. Réessaie.");
        }
    }

    void PutInPlace(string stage)
    {
        if (!Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).Any())
        {
            if (Directory.Exists(dir)) Directory.Delete(dir);
            Download.WhenFree(() => Directory.Move(stage, dir));
            return;
        }
        // Dossier abime (programme efface par un antivirus...) : seuls les fichiers de WingVIn sont remis, jamais les
        // sauvegardes ni les reglages. La liste est retiree d'abord et remise en dernier : une reparation coupee recommence.
        Download.WhenFree(() => File.Delete(InstalledList));
        foreach (var source in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories).OrderBy(f => f == Path.Combine(stage, "installed.txt")).ToList())
        {
            var target = Path.Combine(dir, source.Substring(stage.Length + 1));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            Download.WhenFree(() => { if (File.Exists(target)) File.Replace(source, target, null); else File.Move(source, target); });
        }
    }
}

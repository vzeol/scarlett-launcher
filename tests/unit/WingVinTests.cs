// Installation et etat de WingVIn (WingVin.cs), avec un paquet factice servi en local. Aucun vrai WingVIn.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ScarlettLauncher;

static class WingVinTests
{
    sealed class Quiet : IProgress<(int, string)> { public void Report((int, string) v) { } }
    static void Check(string what, bool ok, string detail = "") => VodkaTests.Check("WingVIn, " + what, ok, detail);
    static byte[] T(string s) => Encoding.UTF8.GetBytes(s);

    static WingVin.InstallPlan Plan(WingVinPackage p, params string[] servers) =>
        new() { Servers = servers, ListSha256 = p.ListSha256, ListSize = p.List.Length, Wait = TimeSpan.FromSeconds(1) };

    static string Install(WingVin w, WingVin.InstallPlan plan, CancellationToken cancel = default)
    {
        var run = Task.Run(() => w.Install(new Quiet(), plan, cancel));
        if (Task.WhenAny(run, Task.Delay(20000)).Result != run) return "jamais fini";
        return run.IsCanceled ? "annule" : run.IsFaulted ? run.Exception.InnerException.Message : null;
    }

    // Fichiers du dossier, « chemin=contenu » (les gros : leur taille).
    static string Content(string dir) => !Directory.Exists(dir) ? "<aucun>" : string.Join("|", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        .Select(f => f.Substring(dir.Length + 1) + "=" + (new FileInfo(f).Length > 1000 ? new FileInfo(f).Length + "" : File.ReadAllText(f))).OrderBy(x => x, StringComparer.Ordinal));

    public static void Run(string root)
    {
        int n = 0;
        (WingVin w, string dir) New() { var r = Path.Combine(root, "wing" + n++); return (new WingVin(r), Path.Combine(r, "WingVIn")); }
        bool Clean(string dir) => Directory.GetDirectories(Path.GetDirectoryName(dir)).All(d => d == dir);

        var big = new byte[9 << 20]; new Random(1).NextBytes(big); // incompressible : trois morceaux
        var package = new WingVinPackage("0.1.22", new() { ["WingVIn.exe"] = big }, new() { ["README.txt"] = T("lisez"), ["deps/fsr4/a.dll"] = T("dll") });
        var server = package.Serve();
        string installed = "pengvin-update 1\nserial 1\nversion 0.1.22";
        string dead = "http://127.0.0.1:" + FreePort() + "/";

        var (w, dir) = New();
        Check("absent au depart", !w.Installed && !w.GameOpen && !w.LauncherOpen);
        var error = Install(w, Plan(package, server));
        Check("installation neuve, grosse partie en morceaux", error == null && w.Installed && File.ReadAllBytes(w.LauncherExe).SequenceEqual(big)
            && File.ReadAllText(Path.Combine(dir, @"deps\fsr4\a.dll")) == "dll" && Clean(dir), error);
        var list = File.ReadAllText(Path.Combine(dir, "installed.txt"));
        Check("liste installee : celle du paquet sans sa signature", list.StartsWith(installed) && !list.Contains("sig ") && list.EndsWith("\n") && w.VersionText() == "v0.1.22");

        (w, dir) = New();
        error = Install(w, Plan(package, dead, server));
        Check("premier serveur en panne : le suivant repond", error == null && w.Installed, error);

        // Un serveur qui accepte sans jamais repondre ne fait attendre qu'une fois.
        (w, dir) = New();
        var silent = new TcpListener(IPAddress.Loopback, 0); silent.Start();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        error = Install(w, Plan(package, "http://127.0.0.1:" + ((IPEndPoint)silent.LocalEndpoint).Port + "/", server));
        Check("premier serveur muet : une seule attente", error == null && w.Installed && clock.Elapsed.TotalSeconds < 4, error + " " + clock.Elapsed.TotalSeconds);
        silent.Stop();

        (w, dir) = New();
        error = Install(w, Plan(package, dead));
        Check("aucun serveur : message clair, rien d'installe", error?.IndexOf("le serveur de WingVIn", StringComparison.OrdinalIgnoreCase) >= 0 && !Directory.Exists(dir) && Clean(dir), error);

        var bad = Plan(package, server); bad.ListSha256 = new string('0', 64);
        error = Install(w, bad);
        Check("liste modifiee : refusee", error?.Contains("liste") == true && !Directory.Exists(dir) && Clean(dir), error);

        var altered = new WingVinPackage("0.1.22", new Dictionary<string, byte[]> { ["WingVIn.exe"] = T("programme") });
        var part = altered.Served.Keys.Single(k => k != "update.txt"); altered.Served[part] = altered.Served[part].Reverse().ToArray();
        error = Install(w, Plan(altered, altered.Serve()));
        Check("partie modifiee : refusee", error?.Contains("abîmée") == true && !Directory.Exists(dir) && Clean(dir), error);

        foreach (var path in new[] { "../dehors.exe", "a/../../dehors.exe", "C:/dehors.exe", "a\\..\\dehors.exe", "a//b" })
        {
            string refused = null;
            try { WingVin.ReadList($"part {new string('0', 64)} 1\nfile {new string('0', 64)} 1 {path}\n"); } catch (InvalidDataException ex) { refused = ex.Message; }
            Check("chemin refuse : " + path, refused != null);
        }

        // Programme efface par un antivirus : on remet les fichiers, sans toucher au reste.
        (w, dir) = New();
        Install(w, Plan(package, server));
        File.Delete(w.LauncherExe); File.WriteAllText(Path.Combine(dir, "README.txt"), "abime");
        Directory.CreateDirectory(Path.Combine(dir, "saves")); File.WriteAllText(Path.Combine(dir, @"saves\partie"), "ma partie"); File.WriteAllText(Path.Combine(dir, "config.toml"), "mes reglages");
        Check("programme manquant : a reinstaller", !w.Installed);
        error = Install(w, Plan(package, server));
        File.Delete(w.LauncherExe);
        using (File.Open(Path.Combine(dir, @"deps\fsr4\a.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            error = Install(w, Plan(package, server));
        Check("reparation coupee (fichier tenu) : toujours a reinstaller", error != null && !w.Installed, error);
        error = Install(w, Plan(package, server));
        Check("reparation : sauvegardes et reglages gardes", error == null && w.Installed && File.ReadAllText(Path.Combine(dir, "README.txt")) == "lisez"
            && File.ReadAllText(Path.Combine(dir, @"saves\partie")) == "ma partie" && File.ReadAllText(Path.Combine(dir, "config.toml")) == "mes reglages" && Clean(dir), error);

        (w, dir) = New();
        using (var stop = new CancellationTokenSource())
        {
            var mute = new TcpListener(IPAddress.Loopback, 0); mute.Start(); // accepte sans jamais repondre
            var plan = Plan(package, "http://127.0.0.1:" + ((IPEndPoint)mute.LocalEndpoint).Port + "/"); plan.Wait = TimeSpan.FromSeconds(15);
            stop.CancelAfter(500);
            error = Install(w, plan, stop.Token);
            Check("fermer Scarlett pendant le telechargement : tout s'arrete", error == "annule" && !Directory.Exists(dir) && Clean(dir), error);
            mute.Stop();
        }

        // ---- Reglages et sauvegardes
        (w, dir) = New(); Directory.CreateDirectory(dir);
        Check("sauvegardes dans son dossier", w.TitleData == Path.Combine(dir, @"saves\7952987A"));
        w.WriteFirstConfig(@"D:\Mes ""jeux""\é", true);
        var config = File.ReadAllText(Path.Combine(dir, "config.toml"));
        Check("premiere ouverture : jeu, upscaler et Discord", config.Contains("game = \"D:\\\\Mes \\\"jeux\\\"\\\\é\"\r\n") && config.Contains("upscaler = \"fsr4\"") && config.Contains("status = true"), config);
        w.WriteFirstConfig(@"E:\autre", false);
        Check("reglages existants : jamais touches", File.ReadAllText(Path.Combine(dir, "config.toml")) == config);
        foreach (var (line, want) in new[] { ("saves = 'D:\\parties'", @"D:\parties"), ("saves = \"D:\\\\parties\"", @"D:\parties"), ("  saves = 'ailleurs' # note", Path.Combine(dir, "ailleurs")),
            ("saves = '''D:\\Jeux d'action\\parties'''", @"D:\Jeux d'action\parties"), ("saves = ''", Path.Combine(dir, "saves")), ("saves = 'D:\\a|b'", Path.Combine(dir, "saves")) })
        {
            File.WriteAllText(Path.Combine(dir, "config.toml"), "saves = 'faux'\n[display]\nsaves = 'faux'\n[paths]\n" + line + "\n[title]\nsaves = 'faux'\n");
            Check("dossier de sauvegardes choisi : " + line, w.TitleData == Path.Combine(want, "7952987A"), w.TitleData);
        }
        // Profil avec ses propres sauvegardes : les siennes s'il est en service, mais une partie est vue dans tous les cas.
        File.WriteAllText(Path.Combine(dir, "config.toml"), "[profile.\"Mon profil\".paths]\nsaves = 'profils/mien'\n");
        Check("profil pas en service : sauvegardes habituelles", w.TitleData == Path.Combine(dir, @"saves\7952987A"), w.TitleData);
        File.WriteAllText(Path.Combine(dir, "gui.json"), "{\"theme\": \"original\", \"profile\": \"Mon profil\"}");
        Check("profil en service : ses sauvegardes", Path.GetFullPath(w.TitleData) == Path.Combine(dir, @"profils\mien\7952987A"), w.TitleData);
        var elsewhere = w.TitleData; Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(dir, "gui.json"), "{\"profile\": null}");
        using (var held = new FileStream(Path.Combine(elsewhere, "instance.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            held.Lock(0, long.MaxValue);
            Check("partie avec un autre profil : vue aussi", w.GameOpen);
        }
        File.WriteAllText(Path.Combine(dir, "gui.json"), "{ abime");
        Check("gui.json illisible : sauvegardes habituelles", w.TitleData == Path.Combine(dir, @"saves\7952987A"), w.TitleData);
        File.Delete(Path.Combine(dir, "config.toml")); File.Delete(Path.Combine(dir, "gui.json"));

        Directory.CreateDirectory(w.TitleData);
        var path2 = Path.Combine(w.TitleData, "instance.lock");
        using (var held = new FileStream(path2, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            Check("verrou libre : le jeu ne tourne pas", !w.GameOpen);
            held.Lock(0, long.MaxValue);
            Check("verrou tenu : le jeu tourne", w.GameOpen);
            File.WriteAllText(path2 + ".owner", System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
            Check("verrou tenu par un processus vivant : le jeu tourne", w.GameOpen);
            var gone = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false, CreateNoWindow = true }); gone.WaitForExit();
            File.WriteAllText(path2 + ".owner", gone.Id.ToString()); gone.Dispose();
            Check("verrou reste apres un plantage : le jeu ne tourne plus", !w.GameOpen);
            File.Delete(path2 + ".owner");
            held.Unlock(0, long.MaxValue);
            Check("verrou rendu : le jeu ne tourne plus", !w.GameOpen);
        }

        foreach (var (name, vendor, want) in new[] { ("AMD Radeon RX 7900 XTX", "amd", true), ("AMD Radeon RX 6600M", "amd", true), ("AMD Radeon(TM) RX 9070 XT", "amd", true),
            ("AMD Radeon RX 5700 XT", "amd", false), ("AMD Radeon RX 580", "amd", false), ("AMD Radeon RX 590 Series", "amd", false), ("NVIDIA GeForce RTX 4070", "nvidia", false), ("Intel(R) Arc(TM) B580", "intel", false) })
            Check("carte " + name + (want ? " : proposee" : " : pas proposee"), WingVin.Supports(new GpuInfo { Name = name, Vendor = vendor }) == want);
    }

    static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
}

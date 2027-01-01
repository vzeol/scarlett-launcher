// Installation et etat de Suspect (Suspect.cs), avec un faux programme servi en local. Aucun vrai Suspect.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ScarlettLauncher;

static class SuspectTests
{
    sealed class Quiet : IProgress<(int, string)> { public void Report((int, string) v) { } }
    static void Check(string what, bool ok, string detail = "") => VodkaTests.Check("Suspect, " + what, ok, detail);

    static string Install(Suspect s, Suspect.InstallPlan plan, CancellationToken cancel = default)
    {
        var run = Task.Run(() => s.Install(new Quiet(), plan, cancel));
        if (Task.WhenAny(run, Task.Delay(20000)).Result != run) return "jamais fini";
        return run.IsCanceled ? "annule" : run.IsFaulted ? run.Exception.InnerException.Message : null;
    }

    static void Save(string titleData, DateTime when)
    {
        var file = Path.Combine(titleData, "saves", "0009000000000001", "00000000-0000-0000-0000-00007952987a", "SARC0015~f3ad35e1a05a7da0", "v1", "0"); Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, "x"); File.SetLastWriteTime(file, when);
    }

    public static void Run(string root)
    {
        root = Path.Combine(root, "suspect");
        var program = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("programme ", 20000)));
        var server = new WingVinPackage("1"); server.Served["bon.exe"] = program; server.Served["modifie.exe"] = program.Reverse().ToArray(); server.Served["court.exe"] = program.Take(1000).ToArray();
        var address = server.Serve();
        Suspect.InstallPlan Plan(string file) => new() { Url = address + file, Sha256 = WingVinPackage.Hex(program), Size = program.Length, Wait = TimeSpan.FromSeconds(1) };

        var s = new Suspect(root, nvidia: true);
        Check("absent au depart", !s.Installed && !s.GameOpen && !s.LauncherOpen && s.VersionText() == "");
        foreach (var (file, word) in new[] { ("modifie.exe", "abîmé ou modifié"), ("court.exe", "avant la fin"), ("absent.exe", "404") })
        {
            var refused = Install(s, Plan(file));
            Check(file + " : refuse, rien d'installe", refused?.Contains(word) == true && !Directory.Exists(s.Folder), refused);
        }
        using (var stop = new CancellationTokenSource())
        {
            stop.Cancel();
            Check("annule : rien d'installe", Install(s, Plan("bon.exe"), stop.Token) == "annule" && !Directory.Exists(s.Folder));
        }
        Directory.CreateDirectory(s.Folder); File.WriteAllText(s.LauncherExe + ".installation", "reste d'une installation coupee");
        var error = Install(s, Plan("bon.exe"));
        Check("installation", error == null && s.Installed && File.ReadAllBytes(s.LauncherExe).SequenceEqual(program) && Directory.GetFiles(s.Folder).Length == 1, error);

        // ---- Dossier de donnees
        var previous = Environment.GetEnvironmentVariable("SCARLETT_TEST_HOME"); var asked = Environment.GetEnvironmentVariable("SUSPECT_HOME");
        Environment.SetEnvironmentVariable("SCARLETT_TEST_HOME", root); Environment.SetEnvironmentVariable("SUSPECT_HOME", null);
        try
        {
            string local = Path.Combine(root, "Local"), home = Path.Combine(local, "Suspect"), before = Path.Combine(local, "VIctorySuspect"), other = Path.Combine(root, "ailleurs");
            string Classic(string h) => Path.Combine(h, @"data\7952987A"); string Native(string h) => Path.Combine(h, @"native\home\data\7952987A");
            Check("rien nulle part : Classic sur NVIDIA", s.TitleData == Classic(home), s.TitleData);
            Check("rien nulle part : Native sur une autre carte", new Suspect(root, nvidia: false).TitleData == Native(home));
            Check("la sauvegarde va aux deux moteurs", s.SaveTargets.Select(t => t.Name + "=" + t.TitleData).SequenceEqual(new[] { "Suspect Classic=" + Classic(home), "Suspect Native=" + Native(home) }));
            Directory.CreateDirectory(before);
            Check("dossier d'avant la 3.0 : utilise tant que Suspect ne l'a pas renomme", s.TitleData == Classic(before), s.TitleData);

            s.WriteFirstConfig(null, true);
            Check("jeu pas encore choisi : rien d'ecrit", !Directory.Exists(Path.Combine(before, "launcher")));
            Directory.Delete(before); var config = Path.Combine(home, @"launcher\config.json");
            s.WriteFirstConfig(@"D:\Jeux d'été\<1>", true);
            var written = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(File.ReadAllText(config)) as Dictionary<string, object>;
            Check("premiere ouverture : le jeu, sans BOM", Equals(written["game_dir"], @"D:\Jeux d'été\<1>") && File.ReadAllBytes(config)[0] == '{');
            File.WriteAllText(config, "{\"engine\": \"native\", \"game_dir\": \"E:\\\\mien\"}"); var kept = File.ReadAllText(config);
            s.WriteFirstConfig(@"D:\autre", true);
            Check("reglages existants : jamais touches", File.ReadAllText(config) == kept);
            Check("moteur choisi dans Suspect : le sien", s.TitleData == Native(home), s.TitleData);

            string Asked() => s.SaveTargets.Single(t => !t.OnlyIfSure).Name;
            Check("question seulement pour le moteur choisi", Asked() == "Suspect Native");
            File.WriteAllText(config, "{}"); Check("rien de choisi, rien d'installe : Classic sur NVIDIA", Asked() == "Suspect Classic");
            var nativeExe = Path.Combine(home, @"native\suspect-native.exe"); Directory.CreateDirectory(Path.GetDirectoryName(nativeExe)); File.WriteAllText(nativeExe, "");
            Check("seul Native installe : lui", Asked() == "Suspect Native");
            var classicExe = Path.Combine(home, @"versions\v3.2.1\suspect-classic.exe"); Directory.CreateDirectory(Path.GetDirectoryName(classicExe)); File.WriteAllText(classicExe, "");
            Check("les deux installes, sans choix : Classic", Asked() == "Suspect Classic");
            Check("Classic installe, mais carte AMD : Native", new Suspect(root, nvidia: false).SaveTargets.Single(t => !t.OnlyIfSure).Name == "Suspect Native");
            File.Delete(nativeExe); Directory.Delete(Path.Combine(home, "versions"), true); File.WriteAllText(config, kept);

            var now = DateTime.Now;
            Save(Classic(home), now.AddHours(-1));
            Check("derniere partie jouee avec Classic", s.TitleData == Classic(home) && s.SaveTargets.Length == 2, s.TitleData);
            Save(Native(home), now.AddHours(-1));
            Check("a egalite : le moteur choisi", s.TitleData == Native(home), s.TitleData);
            Save(Classic(home), now);
            Check("la plus recente l'emporte", s.TitleData == Classic(home), s.TitleData);
            File.WriteAllText(config, "{ abime");
            Check("reglages illisibles : pas d'erreur", s.TitleData == Classic(home));

            File.WriteAllText(Path.Combine(home, "home.txt"), other + "\r\n");
            string gone = null; try { _ = s.TitleData; } catch (DirectoryNotFoundException ex) { gone = ex.Message; }
            Check("dossier choisi mais absent (disque debranche) : refuse, jamais un autre", gone?.Contains(other) == true, gone);
            Directory.CreateDirectory(other);
            Check("dossier choisi dans Suspect", s.TitleData == Classic(other), s.TitleData);
            Environment.SetEnvironmentVariable("SUSPECT_HOME", before);
            Check("variable SUSPECT_HOME : elle passe avant", s.TitleData == Classic(before), s.TitleData);
            Environment.SetEnvironmentVariable("SUSPECT_HOME", null); File.Delete(Path.Combine(home, "home.txt"));
            Directory.CreateDirectory(Path.Combine(before, "data"));
            Check("ancien dossier avec des donnees, nouveau pas encore pris en main : l'ancien", s.TitleData.StartsWith(before), s.TitleData);
            File.WriteAllText(Path.Combine(home, "launcher", "home.lock"), "");
            Check("nouveau dossier pris en main par Suspect : le nouveau", s.TitleData.StartsWith(home), s.TitleData);

            File.Delete(config); s.WriteFirstConfig(@"D:\Jeux", false);
            Check("statut Discord coupe dans Scarlett : coupe aussi dans Suspect", File.ReadAllText(config).Contains("\"native_discord\":false"));
        }
        finally { Environment.SetEnvironmentVariable("SCARLETT_TEST_HOME", previous); Environment.SetEnvironmentVariable("SUSPECT_HOME", asked); }

        const string game = @"C:\a\Suspect\native\native\suspect-native.exe", helper = @"C:\a\Suspect\native\suspect-native.exe";
        Check("le jeu de Native, lanceur ferme", Suspect.IsNativeGame(game, "") && Suspect.IsNativeGame(game.ToUpperInvariant(), @"C:\x\Suspect-Launcher.exe") && Suspect.IsNativeGame(game, game));
        Check("shaders prepares par l'assistant, meme avec le programme du jeu : pas une partie", !Suspect.IsNativeGame(helper, "") && !Suspect.IsNativeGame(game, helper));
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c pause") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true });
        Check("programme qui en a lance un autre", string.Equals(Ops.ParentProgram(child), me.MainModule.FileName, StringComparison.OrdinalIgnoreCase), Ops.ParentProgram(child));
        child.Kill();
    }
}

// Suspect : moteur pour les cartes NVIDIA, avec son propre launcher. Scarlett telecharge la version verifiee ci-dessous sur la page de
// son auteur ; ensuite, Suspect installe lui-meme ses moteurs et ses mises a jour (signees).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScarlettLauncher;

public sealed class Suspect : SelfUpdatingEngine
{
    public const string Version = "3.3.1";
    const string HomePage = "https://github.com/DKSus17/Suspect";
    const string LauncherUrl = HomePage + "/releases/download/v" + Version + "/Suspect-Launcher.exe";
    const string LauncherSha256 = "7fbbc8034f2ae7594c3e30021152c5b96496a4ae6d08093f532a4d04f5e727f7";
    const int LauncherSize = 23001088;

    readonly string dir;
    readonly bool nvidia;
    // root : dossier des versions de larp. Seul le programme de Suspect y est : ses donnees sont dans le dossier Home.
    public Suspect(string root, bool nvidia) { dir = Path.Combine(root, "Suspect"); this.nvidia = nvidia; }

    public override string Id => "suspect";
    public override string Name => "Suspect";
    public override string LauncherExe => Path.Combine(dir, "Suspect-Launcher.exe");
    public override string WindowClass => "Tauri Window";
    public override bool Installed => File.Exists(LauncherExe);
    public override string Folder => dir;
    public override string PageUrl => HomePage;

    public override string VersionText()
    {
        try
        {
            var version = Regex.Match(FileVersionInfo.GetVersionInfo(LauncherExe).FileVersion ?? "", @"^\d+\.\d+\.\d+");
            return version.Success ? "v" + version.Value : "";
        }
        catch (IOException) { return ""; } // efface entre-temps
    }

    // ---- Dossier de donnees, cherche comme Suspect le fait : variable, dossier choisi a sa premiere ouverture, sinon le dossier habituel
    // (sous son nom d'avant la 3.0 tant que Suspect ne l'a pas renomme).
    static string Home
    {
        get
        {
            foreach (var name in new[] { "SUSPECT_HOME", "VICTORY_SUSPECT_HOME" })
                if (Environment.GetEnvironmentVariable(name) is string asked && asked.Trim() != "") return asked;
            string usual = Path.Combine(Ops.LocalAppData, "Suspect"), before = Path.Combine(Ops.LocalAppData, "VIctorySuspect");
            var note = Path.Combine(usual, "home.txt");
            if (File.Exists(note))
            {
                // Jamais le dossier habituel a la place : la sauvegarde irait la ou Suspect ne la cherche pas.
                var chosen = File.ReadAllText(note).Trim();
                return Directory.Exists(chosen) ? chosen : throw new DirectoryNotFoundException($"le dossier où Suspect garde ses données n'est pas là ({chosen}) : branche son disque");
            }
            bool Used(string dir) => new[] { "versions", "data", "native" }.Any(part => Directory.Exists(Path.Combine(dir, part)));
            bool renamed = File.Exists(Path.Combine(usual, "launcher", "home.lock")) && Used(usual);
            return !renamed && (Used(before) || Directory.Exists(before) && !Directory.Exists(usual)) ? before : usual;
        }
    }
    static string ConfigFile => Path.Combine(Home, "launcher", "config.json");

    // Classic et Native, ses deux moteurs, ont chacun leurs sauvegardes.
    const string Title = "7952987A";
    static string ClassicData => Path.Combine(Home, "data", Title);
    static string NativeData => Path.Combine(Home, "native", "home", "data", Title);

    // Celles de la derniere partie jouee ; sans partie, ou a egalite, celles du moteur que Suspect lancera.
    public override string TitleData
    {
        get
        {
            DateTime classic = Saves.Newest(ClassicData), native = Saves.Newest(NativeData);
            return native > classic || native == classic && StartsNative ? NativeData : ClassicData;
        }
    }

    // Aux deux : la partie est la, quel que soit le moteur choisi dans Suspect. Mais une question seulement pour celui qu'il lancera.
    public override SaveSide[] SaveTargets => new[] { new SaveSide("Suspect Classic", ClassicData, onlyIfSure: StartsNative), new SaveSide("Suspect Native", NativeData, onlyIfSure: !StartsNative) };

    // Le moteur que Suspect lancera, d'apres sa propre regle : celui qu'on y a choisi s'il est installe ; sinon Classic, s'il est installe et que
    // la carte est une NVIDIA ; sinon celui qui reste.
    bool StartsNative
    {
        get
        {
            var versions = Path.Combine(Home, "versions");
            bool native = File.Exists(Path.Combine(Home, "native", "suspect-native.exe"));
            bool classic = nvidia && Directory.Exists(versions) && Directory.GetDirectories(versions).Any(v => ClassicNames.Any(name => File.Exists(Path.Combine(v, name + ".exe"))));
            var chosen = ChosenEngine();
            if (native || classic) return native && (chosen == "native" || !classic);
            return chosen == "" ? !nvidia : chosen == "native";
        }
    }

    static string ChosenEngine()
    {
        try
        {
            if (File.Exists(ConfigFile) && new JavaScriptSerializer().DeserializeObject(File.ReadAllText(ConfigFile)) is Dictionary<string, object> config
                && config.TryGetValue("engine", out var engine)) return engine as string ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { } // illisible : comme sans choix
        return "";
    }

    public override void WriteFirstConfig(string gameDir, bool discordStatus)
    {
        if (gameDir == null || File.Exists(ConfigFile)) return;
        var config = new Dictionary<string, object> { ["game_dir"] = gameDir };
        if (!discordStatus) config["native_discord"] = false; // Suspect l'affiche sinon de lui-meme
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile));
        File.WriteAllText(ConfigFile, new JavaScriptSerializer().Serialize(config), new UTF8Encoding(false));
    }

    // ---- Etat. Un Suspect ouvert sans passer par Scarlett compte aussi : il a les memes donnees.
    static readonly string[] LauncherNames = { "Suspect-Launcher", "VIctory-Suspect-Launcher" }; // le second : avant la 3.0
    static readonly string[] ClassicNames = { "suspect-classic", "suspect-classic-znver5", "victory-suspect", "victory-suspect-znver5" };

    public override bool GameOpen => ClassicNames.Any(name => AnyOpen(name, p => true)) || AnyOpen("suspect-native", IsNativeGame);
    public override bool LauncherOpen => LauncherNames.Any(name => AnyOpen(name, p => true));
    public override bool LauncherVisible => LauncherNames.Any(name => AnyOpen(name, p => EngineHost.FindWindow(p.Id, WindowClass) != IntPtr.Zero));

    // Le jeu est native\native\suspect-native.exe. Mais l'assistant du meme nom, un dossier au-dessus, se sert aussi de ce programme pour
    // preparer les shaders, avant la partie et parfois dix minutes apres. Comme chez Suspect : lance par l'assistant, ce n'est pas une partie.
    static bool IsNativeGame(Process p)
    {
        try { return IsNativeGame(p.MainModule.FileName, Ops.ParentProgram(p)); }
        catch (System.ComponentModel.Win32Exception) { return true; } // illisible (lance en administrateur) : dans le doute, une partie
    }
    internal static bool IsNativeGame(string exe, string parent)
    {
        const string helper = @"\native\suspect-native.exe", game = @"\native" + helper;
        bool Ends(string path, string end) => path.EndsWith(end, StringComparison.OrdinalIgnoreCase);
        return Ends(exe, game) && !(Ends(parent, helper) && !Ends(parent, game));
    }

    public override System.Windows.Size MinSize => new(980, 655); // en dessous, ses textes se chevauchent

    public override Process Start() => Process.Start(new ProcessStartInfo(LauncherExe) { UseShellExecute = true, WorkingDirectory = dir });

    // ---- Installation
    // Ce que les tests remplacent ; Scarlett n'utilise que les valeurs par defaut.
    internal sealed class InstallPlan
    {
#if TEST
        // Jamais le vrai serveur : « adresse|empreinte|taille » d'un faux programme local, ou une adresse qui ne repond pas.
        static readonly string[] test = (Environment.GetEnvironmentVariable("SCARLETT_TEST_SUSPECT") ?? "http://127.0.0.1:9/|" + LauncherSha256 + "|" + LauncherSize).Split('|');
        public string Url = test[0], Sha256 = test[1];
        public int Size = int.Parse(test[2]);
#else
        public string Url = LauncherUrl, Sha256 = LauncherSha256;
        public int Size = LauncherSize;
#endif
        public TimeSpan Wait = TimeSpan.FromSeconds(30); // sans rien recevoir du serveur
    }

    public override Task Install(IProgress<(int pct, string msg)> prog, CancellationToken cancel) => Install(prog, new InstallPlan(), cancel);

    internal async Task Install(IProgress<(int pct, string msg)> prog, InstallPlan plan, CancellationToken cancel)
    {
        prog.Report((0, $"Téléchargement de Suspect v{Version}…"));
        using var http = Release.Http();
        var data = new MemoryStream(plan.Size);
        await new Download(http, Name, plan.Wait, cancel).Append(plan.Url, data, plan.Size,
            got => prog.Report(((int)(got * 95L / plan.Size), $"Téléchargement de Suspect v{Version}… {got / 1048576} / {plan.Size / 1048576} Mo")));
        if (Download.Sha256(data) != plan.Sha256) throw new InvalidDataException("Le programme de Suspect est arrivé abîmé ou modifié. Installation annulée.");
        cancel.ThrowIfCancellationRequested();

        prog.Report((96, "Installation de Suspect…"));
        Directory.CreateDirectory(dir);
        var part = LauncherExe + ".installation";
        await Task.Run(() =>
        {
            using (var file = File.Create(part)) data.WriteTo(file);
            Download.WhenFree(() => File.Move(part, LauncherExe));
        });
        prog.Report((100, "Suspect est installé"));
    }
}

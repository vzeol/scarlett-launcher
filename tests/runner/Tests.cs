// Testeur UI Automation. Aucune souris, aucun clavier, aucun focus. N'agit que sur les processus dont l'exe est sous runs\.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;

static class Native
{
    public delegate bool EnumProc(IntPtr h, IntPtr p);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc c, IntPtr p);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EnumProc c, IntPtr p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport("user32.dll")] public static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint f, StringBuilder s, ref int n);

    public static string PathOf(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return "";
        try { var s = new StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : ""; }
        finally { CloseHandle(h); }
    }
    public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
    public static string Text(IntPtr h) { var s = new StringBuilder(1024); GetWindowText(h, s, 1024); return s.ToString(); }
    public static List<IntPtr> TopLevel(int pid)
    {
        var l = new List<IntPtr>();
        EnumWindows((h, p) => { GetWindowThreadProcessId(h, out var o); if (o == pid) l.Add(h); return true; }, IntPtr.Zero);
        return l;
    }
    public static bool OnScreen(IntPtr h)
    {
        if (!IsWindowVisible(h) || !GetWindowRect(h, out var r) || r.R <= r.L || r.B <= r.T) return false;
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77);
        return r.R > x && r.L < x + GetSystemMetrics(78) && r.B > y && r.T < y + GetSystemMetrics(79);
    }
    public static int Ask(IntPtr h, uint m) => SendMessageTimeout(h, m, IntPtr.Zero, IntPtr.Zero, 2, 3000, out var r) == IntPtr.Zero ? -1 : (int)r;
}

class Abort : Exception { public Abort(string m) : base(m) { } }   // arret de tout le banc
class Stop : Exception { public Stop(string m) : base(m) { } }     // arret du scenario : la suite n'a plus de sens

// Un scenario : son dossier, son launcher, ses verifications.
class Bench : IDisposable
{
    public static string Root, Bin, LauncherSource; public static bool Mock;
    public static int Pass, Fail, Skip;
    public readonly string Dir, TestHome;
    public Process App; public IntPtr Main;
    readonly string id;
    // Windows ramene une fenetre agrandie sur un ecran : autorise seulement dans les scenarios M.
    public volatile string Answer; public volatile int Asked; // bouton a choisir dans la prochaine fenetre de question, et questions vues
    public string ZipPlan; // « adresse|empreinte|taille » du ZIP de VODKA servi par le banc
    volatile bool stopWatch; public volatile bool MayBeOnScreen; Thread watch; volatile string abort;

    public string VodkaDir => Path.Combine(TestHome, "Local", "VODKA");
    public string VodkaSaves => Path.Combine(TestHome, "Roaming", "app.skuza.vodka", "data", "7952987A", "saves");
    public string LarpDir => Path.Combine(Dir, "larp", "larp-test-v9.9.0");
    public string LarpSaves => Path.Combine(LarpDir, "data", "7952987A", "saves");
    public string Backups => Path.Combine(Dir, "sauvegardes-avant-copie");
    string Json => Path.Combine(Dir, "launcher.json");

    public Bench(string id, bool larp, bool vodka, Dictionary<string, object> settings = null)
    {
        this.id = id;
        Dir = Path.Combine(Root, "runs", DateTime.Now.ToString("HHmmss") + "-" + id); TestHome = Dir; // versions de larp comprises : la detection des processus se limite a TestHome
        Directory.CreateDirectory(Path.Combine(TestHome, "Local")); Directory.CreateDirectory(Path.Combine(TestHome, "Roaming"));
        File.Copy(LauncherSource, Path.Combine(Dir, "Scarlett Launcher.exe"));
        // launcher.json de la 1.7.0, avec les reglages du banc par-dessus.
        var c = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(Root, "runner", "launcher-1.7.0.json")));
        c["DiscordStatus"] = false; c["AutoUpdateLauncher"] = false; c["AutoCrashRepair"] = false; c["VersionsRoot"] = "larp"; c["GameExe"] = ""; c["Engine"] = "ask"; c["LastEngine"] = "";
        if (larp)
        {
            var bin = Path.Combine(LarpDir, "bin"); Directory.CreateDirectory(bin);
            File.Copy(Path.Combine(Bin, "idle.exe"), Path.Combine(bin, "larp.exe"));
            File.WriteAllText(Path.Combine(bin, "launch.ps1"), "$logs = Join-Path $PSScriptRoot '..\\logs'\r\nStart-Sleep 3\r\nexit 0\r\n"); // faux lancement
            File.WriteAllText(Path.Combine(LarpDir, "BUILD.txt"), "larp v9.9.0 Windows AMD\r\n"); // plus recent que toute vraie version : pas de question de mise a jour
            var game = Path.Combine(Dir, "game"); Directory.CreateDirectory(game);
            foreach (var f in new[] { "game_scarlett_master.exe", "MicrosoftGame.Config", "common.rpf", "data.rpf", "levels.rpf" }) File.WriteAllText(Path.Combine(game, f), "");
            c["GameExe"] = Path.Combine(game, "game_scarlett_master.exe");
        }
        if (vodka)
        {
            Directory.CreateDirectory(VodkaDir);
            File.Copy(Path.Combine(Bin, "idle.exe"), Path.Combine(VodkaDir, "vodka.exe"));
            File.Copy(Path.Combine(Bin, "vodka-launcher.exe"), Path.Combine(VodkaDir, "vodka-launcher.exe"));
            File.WriteAllText(Path.Combine(VodkaDir, "CHANGELOG.md"), "# Changelog\r\n\r\n## " + File.ReadAllText(Path.Combine(Bin, "vodka-version.txt")).Trim() + " - test\r\n");
            File.WriteAllText(Path.Combine(VodkaDir, "MODIFICATIONS.md"), "copie de Scarlett"); // sinon Scarlett propose de le remplacer
        }
        if (settings != null) foreach (var kv in settings) c[kv.Key] = kv.Value;
        File.WriteAllText(Json, new JavaScriptSerializer().Serialize(c), new UTF8Encoding(false));
    }

    // ---- Resultats
    public bool Check(string what, bool ok, string detail = null)
    {
        if (ok) Pass++; else Fail++;
        Say(ok ? "PASS" : "FAIL", what + (!ok && !string.IsNullOrEmpty(detail) ? "  [" + detail + "]" : ""), ok ? ConsoleColor.Green : ConsoleColor.Red);
        return ok;
    }
    public void Need(string what, bool ok, string detail = null) { if (!Check(what, ok, detail)) throw new Stop(what); }
    public void SkipIt(string what) { Skip++; Say("SKIP", what, ConsoleColor.Yellow); }
    public void Note(string what) => Say("NOTE", what, ConsoleColor.Gray);
    void Say(string tag, string what, ConsoleColor col)
    {
        lock (Console.Out) { Console.ForegroundColor = col; Console.Write("  " + tag + " "); Console.ResetColor(); Console.WriteLine(id + ": " + what); }
    }
    public bool Until(Func<bool> f, int ms = 8000)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            if (abort != null) throw new Abort(abort);
            try { if (f()) return true; } catch (ElementNotAvailableException) { } catch (COMException) { } catch (IOException) { } catch (InvalidOperationException) { } catch (ArgumentException) { }
            if (sw.ElapsedMilliseconds > ms) return false;
            Thread.Sleep(120);
        }
    }

    // ---- Launcher
    public void Launch(bool shift = false)
    {
        var psi = new ProcessStartInfo(Path.Combine(Dir, "Scarlett Launcher.exe")) { UseShellExecute = false, WorkingDirectory = Dir };
        psi.EnvironmentVariables["SCARLETT_TEST_HOME"] = TestHome;
        psi.EnvironmentVariables["SCARLETT_TEST_GPU"] = "amd";
        psi.EnvironmentVariables.Remove("SCARLETT_TEST_SHIFT"); psi.EnvironmentVariables.Remove("SCARLETT_TEST_ZIP");
        if (ZipPlan != null) psi.EnvironmentVariables["SCARLETT_TEST_ZIP"] = ZipPlan;
        if (shift) psi.EnvironmentVariables["SCARLETT_TEST_SHIFT"] = "1";
        App = Process.Start(psi); Main = IntPtr.Zero;
        Need("fenêtre principale ouverte", Until(() =>
        {
            if (App.HasExited) throw new Stop("le launcher s'est fermé au démarrage (code " + App.ExitCode + ")");
            Main = Native.TopLevel(App.Id).FirstOrDefault(h => Native.IsWindowVisible(h) && Native.Text(h) == "Scarlett Launcher" && Native.Class(h).StartsWith("HwndWrapper"));
            return Main != IntPtr.Zero;
        }, 25000));
        if (Native.OnScreen(Main)) throw new Abort("la fenêtre de test est visible à l'écran : le code TEST (Left=-6000) manque. Banc arrêté.");
        stopWatch = false; watch = new Thread(Watch) { IsBackground = true }; watch.Start();
    }
    // Boites de dialogue inattendues : elles bloqueraient le test (et l'ecran de l'utilisateur). Notees en echec puis refusees.
    void Watch()
    {
        var app = App; var seen = new HashSet<IntPtr>();
        while (!stopWatch)
        {
            try
            {
                if (app.HasExited) return;
                if (!MayBeOnScreen && Native.OnScreen(Main)) { abort = "la fenêtre de test est passée sur l'écran. Banc arrêté."; app.Kill(); return; }
                foreach (var h in Native.TopLevel(app.Id).Where(w => Native.IsWindowVisible(w)))
                {
                    if (Native.Class(h) == "#32770")
                    {
                        if (seen.Add(h))
                        {
                            var t = new List<string>(); Native.EnumChildWindows(h, (c, p) => { t.Add(Native.Text(c)); return true; }, IntPtr.Zero);
                            Check("aucune boîte de dialogue", false, Native.Text(h) + " : " + string.Join(" | ", t.Where(x => x != "")).Replace("\n", " "));
                        }
                        Native.PostMessage(h, 0x0111, (IntPtr)7, IntPtr.Zero); // Non
                        Native.PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); // ou fermer
                    }
                    else if (h != Main && !Native.IsWindowEnabled(Main) && Native.Text(h) == "Scarlett Launcher" && seen.Add(h))
                    {
                        Asked++;
                        var answer = Answer; Answer = null;
                        if (answer != null)
                        {
                            var wanted = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, answer));
                            AutomationElement button = null;
                            for (int n = 0; n < 20 && button == null; n++) { Thread.Sleep(100); button = AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, wanted); }
                            if (button != null) { Invoke(button); continue; }
                            Check("bouton « " + answer + " » dans la question", false, "absent");
                        }
                        Note("fenêtre de question fermée par le banc");
                        Native.PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    }
                }
            }
            catch (InvalidOperationException) { }
            Thread.Sleep(150);
        }
    }
    public void CloseApp()
    {
        Native.PostMessage(Main, 0x0010, IntPtr.Zero, IntPtr.Zero);
        bool ok = App.WaitForExit(8000);
        stopWatch = true; watch?.Join(1000);
        Check("fermeture normale de Scarlett", ok);
        if (!ok) try { App.Kill(); App.WaitForExit(3000); } catch { }
    }

    // ---- UI Automation
    AutomationElement Tree => AutomationElement.FromHandle(Main);
    static Condition ById(string i) => new PropertyCondition(AutomationElement.AutomationIdProperty, i);
    // Affiche = present dans l'arbre UIA.
    AutomationElement First(Condition c, Func<AutomationElement, bool> also = null) =>
        Tree.FindAll(TreeScope.Descendants, c).Cast<AutomationElement>().FirstOrDefault(e => { try { return also == null || also(e); } catch (ElementNotAvailableException) { return false; } });
    public AutomationElement El(string i) { try { return First(ById(i)); } catch (ElementNotAvailableException) { return null; } }
    public bool Has(string i) => El(i) != null;
    public string TextOf(string i) { try { return El(i)?.Current.Name ?? "<absent>"; } catch (ElementNotAvailableException) { return "<absent>"; } }
    static void Invoke(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    // Une commande UIA peut etre executee par Scarlett et se terminer quand meme par une erreur ici (page deja remplacee,
    // delai depasse). On ne la renvoie que si rien n'a bouge ; la verification qui suit juge le resultat.
    bool Act(Func<AutomationElement> find, Action<AutomationElement> act, Func<AutomationElement, bool> done)
    {
        bool sent = false;
        return Until(() =>
        {
            var e = find();
            if (e == null) return sent;
            if (sent && done(e)) return true;
            if (!e.Current.IsEnabled) return false;
            try { act(e); return true; }
            catch (Exception x) when (x is ElementNotAvailableException || x is COMException || x is InvalidOperationException || x is TimeoutException)
            {
                sent = true;
                Note("commande terminée par une erreur : " + x.GetType().Name);
                return false;
            }
        });
    }
    public void Click(string i)
    {
        if (Act(() => El(i), Invoke, e => false)) return;
        var last = El(i);
        Need("cliquer " + i, false, (last == null ? "absent" : "désactivé") + ", page : " + Page());
    }
    public void ClickNamed(string name)
    {
        var c = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, name));
        if (!Act(() => First(c), Invoke, e => false)) Need("cliquer « " + name + " »", false, "absent");
    }
    public bool? Ticked(string i)
    {
        ToggleState? s = null;
        Until(() => { var e = El(i); if (e == null) return false; s = ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState; return true; }, 3000);
        return s == null ? (bool?)null : s == ToggleState.On;
    }
    public void Toggle(string i)
    {
        var before = Ticked(i);
        if (!Act(() => El(i), e => ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle(), e => Ticked(i) != before)) Need("cocher " + i, false, "absent");
    }
    public bool Tab(string name)
    {
        var c = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton);
        Func<AutomationElement> find = () => First(c, e => e.Current.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
        return Until(() => { var e = find(); if (e == null) return false; ((SelectionItemPattern)e.GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); return true; })
            && Until(() => ((SelectionItemPattern)find().GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected, 3000);
    }

    static readonly Dictionary<string, string> Marks = new() { ["accueil"] = "VodkaCard", ["larp"] = "PlayBtn", ["réglages"] = "SetBack", ["journal"] = "JrnBack", ["mises à jour"] = "UpdBack", ["assistant"] = "SetupBack", ["vodka"] = "VodkaBack" };
    public string Page() { try { var l = Marks.Where(m => Has(m.Value)).Select(m => m.Key).ToList(); return l.Count == 0 ? "aucune" : string.Join("+", l); } catch (Exception e) { return "?" + e.GetType().Name; } }
    // La page demandee, et elle seule, est affichee.
    public void Expect(string page, string how, int ms = 8000) => Need(how + " -> " + page, Until(() => Page() == page, ms), "page : " + Page() + (Has("MenuNote") ? ", note : " + TextOf("MenuNote") : ""));

    // ---- Configuration
    public object Cfg(string k) { var d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Json)); return d.TryGetValue(k, out var v) ? v : null; }
    public bool CfgIs(string k, object v, int ms = 4000) => Until(() => Equals(Cfg(k), v), ms);

    // ---- Faux VODKA
    List<Process> Mine(string name) => Process.GetProcessesByName(name).Where(p => Native.PathOf(p.Id).StartsWith(Dir + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
    public (int pid, IntPtr hwnd) Fake()
    {
        foreach (var p in Mine("vodka-launcher"))
        {
            var f = Path.Combine(VodkaDir, "fake-" + p.Id + ".hwnd");
            if (File.Exists(f) && long.TryParse(File.ReadAllText(f), out var h)) return (p.Id, new IntPtr(h));
        }
        return (0, IntPtr.Zero);
    }
    public int FakeCount => Mine("vodka-launcher").Count;
    public static bool Alive(int pid) { try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch { return false; } }
    static bool Child(IntPtr h) => (Native.GetWindowLong(h, -16) & 0x40000000) != 0;
    public bool Embedded(IntPtr h) => Native.IsWindow(h) && Child(h) && Native.GetParent(h) != IntPtr.Zero && Native.GetAncestor(h, 2) == Main;
    public static bool Free(IntPtr h) => Native.IsWindow(h) && !Child(h) && Native.IsWindowVisible(h) && Native.GetAncestor(h, 1) == Native.GetDesktopWindow();
    public (int pid, IntPtr hwnd) ExpectEmbedded(string how, int ms = 15000)
    {
        Expect("vodka", how, ms);
        var f = (pid: 0, hwnd: IntPtr.Zero);
        Need("fenêtre VODKA intégrée dans Scarlett", Until(() => { f = Fake(); return f.pid != 0 && Embedded(f.hwnd); }), "pid " + f.pid);
        Check("un seul launcher VODKA ouvert", FakeCount == 1, FakeCount + " processus");
        Check("la fenêtre intégrée remplit la page", Until(() => { Native.GetClientRect(Native.GetParent(f.hwnd), out var a); Native.GetWindowRect(f.hwnd, out var b); return a.R > 300 && b.R - b.L == a.R && b.B - b.T == a.B; }, 3000));
        return f;
    }
    public void QuitFake((int pid, IntPtr hwnd) f)
    {
        Native.PostMessage(f.hwnd, 0x8002, IntPtr.Zero, IntPtr.Zero);
        Need("le faux VODKA s'est fermé", Until(() => !Alive(f.pid)));
    }

    public Process StartLarp() => Process.Start(new ProcessStartInfo(Path.Combine(LarpDir, "bin", "larp.exe")) { UseShellExecute = false });
    public Process StartVodkaGame() => Process.Start(new ProcessStartInfo(Path.Combine(VodkaDir, "vodka.exe")) { UseShellExecute = false });

    // ---- Sauvegardes
    public static void WriteSaves(string dir, string content, DateTime when)
    {
        Directory.CreateDirectory(Path.Combine(dir, "sous"));
        foreach (var n in new[] { "partie0001", "sous\\profil.bin" }) { var f = Path.Combine(dir, n); File.WriteAllText(f, content + "/" + n); File.SetLastWriteTime(f, when); }
    }
    public static string Read(string dir) => !Directory.Exists(dir) ? "<aucune>" : string.Join(";", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f.Substring(dir.Length + 1) + "=" + File.ReadAllText(f)));
    public bool HasBackup(string expected) => Directory.Exists(Backups) && Directory.GetDirectories(Backups).Any(d => Read(d) == expected);

    public void Dispose()
    {
        stopWatch = true;
        // Uniquement les processus de ce scenario : leur exe est dans son dossier.
        foreach (var name in new[] { "Scarlett Launcher", "vodka-launcher", "vodka", "larp" })
            foreach (var p in Mine(name))
                try { p.Kill(); p.WaitForExit(3000); } catch { }
    }
}

static class Tests
{
    static void Launched(Bench b, string page, bool shift = false, int ms = 15000) { b.Launch(shift); b.Expect(page, "démarrage", ms); }

    static void Home(Bench b)
    {
        foreach (var i in new[] { "LarpCard", "VodkaCard", "RememberChk", "FollowChk", "LogsBtn", "SelfBtn", "SetBtn" }) b.Check("accueil : " + i + " présent", b.Until(() => b.Has(i), 2000));
    }
    static void SettingsAndJournal(Bench b, string origin)
    {
        b.Click("SetBtn"); b.Expect("réglages", origin + " > réglages");
        b.Click("SetBack"); b.Expect(origin, "réglages > retour");
        b.Click("LogsBtn"); b.Expect("journal", origin + " > journal");
        b.Click("JrnBack"); b.Expect(origin, "journal > retour");
    }
    static void JournalFromSettings(Bench b, string origin)
    {
        b.Click("SetBtn"); b.Expect("réglages", origin + " > réglages");
        b.Need("onglet Dépannage", b.Tab("Dépannage"));
        b.ClickNamed("Ouvrir le journal"); b.Expect("journal", "dépannage > ouvrir le journal");
        b.Click("JrnBack"); b.Expect("réglages", "journal > retour");
        b.Click("SetBack"); b.Expect(origin, "réglages > retour");
    }

    static void A(Bench b)
    {
        Launched(b, "accueil"); Home(b);
        b.Check("Retenir mon choix est décoché", b.Ticked("RememberChk") == false);
        b.Click("LarpCard"); b.Expect("assistant", "carte larp sans larp");
        b.Click("SetupBack"); b.Expect("accueil", "assistant > retour");
        SettingsAndJournal(b, "accueil");
        b.CloseApp();
    }
    static void B(Bench b)
    {
        Launched(b, "accueil");
        b.Click("LarpCard"); b.Expect("larp", "carte larp");
        foreach (var i in new[] { "LarpBack", "VerBtn", "UpdPill", "LogsBtn", "SelfBtn", "SetBtn" }) b.Check("page larp : " + i + " présent", b.Until(() => b.Has(i), 2000));
        b.Click("LarpBack"); b.Expect("accueil", "larp > retour");
        SettingsAndJournal(b, "accueil"); JournalFromSettings(b, "accueil");
        b.Click("LarpCard"); b.Expect("larp", "carte larp");
        SettingsAndJournal(b, "larp"); JournalFromSettings(b, "larp");
        b.Click("SetBtn"); b.Expect("réglages", "larp > réglages");
        foreach (var t in new[] { "Scarlett", "Graphismes", "Touches", "Installation", "Dépannage" }) b.Check("onglet " + t, b.Tab(t));
        b.Click("SetBack"); b.Expect("larp", "réglages > retour");
        b.Click("UpdPill");
        if (b.Until(() => b.Has("UpdBack"), 15000)) { b.Expect("mises à jour", "pastille de mise à jour"); b.Click("UpdBack"); b.Expect("larp", "mises à jour > retour"); }
        else b.SkipIt("page des mises à jour (liste des versions indisponible ?) : " + b.TextOf("UpdPill"));
        b.CloseApp();
    }
    static void C(Bench b)
    {
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        Native.Ask(f.hwnd, 0x8001); Native.Ask(f.hwnd, 0x8001);
        b.Click("VodkaBack"); b.Expect("accueil", "VODKA > retour");
        b.Check("VODKA toujours ouvert après le retour", Bench.Alive(f.pid));
        b.Click("VodkaCard"); var g = b.ExpectEmbedded("carte VODKA, 2e fois");
        b.Check("même processus VODKA", g.pid == f.pid, f.pid + " puis " + g.pid);
        b.Check("session conservée (compteur = 2)", Native.Ask(g.hwnd, 0x8003) == 2);
        b.Click("VodkaSeparate");
        b.Check("VODKA détaché, fenêtre indépendante", b.Until(() => Bench.Free(f.hwnd)));
        b.Check("VODKA vivant après séparation", Bench.Alive(f.pid) && Native.Ask(f.hwnd, 0x8003) == 2);
        b.Check("Scarlett toujours ouvert", !b.App.HasExited);
        if (Native.IsWindowVisible(b.Main)) b.Expect("accueil", "ouvrir séparément"); else b.Note("Scarlett est caché (zone de notification) après la séparation");
        b.CloseApp();
        b.Check("VODKA vivant après la fermeture de Scarlett", Bench.Alive(f.pid) && Bench.Free(f.hwnd));
    }
    static void C2(Bench b)
    {
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.CloseApp(); Thread.Sleep(500);
        b.Check("VODKA vivant et détaché après fermeture de Scarlett", Bench.Alive(f.pid) && Bench.Free(f.hwnd));
    }
    static void C3(Bench b)
    {
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.Click("VodkaBack"); b.Expect("accueil", "VODKA > retour");
        b.CloseApp(); Thread.Sleep(500);
        b.Check("fermeture depuis l'accueil : VODKA vivant et détaché", Bench.Alive(f.pid) && Bench.Free(f.hwnd));
    }

    // VODKA s'agrandit depuis sa propre barre de titre : il reecrit son style. Scarlett s'agrandit a sa place, puis revient.
    static void M1(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.MayBeOnScreen = true;
        foreach (bool zoomed in new[] { true, false })
        {
            string what = zoomed ? "agrandir" : "agrandir une 2e fois";
            Native.PostMessage(f.hwnd, 0x8005, IntPtr.Zero, IntPtr.Zero);
            b.Check(what + " : Scarlett " + (zoomed ? "agrandi" : "revenu à sa taille"), b.Until(() => Native.IsZoomed(b.Main) == zoomed, 5000));
            Thread.Sleep(1500);
            b.Check(what + " : la fenêtre VODKA a survécu", Bench.Alive(f.pid) && Native.IsWindow(f.hwnd));
            var g = b.ExpectEmbedded(what); b.Check(what + " : même processus", g.pid == f.pid);
        }
        b.CloseApp();
        b.Check("VODKA vivant et détaché après fermeture de Scarlett", Bench.Alive(f.pid) && Bench.Free(f.hwnd));
    }
    // Fermer Scarlett juste apres que VODKA s'est agrandi, avant que Scarlett ait pu reagir.
    static void M2(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.MayBeOnScreen = true;
        Native.PostMessage(f.hwnd, 0x8005, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(100);
        b.CloseApp(); Thread.Sleep(500);
        b.Check("fermeture juste après l'agrandissement : VODKA vivant et détaché", Bench.Alive(f.pid) && Bench.Free(f.hwnd));
    }

    static readonly Dictionary<string, object> Old = new()
    {
        ["Imported"] = true, ["PadOnly"] = true, ["Prompts"] = "playstation", ["TriggerRumble"] = true, ["CoresTitle"] = false, ["PipelineWait"] = false, ["TestVersions"] = false, ["AutoBackup"] = false,
        ["IgnoredLarp"] = "v1.2.3", ["WarmupThreads"] = 7, 
    };
    static void D(Bench b)
    {
        var now = DateTime.Now;
        Bench.WriteSaves(b.VodkaSaves, "vieux-vodka", now.AddDays(-2)); Bench.WriteSaves(b.LarpSaves, "larp-recent", now.AddDays(-1));
        string oldVodka = Bench.Read(b.VodkaSaves), larp = Bench.Read(b.LarpSaves);
        Launched(b, "accueil");
        b.Click("LarpCard"); b.Expect("larp", "carte larp");
        b.Click("LarpBack"); b.Expect("accueil", "larp > retour");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.Check("sauvegarde larp (plus récente) copiée vers VODKA", b.Until(() => Bench.Read(b.VodkaSaves) == larp, 3000), Bench.Read(b.VodkaSaves));
        b.Check("ancienne sauvegarde VODKA mise de côté", b.HasBackup(oldVodka));
        b.Check("LastEngine = vodka", b.CfgIs("LastEngine", "vodka"));

        Bench.WriteSaves(b.VodkaSaves, "vodka-recent", now.AddMinutes(-1)); var vodka = Bench.Read(b.VodkaSaves);
        b.Click("VodkaBack"); b.Expect("accueil", "VODKA > retour");
        b.Click("LarpCard"); b.Expect("larp", "carte larp");
        b.Need("bouton Jouer prêt", b.Until(() => b.TextOf("PlayBtn").Contains("Jouer")), b.TextOf("PlayBtn") + " / " + b.TextOf("Status"));
        b.Click("PlayBtn"); // faux launch.ps1 : attend 3 s puis s'arrete
        b.Check("Jouer : sauvegarde VODKA (plus récente) revenue dans larp", b.Until(() => Bench.Read(b.LarpSaves) == vodka, 6000), Bench.Read(b.LarpSaves) + " / " + b.TextOf("Status"));
        b.Check("ancienne sauvegarde larp mise de côté", b.HasBackup(larp));
        b.Check("LastEngine = larp", b.CfgIs("LastEngine", "larp"));
        b.Check("le faux jeu s'est arrêté", b.Until(() => b.TextOf("PlayBtn").Contains("Jouer"), 20000), b.TextOf("PlayBtn"));
        b.Click("LarpBack"); b.Expect("accueil", "larp > retour");
        b.Click("VodkaCard"); var g = b.ExpectEmbedded("retour sur VODKA");
        b.Check("même processus VODKA", g.pid == f.pid);
        b.CloseApp();
        foreach (var kv in Old)
        {
            var js = new JavaScriptSerializer(); var v = b.Cfg(kv.Key);
            b.Check("réglage 1.7.0 conservé : " + kv.Key, js.Serialize(v) == js.Serialize(kv.Value), js.Serialize(v));
        }
        b.Check("temps de jeu 1.7.0 conservé", b.Cfg("Playtime") is Dictionary<string, object> t && t.TryGetValue("ancienne-version", out var min) && Equals(min, 42));
        b.Check("clé inconnue de launcher.json conservée", Equals(b.Cfg("CleInconnue"), "x"), "perdue à l'enregistrement");
    }
    static void NotCarried(Bench b, string why)
    {
        string v = Bench.Read(b.VodkaSaves), l = Bench.Read(b.LarpSaves);
        Launched(b, "accueil");
        b.Click("VodkaCard"); b.ExpectEmbedded("carte VODKA");
        b.Check(why + " : sauvegarde VODKA intacte", Bench.Read(b.VodkaSaves) == v);
        b.Check(why + " : sauvegarde larp intacte", Bench.Read(b.LarpSaves) == l);
        b.CloseApp();
    }
    static void D2(Bench b) { Bench.WriteSaves(b.LarpSaves, "larp-vieux", DateTime.Now.AddDays(-2)); Bench.WriteSaves(b.VodkaSaves, "vodka-recent", DateTime.Now.AddDays(-1)); NotCarried(b, "VODKA plus récent"); }
    static void D3(Bench b)
    {
        Bench.WriteSaves(b.LarpSaves, "larp-recent", DateTime.Now.AddDays(-1)); Bench.WriteSaves(b.VodkaSaves, "vodka-vieux", DateTime.Now.AddDays(-2));
        NotCarried(b, "copie désactivée");
    }

    // Copie impossible (fichier verrouille) : rien n'est perdu et Scarlett reste utilisable.
    static void D4(Bench b)
    {
        Bench.WriteSaves(b.LarpSaves, "larp-recent", DateTime.Now.AddDays(-1)); Bench.WriteSaves(b.VodkaSaves, "vodka-vieux", DateTime.Now.AddDays(-2));
        string v = Bench.Read(b.VodkaSaves), l = Bench.Read(b.LarpSaves);
        Launched(b, "accueil");
        using (new FileStream(Path.Combine(b.LarpSaves, "partie0001"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            b.Click("VodkaCard");
            b.Check("échec de copie : un message, ou VODKA ouvert quand même", b.Until(() => b.Page() == "vodka" || b.Has("MenuNote") && b.TextOf("MenuNote") != "", 8000), b.Page() + " / " + b.TextOf("MenuNote"));
            b.Note("après l'échec : page " + b.Page() + ", note : " + b.TextOf("MenuNote"));
        }
        b.Check("échec de copie : sauvegarde VODKA intacte", Bench.Read(b.VodkaSaves) == v, Bench.Read(b.VodkaSaves));
        b.Check("échec de copie : sauvegarde larp intacte", Bench.Read(b.LarpSaves) == l);
        if (b.Has("VodkaBack")) b.Click("VodkaBack");
        b.Expect("accueil", "après l'échec de copie");
        b.CloseApp();
    }

    // Reprendre une session VODKA restee ouverte, apres une partie larp : la sauvegarde suit, comme a l'ouverture.
    static void D5(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        Bench.WriteSaves(b.VodkaSaves, "vodka-vieux", DateTime.Now.AddDays(-2));
        string old = Bench.Read(b.VodkaSaves);
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.Click("VodkaBack"); b.Expect("accueil", "VODKA > retour");
        b.Click("LarpCard"); b.Expect("larp", "carte larp");
        b.Click("PlayBtn"); b.Need("LastEngine = larp", b.CfgIs("LastEngine", "larp", 8000));
        b.Need("le faux jeu s'est arrêté", b.Until(() => b.TextOf("PlayBtn").Contains("Jouer"), 20000), b.TextOf("PlayBtn"));
        Bench.WriteSaves(b.LarpSaves, "larp-rejoue", DateTime.Now); string larp = Bench.Read(b.LarpSaves);
        b.Click("LarpBack"); b.Expect("accueil", "larp > retour");
        using (new FileStream(Path.Combine(b.LarpSaves, "partie0001"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            b.Click("VodkaCard");
            b.Check("copie impossible : un message", b.Until(() => b.TextOf("MenuNote").Contains("sauvegarde"), 4000), b.TextOf("MenuNote"));
            b.Expect("accueil", "copie impossible");
            b.Check("copie impossible : session VODKA et sauvegarde gardées", Bench.Alive(f.pid) && Bench.Read(b.VodkaSaves) == old);
        }
        b.Click("VodkaCard"); var g = b.ExpectEmbedded("reprendre VODKA");
        b.Check("même processus VODKA", g.pid == f.pid);
        b.Check("reprise : sauvegarde larp copiée vers VODKA", Bench.Read(b.VodkaSaves) == larp, Bench.Read(b.VodkaSaves));
        b.Check("reprise : ancienne sauvegarde VODKA mise de côté", b.HasBackup(old));
        b.Check("reprise : LastEngine = vodka", b.CfgIs("LastEngine", "vodka"));
        b.CloseApp();
    }

    // Bug de la 1.7.0 : "Retour au menu" depuis VODKA ramenait sur la page de larp au lieu de l'accueil commun.
    static void BackGoesHome(Bench b)
    {
        b.Click("VodkaBack"); bool larp = false; var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 2500) { larp |= b.Has("PlayBtn"); Thread.Sleep(50); }
        b.Check("Retour au menu depuis VODKA n'affiche jamais la page de larp", !larp);
        b.Expect("accueil", "Retour au menu depuis VODKA");
    }
    static void BUG1(Bench b)
    {
        Launched(b, "accueil");
        b.Click("VodkaCard"); b.ExpectEmbedded("carte VODKA"); BackGoesHome(b);
        b.Click("LarpCard"); b.Expect("larp", "carte larp"); b.Click("LarpBack"); b.Expect("accueil", "larp > retour"); // passage par larp avant VODKA
        b.Click("VodkaCard"); b.ExpectEmbedded("carte VODKA"); BackGoesHome(b);
        b.CloseApp();
    }

    static void E1(Bench b)
    {
        Launched(b, "larp");
        b.Click("LarpBack"); b.Expect("accueil", "larp > retour");
        b.Check("Retenir mon choix est coché", b.Ticked("RememberChk") == true);
        b.CloseApp(); b.Check("Engine reste larp", b.CfgIs("Engine", "larp"));
    }
    static void E2(Bench b)
    {
        b.Launch(); b.ExpectEmbedded("démarrage avec VODKA retenu", 45000);
        b.Click("VodkaBack"); b.Expect("accueil", "VODKA > retour");
        b.Check("Retenir mon choix est coché", b.Ticked("RememberChk") == true);
        b.CloseApp(); b.Check("Engine reste vodka", b.CfgIs("Engine", "vodka"));
    }
    static void Shift(Bench b, string engine)
    {
        Launched(b, "accueil", true); Thread.Sleep(3000);
        b.Expect("accueil", "Maj au démarrage, 3 s après"); b.Check("VODKA n'a pas été lancé", b.FakeCount == 0);
        b.Check("Retenir mon choix est coché", b.Ticked("RememberChk") == true);
        b.CloseApp(); b.Check("Engine reste " + engine, b.CfgIs("Engine", engine));
    }
    static void E3(Bench b) => Shift(b, "larp");
    static void E4(Bench b) => Shift(b, "vodka");
    const string ToggleHint = "si la case a changé mais pas le fichier : TogglePattern ne déclenche pas Click, il faut Checked/Unchecked";
    static void E5(Bench b)
    {
        Launched(b, "accueil", true);
        b.Toggle("RememberChk"); b.Check("la case se décoche", b.Ticked("RememberChk") == false);
        b.Check("décocher Retenir écrit Engine = ask", b.CfgIs("Engine", "ask"), "Engine = " + b.Cfg("Engine") + " ; " + ToggleHint);
        b.Toggle("FollowChk"); b.Check("décocher Copier écrit SaveFollows = false", b.CfgIs("SaveFollows", false), ToggleHint);
        b.CloseApp();
        Launched(b, "accueil"); b.Check("après redémarrage : Retenir décoché", b.Ticked("RememberChk") == false); b.Check("après redémarrage : Copier décoché", b.Ticked("FollowChk") == false);
        b.CloseApp();
    }
    static void E6(Bench b)
    {
        Launched(b, "accueil");
        b.Toggle("RememberChk"); b.Click("LarpCard"); b.Expect("larp", "carte larp"); b.Check("choix larp retenu", b.CfgIs("Engine", "larp"), "Engine = " + b.Cfg("Engine"));
        b.Click("LarpBack"); b.Expect("accueil", "larp > retour");
        b.Click("VodkaCard"); b.ExpectEmbedded("carte VODKA"); b.Check("choix VODKA retenu", b.CfgIs("Engine", "vodka"), "Engine = " + b.Cfg("Engine"));
        b.CloseApp();
    }

    // La case cochee tient jusqu'au clic sur une carte, meme si l'accueil se rafraichit ou si on change de page.
    static void E7(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        Launched(b, "accueil");
        b.Toggle("RememberChk"); b.Check("la case se coche", b.Ticked("RememberChk") == true);
        Thread.Sleep(6000); // fin de la recherche de mises a jour
        b.Check("toujours cochée après la recherche de mises à jour", b.Ticked("RememberChk") == true);
        SettingsAndJournal(b, "accueil");
        b.Check("toujours cochée après les réglages et le journal", b.Ticked("RememberChk") == true);
        b.Check("rien n'est retenu avant le clic sur une carte", Equals(b.Cfg("Engine"), "ask"));
        b.Click("LarpCard"); b.Expect("larp", "carte larp"); b.Check("choix larp retenu", b.CfgIs("Engine", "larp"));
        b.CloseApp();
    }

    static void F(Bench b)
    {
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.QuitFake(f); b.Expect("accueil", "VODKA fermé pendant qu'il était affiché");
        b.Click("VodkaCard"); var g = b.ExpectEmbedded("rouvrir VODKA"); b.Check("nouveau processus", g.pid != f.pid);
        b.CloseApp();
    }
    static void F2(Bench b)
    {
        Launched(b, "accueil");
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("carte VODKA");
        b.Click("VodkaBack"); b.Expect("accueil", "VODKA > retour");
        b.QuitFake(f); Thread.Sleep(2500); b.Expect("accueil", "VODKA fermé depuis l'accueil");
        b.Click("VodkaCard"); var g = b.ExpectEmbedded("rouvrir VODKA"); b.Check("nouveau processus", g.pid != f.pid);
        b.CloseApp();
    }
    static void G(Bench b)
    {
        var larp = b.StartLarp();
        Launched(b, "accueil");
        b.Click("LarpCard"); b.Expect("larp", "carte larp, jeu lancé"); b.Click("LarpBack"); b.Expect("accueil", "larp > retour, jeu lancé");
        b.Click("VodkaCard");
        b.Check("message affiché dans MenuNote", b.Until(() => b.TextOf("MenuNote").IndexOf("larp", StringComparison.OrdinalIgnoreCase) >= 0, 4000), b.TextOf("MenuNote"));
        Thread.Sleep(1500); b.Expect("accueil", "carte VODKA refusée"); b.Check("VODKA n'a pas été lancé", b.FakeCount == 0);
        larp.Kill(); larp.WaitForExit(3000); Thread.Sleep(2000);
        b.Click("VodkaCard"); b.ExpectEmbedded("carte VODKA après la fermeture de larp");
        b.CloseApp();
    }

    // Partie VODKA en cours sans son launcher : pas de deuxieme ouverture.
    static void G2(Bench b)
    {
        var game = b.StartVodkaGame();
        Launched(b, "accueil");
        b.Click("VodkaCard");
        b.Check("message affiché dans MenuNote", b.Until(() => b.TextOf("MenuNote").IndexOf("VODKA", StringComparison.OrdinalIgnoreCase) >= 0, 4000), b.TextOf("MenuNote"));
        Thread.Sleep(1500); b.Expect("accueil", "carte VODKA pendant une partie VODKA"); b.Check("pas de launcher VODKA en plus", b.FakeCount == 0);
        b.Click("LarpCard"); b.Expect("larp", "carte larp pendant une partie VODKA");
        b.Check("Scarlett n'a pas fermé la partie VODKA", !game.HasExited);
        b.CloseApp(); b.Check("partie VODKA vivante après la fermeture de Scarlett", !game.HasExited);
    }
    // VODKA retenu puis desinstalle : accueil, sans rien telecharger.
    static void H1(Bench b)
    {
        Launched(b, "accueil", ms: 45000); Thread.Sleep(3000);
        b.Expect("accueil", "VODKA retenu mais absent, 3 s après"); b.Check("rien n'a été installé", !Directory.Exists(b.VodkaDir));
        b.CloseApp();
    }
    // Le launcher de VODKA plante avant d'afficher sa fenetre.
    static void H2(Bench b)
    {
        var mode = Path.Combine(b.VodkaDir, "fake-mode.txt"); File.WriteAllText(mode, "crash");
        Launched(b, "accueil");
        b.Click("VodkaCard"); Thread.Sleep(3000); b.Expect("accueil", "VODKA planté au démarrage", 15000);
        File.Delete(mode);
        b.Click("VodkaCard"); b.ExpectEmbedded("nouvel essai après le plantage");
        b.CloseApp();
    }

    // PC lent : la fenetre de VODKA est visible avant de repondre.
    static void H3(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        File.WriteAllText(Path.Combine(b.VodkaDir, "fake-mode.txt"), "slow");
        Launched(b, "accueil");
        b.Click("VodkaCard"); b.ExpectEmbedded("VODKA lent à répondre", 20000);
        b.CloseApp();
    }

    // VODKA officiel installe : sans la marque de la copie de Scarlett.
    static string Mark(Bench b) => Path.Combine(b.VodkaDir, "MODIFICATIONS.md");
    static void AddMods(Bench b)
    {
        File.Delete(Mark(b));
        Directory.CreateDirectory(Path.Combine(b.VodkaDir, "mods")); File.WriteAllText(Path.Combine(b.VodkaDir, "mods", "a.asi"), "mon mod");
    }

    // Refus retenu, meme apres un redemarrage ; le lien permet de changer d'avis ; serveur injoignable : VODKA s'ouvre quand meme.
    static void R1(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        AddMods(b);
        Launched(b, "accueil");
        b.Check("pas de lien avant la première question", !b.Has("VodkaReplace"));
        b.Answer = "Garder la mienne";
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("garder son VODKA");
        b.Check("une question posée", b.Asked == 1, b.Asked + ""); b.Check("refus retenu", b.CfgIs("IgnoredVodka", "v" + File.ReadAllText(Path.Combine(Bench.Bin, "vodka-version.txt")).Trim()));
        b.QuitFake(f); b.Expect("accueil", "VODKA fermé"); b.CloseApp();

        Launched(b, "accueil");
        b.Click("VodkaCard"); f = b.ExpectEmbedded("ouverture suivante");
        b.Check("la question n'est pas reposée", b.Asked == 1, b.Asked + "");
        b.QuitFake(f); b.Expect("accueil", "VODKA fermé");

        b.Check("lien pour changer d'avis", b.Until(() => b.Has("VodkaReplace")));
        b.Answer = "Remplacer"; b.Click("VodkaReplace");
        b.Check("serveur injoignable : message", b.Until(() => b.TextOf("MenuNote").Contains("n'a pas été remplacé")), b.TextOf("MenuNote"));
        b.Note(b.TextOf("MenuNote").Replace("\n", " / "));
        b.Check("échec : VODKA intact", !File.Exists(Mark(b)) && File.Exists(Path.Combine(b.VodkaDir, "vodka-launcher.exe")));
        b.Click("VodkaCard"); b.ExpectEmbedded("ouverture après l'échec");
        b.Check("pas de nouvelle question après l'échec", b.Asked == 2, b.Asked + "");
        b.CloseApp();
    }

    // Remplacement accepte, avec un vrai telechargement local.
    static void R2(Bench b)
    {
        if (Bench.Mock) { b.SkipIt("non imité par -Mock"); return; }
        AddMods(b);
        var changelog = File.ReadAllText(Path.Combine(b.VodkaDir, "CHANGELOG.md"));
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] data) { using var s = z.CreateEntry(name).Open(); s.Write(data, 0, data.Length); }
            Add("vodka.exe", File.ReadAllBytes(Path.Combine(Bench.Bin, "idle.exe")));
            Add("vodka-launcher.exe", File.ReadAllBytes(Path.Combine(Bench.Bin, "vodka-launcher.exe")).Concat(new byte[16]).ToArray()); // meme programme, contenu different
            Add("CHANGELOG.md", Encoding.UTF8.GetBytes(changelog)); Add("MODIFICATIONS.md", Encoding.UTF8.GetBytes("copie de Scarlett"));
        }
        var zip = m.ToArray();
        using var sha = System.Security.Cryptography.SHA256.Create();
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); server.Start();
        new Thread(() =>
        {
            try
            {
                using var c = server.AcceptTcpClient(); var s = c.GetStream(); s.Read(new byte[8192], 0, 8192);
                var h = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {zip.Length}\r\nConnection: close\r\n\r\n"); s.Write(h, 0, h.Length); s.Write(zip, 0, zip.Length);
            }
            catch (System.Net.Sockets.SocketException) { }
        }) { IsBackground = true }.Start();
        b.ZipPlan = $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/v.zip|{BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant()}|{zip.Length}";
        Launched(b, "accueil");
        b.Answer = "Remplacer";
        b.Click("VodkaCard"); var f = b.ExpectEmbedded("remplacer puis ouvrir", 30000);
        server.Stop();
        b.Check("copie de Scarlett en place", File.Exists(Mark(b)) && new FileInfo(Path.Combine(b.VodkaDir, "vodka-launcher.exe")).Length == new FileInfo(Path.Combine(Bench.Bin, "vodka-launcher.exe")).Length + 16);
        b.Check("mod gardé", File.ReadAllText(Path.Combine(b.VodkaDir, "mods", "a.asi")) == "mon mod");
        b.QuitFake(f); b.Expect("accueil", "VODKA fermé");
        b.Check("plus rien à proposer", !b.Has("VodkaReplace"));
        b.Click("VodkaCard"); b.ExpectEmbedded("ouverture suivante"); b.Check("une seule question en tout", b.Asked == 1, b.Asked + "");
        b.CloseApp();
    }

    static Dictionary<string, object> S(string k, object v) => new() { [k] = v };

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Bench.Bin = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); Bench.Root = Path.GetDirectoryName(Bench.Bin);
        Bench.Mock = args.Contains("--mock"); var only = args.Where(a => a != "--mock").ToList();
        Bench.LauncherSource = Path.Combine(Bench.Bin, Bench.Mock ? "Mock Launcher.exe" : "Scarlett Launcher.exe");
        if (!File.Exists(Bench.LauncherSource)) { Console.WriteLine("Exe absent : lance run-tests.ps1 (sans -NoBuild)"); return 2; }
        // Garde-fou : un exe sans le code TEST toucherait au vrai VODKA et s'ouvrirait a l'ecran. Jamais lance.
        var bytes = File.ReadAllBytes(Bench.LauncherSource); // chaines .NET : UTF-16, a une position paire ou impaire
        if (!Encoding.Unicode.GetString(bytes).Contains("SCARLETT_TEST_HOME") && !Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1).Contains("SCARLETT_TEST_HOME"))
        { Console.WriteLine("REFUS : cet exe ne contient pas SCARLETT_TEST_HOME (code #if TEST absent). Rien n'a été lancé."); return 3; }

        var old = new Dictionary<string, object>(Old) { ["CleInconnue"] = "x", ["Playtime"] = new Dictionary<string, object> { ["ancienne-version"] = 42 } };
        var all = new List<(string id, Func<Bench> make, Action<Bench> run)>
        {
            ("A", () => new Bench("A", false, false), A), ("B", () => new Bench("B", true, false), B),
            ("C", () => new Bench("C", false, true), C), ("C2", () => new Bench("C2", false, true), C2), ("C3", () => new Bench("C3", false, true), C3),
            ("M1", () => new Bench("M1", false, true), M1), ("M2", () => new Bench("M2", false, true), M2),
            ("D", () => new Bench("D", true, true, old), D), ("D2", () => new Bench("D2", true, true), D2), ("D3", () => new Bench("D3", true, true, S("SaveFollows", false)), D3),
            ("D4", () => new Bench("D4", true, true), D4), ("D5", () => new Bench("D5", true, true), D5), ("BUG1", () => new Bench("BUG1", true, true), BUG1),
            ("E1", () => new Bench("E1", true, true, S("Engine", "larp")), E1), ("E2", () => new Bench("E2", true, true, S("Engine", "vodka")), E2),
            ("E3", () => new Bench("E3", true, true, S("Engine", "larp")), E3), ("E4", () => new Bench("E4", true, true, S("Engine", "vodka")), E4),
            ("E5", () => new Bench("E5", true, true, S("Engine", "larp")), E5), ("E6", () => new Bench("E6", true, true), E6), ("E7", () => new Bench("E7", true, true), E7),
            ("F", () => new Bench("F", false, true), F), ("F2", () => new Bench("F2", false, true), F2), ("G", () => new Bench("G", true, true), G),
            ("G2", () => new Bench("G2", true, true), G2), ("H1", () => new Bench("H1", true, false, S("Engine", "vodka")), H1), ("H2", () => new Bench("H2", false, true), H2), ("H3", () => new Bench("H3", false, true), H3),
            ("R1", () => new Bench("R1", false, true), R1), ("R2", () => new Bench("R2", false, true), R2),
        };
        var chosen = all.Where(s => only.Count == 0 || only.Any(o => s.id.StartsWith(o, StringComparison.OrdinalIgnoreCase))).ToList();
        if (chosen.Count == 0) { Console.WriteLine("Scénario inconnu. Disponibles : " + string.Join(" ", all.Select(s => s.id))); return 2; }
        // Un seul banc a la fois par dossier : le suivant efface runs.
        using var one = new Mutex(true, "Scarlett-Tests-" + Bench.Root.ToLowerInvariant().Replace('\\', '_').Replace(':', '_'), out bool first);
        if (!first) { Console.WriteLine("Ce banc tourne déjà : attends la fin."); return 2; }
        try { if (Directory.Exists(Path.Combine(Bench.Root, "runs"))) Directory.Delete(Path.Combine(Bench.Root, "runs"), true); } catch { }

        // Temoins (lecture seule) : le vrai raccourci et les vraies applis de l'utilisateur.
        var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Scarlett Launcher.lnk");
        string LnkState() => File.Exists(lnk) ? File.GetLastWriteTimeUtc(lnk).Ticks + "/" + BitConverter.ToString(File.ReadAllBytes(lnk)) : "absent";
        var before = LnkState();
        var real = new[] { "Scarlett Launcher", "vodka-launcher" }.SelectMany(Process.GetProcessesByName).ToDictionary(p => p.Id, p => Native.PathOf(p.Id));
        int code = 0;
        foreach (var s in chosen)
        {
            Console.WriteLine("\n== " + s.id);
            var b = s.make();
            try { s.run(b); }
            catch (Stop e) { b.Check("scénario terminé", false, "interrompu à : " + e.Message); }
            catch (Abort e) { Console.WriteLine("  ARRET : " + e.Message); Bench.Fail++; code = 4; }
            catch (Exception e) { b.Check("scénario sans erreur du testeur", false, e.GetType().Name + " : " + e.Message + " " + e.StackTrace); }
            finally
            {
                var crash = Path.Combine(b.Dir, "crash.log"); if (File.Exists(crash)) b.Check("pas de crash.log", false, File.ReadAllText(crash));
                b.Dispose();
            }
            if (code == 4) break;
        }
        Console.WriteLine();
        if (LnkState() != before) { Console.WriteLine("FAIL le raccourci du Bureau de l'utilisateur a changé"); Bench.Fail++; }
        foreach (var p in real) if (!Bench.Alive(p.Key)) Console.WriteLine($"NOTE programme hors du banc fermé pendant les tests : {p.Value} (PID {p.Key})");
        Console.WriteLine($"{Bench.Pass} PASS, {Bench.Fail} FAIL, {Bench.Skip} SKIP   (dossiers des scénarios : {Path.Combine(Bench.Root, "runs")})");
        return code != 0 ? code : Bench.Fail > 0 ? 1 : 0;
    }
}

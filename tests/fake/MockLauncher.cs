// Imitation minimale du comportement attendu : sert uniquement a verifier le testeur (run-tests.ps1 -Mock).
// Utilise le vrai EngineHost.cs. N'utilise que les dossiers sous SCARLETT_TEST_HOME.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

sealed class Mock : Window
{
    static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory, TestHome = Environment.GetEnvironmentVariable("SCARLETT_TEST_HOME");
    readonly string json = Path.Combine(Dir, "launcher.json");
    readonly Dictionary<string, object> cfg;
    readonly Dictionary<string, FrameworkElement> pages = new();
    readonly StackPanel nav = new() { Orientation = Orientation.Horizontal }, footer = new();
    readonly TextBlock note = new() { Name = "MenuNote" };
    readonly Border vodkaPage = new();
    CheckBox remember;
    string setOrigin = "home", jrnOrigin = "home", page = "home";
    ScarlettLauncher.EngineHost host; Process proc; bool opening;

    string VDir => Path.Combine(TestHome, "Local", "VODKA");
    string LarpDir => Directory.Exists(Path.Combine(Dir, "larp")) ? Directory.GetDirectories(Path.Combine(Dir, "larp")).FirstOrDefault() : null;
    string VSaves => Path.Combine(TestHome, "Roaming", "app.skuza.vodka", "data", "7952987A", "saves");
    string LSaves => Path.Combine(LarpDir, "data", "7952987A", "saves");
    string Get(string k) => cfg.TryGetValue(k, out var v) ? v as string ?? "" : "";
    void Put(string k, object v) { cfg[k] = v; File.WriteAllText(json, new JavaScriptSerializer().Serialize(cfg)); }
    static bool Running(string name, string under) => Process.GetProcessesByName(name).Any(p => { try { return p.MainModule.FileName.StartsWith(under, StringComparison.OrdinalIgnoreCase); } catch { return false; } });

    static Button B(string id, string text, Action a) { var b = new Button { Name = id ?? "", Content = text }; b.Click += (s, e) => a(); return b; }
    StackPanel P(string name, params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) p.Children.Add(x); pages[name] = p; return p; }

    Mock()
    {
        Title = "Scarlett Launcher"; Width = 900; Height = 880; Left = -6000; Top = 50; ShowActivated = false; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual;
        cfg = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(json));
        remember = new CheckBox { Name = "RememberChk", Content = "Retenir", IsChecked = Get("Engine") is "larp" or "vodka" };
        remember.Unchecked += (s, e) => Put("Engine", "ask");
        var follow = new CheckBox { Name = "FollowChk", Content = "Copier", IsChecked = (bool)cfg["SaveFollows"] };
        follow.Checked += (s, e) => Put("SaveFollows", true); follow.Unchecked += (s, e) => Put("SaveFollows", false);
        nav.Children.Add(B("EngineBack", "Retour", () => Go("home"))); nav.Children.Add(B("EngineSeparate", "Separer", () => { Release(); Go("home"); }));
        P("home", B("LarpCard", "larp", () => { Put("Engine", remember.IsChecked == true ? "larp" : "ask"); Go(LarpDir == null ? "setup" : "larp"); }), B("VodkaCard", "VODKA", () => { _ = OpenVodka(); }), remember, follow, note);
        var play = B("PlayBtn", "▶  Jouer", () => { if (Get("LastEngine") == "vodka") Carry(VSaves, LSaves); Put("LastEngine", "larp"); });
        P("larp", B("LarpBack", "Retour", () => Go("home")), play, B("VerBtn", "version", () => { }), B("UpdPill", "a jour", () => Go("upd")), new TextBlock { Name = "Status", Text = "Prêt" });
        P("setup", B("SetupBack", "Retour", () => Go("home")));
        P("upd", B("UpdBack", "Retour", () => Go("larp")), B("UpdInstall", "Installer", () => { }));
        P("jrn", B("JrnBack", "Retour", () => Go(jrnOrigin)));
        var body = new StackPanel(); var tabs = new WrapPanel();
        foreach (var t in new[] { "Scarlett", "Graphismes", "Touches", "Installation", "Dépannage" })
        {
            var rb = new RadioButton { Content = t, GroupName = "tab" };
            rb.Checked += (s, e) => { body.Children.Clear(); if (t == "Dépannage") body.Children.Add(B(null, "Ouvrir le journal", () => { jrnOrigin = "set"; Go("jrn"); })); };
            tabs.Children.Add(rb);
        }
        P("set", B("SetBack", "Retour", () => Go(setOrigin)), tabs, body);
        pages["vodka"] = vodkaPage;
        footer.Children.Add(B("LogsBtn", "Journal", () => { jrnOrigin = page; Go("jrn"); })); footer.Children.Add(B("SelfBtn", "v0", () => { })); footer.Children.Add(B("SetBtn", "Réglages", () => { setOrigin = page; Go("set"); }));
        var dock = new DockPanel(); DockPanel.SetDock(nav, Dock.Top); DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(nav); dock.Children.Add(footer);
        var g = new Grid(); foreach (var p in pages.Values) g.Children.Add(p); dock.Children.Add(g); Content = dock;
        Closing += (s, e) => Release();
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        tick.Tick += (s, e) => { if (host != null && !host.Attached && !opening) { var v = page == "vodka"; Release(); if (v) Go("home"); } };
        tick.Start();
        bool shift = Environment.GetEnvironmentVariable("SCARLETT_TEST_SHIFT") == "1";
        Go(!shift && Get("Engine") == "larp" && LarpDir != null ? "larp" : "home");
        Loaded += async (s, e) => { if (!shift && Get("Engine") == "vodka") await OpenVodka(); };
    }
    void Go(string p)
    {
        page = p;
        foreach (var kv in pages) kv.Value.Visibility = kv.Key == p ? Visibility.Visible : Visibility.Collapsed;
        nav.Visibility = p == "vodka" ? Visibility.Visible : Visibility.Collapsed;
        footer.Visibility = p is "home" or "larp" ? Visibility.Visible : Visibility.Collapsed;
    }
    void Release() { if (host == null) return; host.Detach(); vodkaPage.Child = null; host.Dispose(); host = null; }
    void Carry(string from, string to)
    {
        string[] All(string d) => Directory.Exists(d) ? Directory.GetFiles(d, "*", SearchOption.AllDirectories) : new string[0];
        DateTime New(string d) => All(d).Select(File.GetLastWriteTime).DefaultIfEmpty().Max();
        if (!(bool)cfg["SaveFollows"] || New(from) <= New(to)) return;
        var data = All(from).ToDictionary(f => f.Substring(from.Length + 1), File.ReadAllBytes); // lire d'abord : un echec ne change rien
        if (Directory.Exists(to)) { var b = Path.Combine(Dir, "sauvegardes-avant-copie", "saves-" + DateTime.Now.Ticks); Directory.CreateDirectory(Path.GetDirectoryName(b)); Directory.Move(to, b); }
        foreach (var kv in data) { var f = Path.Combine(to, kv.Key); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, kv.Value); File.SetLastWriteTime(f, File.GetLastWriteTime(Path.Combine(from, kv.Key))); }
    }
    async Task OpenVodka()
    {
        if (opening) return;
        if (Running("larp", Dir)) { note.Text = "Le jeu tourne déjà avec larp : ferme-le."; return; }
        if (!File.Exists(Path.Combine(VDir, "vodka-launcher.exe"))) return;
        Put("Engine", remember.IsChecked == true ? "vodka" : "ask");
        if (host?.Attached == true) { Go("vodka"); return; }
        opening = true;
        try
        {
            if (Running("vodka", VDir)) { note.Text = "Le jeu tourne déjà avec VODKA."; return; }
            if (LarpDir != null && Get("LastEngine") != "vodka") Carry(LSaves, VSaves);
            Put("LastEngine", "vodka");
            if (proc == null || proc.HasExited) proc = Process.Start(Path.Combine(VDir, "vodka-launcher.exe"));
            for (int i = 0; i < 50 && !proc.HasExited; i++)
            {
                var h = ScarlettLauncher.EngineHost.FindWindow(proc.Id, "Tauri Window");
                if (h == IntPtr.Zero) { await Task.Delay(100); continue; }
                host = new ScarlettLauncher.EngineHost(); vodkaPage.Child = host; Go("vodka"); UpdateLayout();
                if (!host.Attach(h, proc.Id)) { Release(); Go("home"); note.Text = "Attach refuse"; }
                return;
            }
        }
        catch (IOException e) { note.Text = e.Message; }
        finally { opening = false; }
    }
    [STAThread] static void Main() { if (string.IsNullOrEmpty(TestHome)) return; new Application().Run(new Mock()); }
}

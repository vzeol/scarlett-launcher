// Tests sans l'interface de Scarlett : regles de navigation (NavigationTests.cs), installation de VODKA et de sa fenetre integree. Aucun vrai VODKA : faux fichiers dans un dossier
// temporaire, et une fausse fenetre (transparente, hors ecran) dans un deuxieme processus.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ScarlettLauncher;

static class VodkaTests
{
    static int failed;
    public static void Check(string what, bool ok, string detail = "")
    {
        if (!ok) failed++;
        Console.WriteLine((ok ? "OK      " : "ECHEC   ") + what + (ok || detail == "" ? "" : "  [" + detail + "]"));
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--fenetre") { FakeWindow.Run(args.Length > 1 ? args[1] : FakeWindow.Tauri); return 0; }
        if (args.Length > 0 && args[0] == "--plante") { WindowTests.CrashHost(int.Parse(args[1]), args[2] == "oui"); return 0; }
        if (HiddenDesktop.Rerun(args) is int done) return done;
        NavigationTests.Run();
        var root = Path.Combine(Path.GetTempPath(), "scarlett-tests-" + Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try { new FileTests(root).Run(); WingVinTests.Run(root); SuspectTests.Run(root); SavesTests.Run(root); StartSettingsTests.Run(root); } finally { Directory.Delete(root, true); }
        WindowTests.Run();
        Console.WriteLine(failed == 0 ? "Tout est bon." : failed + " echec(s).");
        return failed;
    }

    sealed class Quiet : IProgress<(int, string)> { public void Report((int, string) v) { } }

    sealed class FileTests
    {
        readonly string root;
        int n;
        public FileTests(string root) { this.root = root; }

        static readonly Dictionary<string, string> New = new()
        {
            ["vodka.exe"] = "jeu 0.9.2", ["vodka-launcher.exe"] = "launcher 0.9.2", ["CHANGELOG.md"] = "# Changelog\n\n## 0.9.2 - derniere",
            [@"shader-replace\a.dxil"] = "shader neuf", ["README.md"] = "neuf", ["MODIFICATIONS.md"] = "copie de Scarlett",
        };
        static readonly Dictionary<string, string> Old = new()
        {
            ["vodka.exe"] = "jeu 0.9.1", ["vodka-launcher.exe"] = "launcher 0.9.1", ["CHANGELOG.md"] = "# Changelog\n\n## 0.9.1 - avant",
            ["README.md"] = "ancien", [@"mods\a.asi"] = "mon mod", ["SDL3.dll"] = "ajoute",
        };

        string Folder(Dictionary<string, string> files)
        {
            var d = Path.Combine(root, "cas" + ++n, "VODKA");
            Directory.CreateDirectory(Path.GetDirectoryName(d));
            if (files != null) foreach (var f in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(d, f.Key)));
                File.WriteAllText(Path.Combine(d, f.Key), f.Value);
            }
            return d;
        }
        static bool Same(string d, Dictionary<string, string> want) => Directory.Exists(d)
            && Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length == want.Count
            && want.All(f => File.Exists(Path.Combine(d, f.Key)) && File.ReadAllText(Path.Combine(d, f.Key)) == f.Value);
        static string[] Beside(string d, string mark) => Directory.GetDirectories(Path.GetDirectoryName(d), "VODKA." + mark + "*");
        static Dictionary<string, string> Merged(Dictionary<string, string> below, Dictionary<string, string> above)
        { var r = new Dictionary<string, string>(below); foreach (var f in above) r[f.Key] = f.Value; return r; }

        static byte[] Zip()
        {
            var m = new MemoryStream();
            using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
                foreach (var f in New) using (var w = new StreamWriter(z.CreateEntry(f.Key.Replace('\\', '/')).Open())) w.Write(f.Value);
            return m.ToArray();
        }
        static Vodka.InstallPlan Plan(byte[] zip)
        {
            using var sha = SHA256.Create();
            return new Vodka.InstallPlan { Size = zip.Length, Sha256 = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant(), InUse = () => false, Wait = TimeSpan.FromSeconds(1) };
        }
        static string Install(string dest, string previous, Vodka.InstallPlan plan, byte[] zip)
        {
            try { Vodka.InstallFiles(new MemoryStream(zip), dest, new Quiet(), previous, plan, CancellationToken.None); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        public void Run()
        {
            var zip = Zip();
            var d = Folder(null);
            Check("installation neuve", Install(d, null, Plan(zip), zip) == null && Same(d, New) && Beside(d, "installation-").Length == 0);

            d = Folder(Old);
            Check("0.9.1 vers 0.9.2 : programme remplace, mods et DLL gardes", Install(d, "v0.9.1", Plan(zip), zip) == null && Same(d, Merged(Old, New)));
            Check("0.9.1 vers 0.9.2 : les anciens fichiers sont gardes a cote", Beside(d, "sauvegarde-v0.9.1").Length == 1
                && File.ReadAllText(Path.Combine(Beside(d, "sauvegarde-v0.9.1")[0], "vodka.exe")) == "jeu 0.9.1");

            var broken = Merged(Old, New); broken.Remove("vodka.exe"); broken["README.md"] = "abime";
            d = Folder(broken);
            Check("dossier abime (vodka.exe manquant) : repare, mods gardes", Install(d, null, Plan(zip), zip) == null && Same(d, Merged(Old, New)));

            var bad = Plan(zip); bad.Sha256 = new string('0', 64);
            d = Folder(Old);
            Check("empreinte fausse : rien ne change", Install(d, "v0.9.1", bad, zip)?.Contains("empreinte") == true && Same(d, Old));

            var used = Plan(zip); used.InUse = () => true;
            d = Folder(Old);
            Check("VODKA ouvert : rien ne change", Install(d, "v0.9.1", used, zip)?.Contains("Ferme VODKA") == true && Same(d, Old) && Beside(d, "installation-").Length == 0);

            // Un antivirus tient un fichier au milieu de la mise a jour.
            d = Folder(Old);
            string msg;
            using (File.Open(Path.Combine(d, "vodka-launcher.exe"), FileMode.Open, FileAccess.Read, FileShare.Read)) msg = Install(d, "v0.9.1", Plan(zip), zip);
            Check("fichier verrouille : tout revient en 0.9.1", msg?.Contains("remis en place") == true && Same(d, Old), msg);

            // Erreur Windows 1177 : l'ancien fichier est deja deplace quand le remplacement echoue.
            var half = Plan(zip);
            half.Replace = (src, target, old) =>
            {
                if (Path.GetFileName(target) != "vodka.exe") { File.Replace(src, target, old); return; }
                File.Move(target, old);
                throw new IOException("panne simulee");
            };
            d = Folder(Old);
            msg = Install(d, "v0.9.1", half, zip);
            Check("remplacement a moitie fait : vodka.exe revient", Same(d, Old), msg);
            Check("l'erreur d'origine est affichee", msg?.Contains("panne simulee") == true, msg);

            // Un fichier impossible a remettre n'empeche pas de remettre les autres, et on dit ou est l'original.
            FileStream hold = null;
            var stuck = Plan(zip);
            int done = 0;
            stuck.Replace = (src, target, old) =>
            {
                if (done == 2) throw new IOException("panne simulee");
                File.Replace(src, target, old);
                if (++done == 2) hold = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read);
            };
            d = Folder(Old);
            msg = Install(d, "v0.9.1", stuck, zip);
            var blocked = hold == null ? "" : Path.GetFileName(hold.Name);
            hold?.Dispose();
            var kept = Beside(d, "sauvegarde-").SingleOrDefault();
            Check("retour arriere partiel : les autres reviennent, l'original est garde et son dossier donne", kept != null && msg.Contains(kept) && msg.Contains(blocked)
                && Old.All(f => File.ReadAllText(Path.Combine(f.Key == blocked ? kept : d, f.Key)) == f.Value), msg);

            // La 0.9.2 officielle : seuls le launcher et la marque changent.
            var official = Merged(New, new() { ["vodka-launcher.exe"] = "launcher officiel", [@"mods\a.asi"] = "mon mod", ["SDL3.dll"] = "ajoute" });
            official.Remove("MODIFICATIONS.md");
            d = Folder(official);
            Check("0.9.2 officielle : remplacee, mods et DLL gardes", Install(d, "v0.9.2", Plan(zip), zip) == null && Same(d, Merged(official, New)));
            var saved = Beside(d, "sauvegarde-v0.9.2").SingleOrDefault();
            Check("0.9.2 officielle : seul son launcher est mis de cote", saved != null && Same(saved, new() { ["vodka-launcher.exe"] = "launcher officiel" }));

            // Coupe net (PC eteint) : la version et la marque arrivent en dernier, donc Scarlett repropose.
            var order = new List<string>();
            var noted = Plan(zip);
            noted.Replace = (src, target, old) => { order.Add(Path.GetFileName(target)); Check("la marque n'est pas encore la pendant le remplacement de " + order.Last(), !File.Exists(Path.Combine(Path.GetDirectoryName(target), "MODIFICATIONS.md"))); File.Replace(src, target, old); };
            Install(Folder(Old), "v0.9.1", noted, zip);
            Check("la version affichee change apres les programmes", order.Last() == "CHANGELOG.md" && order.Contains("vodka.exe"), string.Join(" ", order));

            RealPackages();

            // Reste d'une installation coupee.
            d = Folder(null);
            Directory.CreateDirectory(d + ".installation-reste");
            Check("le reste d'une installation coupee est retire", Install(d, null, Plan(zip), zip) == null && Beside(d, "installation-").Length == 0);

            Network(zip);

            bool? allowed = null;
            var plan = Plan(zip);
            plan.Replace = (a, b, c) => { allowed ??= Vodka.TryStopInstall(); File.Replace(a, b, c); };
            d = Folder(Old);
            Install(d, "v0.9.1", plan, zip);
            Check("fermer Scarlett pendant le remplacement : refuse, et la mise a jour se termine", allowed == false && Same(d, Merged(Old, New)));
            Check("ensuite Scarlett peut se fermer", Vodka.TryStopInstall());
        }

        // Les deux vrais ZIP, s'ils sont fournis : SCARLETT_TEST_PACKAGES = <officiel>|<copie de Scarlett>.
        void RealPackages()
        {
            var zips = (Environment.GetEnvironmentVariable("SCARLETT_TEST_PACKAGES") ?? "").Split('|');
            if (zips.Length != 2) { Console.WriteLine("(saute)  vrais ZIP de VODKA : SCARLETT_TEST_PACKAGES absent"); return; }
            var d = Folder(null);
            ZipFile.ExtractToDirectory(zips[0], d);
            var before = Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length;
            Directory.CreateDirectory(Path.Combine(d, "mods")); File.WriteAllText(Path.Combine(d, @"mods\a.asi"), "mon mod"); File.WriteAllText(Path.Combine(d, "SDL3.dll"), "ajoute");
            // Empreinte et taille : celles que Scarlett exige vraiment.
            var plan = new Vodka.InstallPlan { InUse = () => false };
            var zip = File.ReadAllBytes(zips[1]);
            var msg = Install(d, "v0.9.2", plan, zip);
            Check("vrais ZIP : taille et empreinte attendues par Scarlett, remplacement reussi", msg == null && zip.Length == plan.Size, msg + " " + zip.Length);
            using var a = ZipFile.OpenRead(zips[1]);
            Check("vrais ZIP : dossier identique a la copie de Scarlett", a.Entries.Where(e => e.Name != "").All(e =>
            {
                using var m = new MemoryStream(); using (var s = e.Open()) s.CopyTo(m);
                return m.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(d, e.FullName)));
            }));
            Check("vrais ZIP : mod et DLL ajoutes gardes", File.ReadAllText(Path.Combine(d, @"mods\a.asi")) == "mon mod" && File.ReadAllText(Path.Combine(d, "SDL3.dll")) == "ajoute"
                && Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length == before + 3);
            var saved = Beside(d, "sauvegarde-v0.9.2").Single();
            Check("vrais ZIP : seul l'ancien launcher est mis de cote", Directory.GetFiles(saved, "*", SearchOption.AllDirectories).Select(Path.GetFileName).SequenceEqual(new[] { "vodka-launcher.exe" }));
        }

        // Petit serveur local : envoie une partie du fichier, puis se tait ou coupe.
        static string Serve(byte[] body, int send, bool silent, CancellationToken stop)
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            _ = Task.Run(async () =>
            {
                using var c = await l.AcceptTcpClientAsync();
                var s = c.GetStream();
                await s.ReadAsync(new byte[8192], 0, 8192);
                var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + (silent || send == body.Length ? $"Content-Length: {body.Length}\r\n" : "") + "Connection: close\r\n\r\n");
                await s.WriteAsync(h, 0, h.Length);
                await s.WriteAsync(body, 0, send);
                if (silent) try { await Task.Delay(-1, stop); } catch (OperationCanceledException) { }
                l.Stop();
            });
            return "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port + "/v.zip";
        }

        void Network(byte[] zip)
        {
            using var stop = new CancellationTokenSource();
            string Try(string d, Vodka.InstallPlan plan, out double sec)
            {
                var t = Stopwatch.StartNew(); string msg = null;
                var run = Task.Run(() => Vodka.InstallTo(d, new Quiet(), null, plan));
                if (Task.WhenAny(run, Task.Delay(8000)).Result != run) msg = "jamais fini";
                else if (run.IsCanceled) msg = "annule";
                else if (run.IsFaulted) msg = run.Exception.InnerException.Message;
                sec = t.Elapsed.TotalSeconds;
                return msg;
            }
            var plan = Plan(zip); plan.Url = Serve(zip, zip.Length, false, stop.Token);
            var dest = Folder(null);
            var r = Try(dest, plan, out _);
            Check("telechargement complet", r == null && Same(dest, New), r);

            plan = Plan(zip); plan.Url = Serve(zip, 100, true, stop.Token);
            dest = Folder(null);
            r = Try(dest, plan, out var s);
            Check("serveur muet : message clair, sans rester bloque", r?.Contains("ne répond plus") == true && s < 4 && !Directory.Exists(dest), r + " " + s);

            plan = Plan(zip); plan.Url = Serve(zip, 100, false, stop.Token);
            r = Try(Folder(null), plan, out _);
            Check("telechargement coupe : message clair", r?.Contains("avant la fin") == true, r);

            plan = Plan(zip); plan.Wait = TimeSpan.FromSeconds(6); plan.Url = Serve(zip, 100, true, stop.Token);
            bool? stopped = null;
            _ = Task.Delay(700).ContinueWith(_ => stopped = Vodka.TryStopInstall());
            r = Try(Folder(null), plan, out s);
            Thread.Sleep(100);
            Check("fermer Scarlett pendant le telechargement : autorise, tout s'arrete", stopped == true && r == "annule" && s < 3, r + " " + s);
            stop.Cancel();
        }
    }

    // Imite la fenetre de VODKA (tao) : classe, et style entierement reecrit quand elle s'agrandit.
    static class FakeWindow
    {
        public const string Tauri = "Tauri Window";
        public const int Style = 0x00CF0000 | 0x10000000 | 0x02000000; // OVERLAPPEDWINDOW, VISIBLE, CLIPCHILDREN
        public const uint Maximize = 0x8001, Minimize = 0x8002, Move = 0x8003, Freeze = 0x8004, Edge = 0x8005, Sizes = 0x8006;
        delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Class { public uint style; public Proc proc; public int a, b; public IntPtr inst, icon, cursor, brush; public string menu, name; }
        [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref Class c);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string c, string t, int s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr z);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetMessage(out Msg m, IntPtr h, uint a, uint b);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref Msg m);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
        [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint k, byte a, uint f);
        [DllImport("user32")] static extern void PostQuitMessage(int c);
        [StructLayout(LayoutKind.Sequential)] struct Box { public int l, t, r, b; }
        static Proc keep;
        static int sizes; // changements de taille recus
        static bool edge; // bord vide autour du contenu, comme la vraie fenetre sans cadre
        public static void Run(string cls)
        {
            keep = (h, m, w, l) =>
            {
                switch (m)
                {
                    case Maximize: SetWindowLong(h, -16, Style); ShowWindow(h, 3); return IntPtr.Zero;
                    case Minimize: ShowWindow(h, 6); return IntPtr.Zero;
                    case Move: SetWindowPos(h, IntPtr.Zero, 70, 50, 0, 0, 0x15); return IntPtr.Zero;
                    case Freeze: Thread.Sleep((int)w); return IntPtr.Zero;
                    case Edge: edge = true; SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x37); return IntPtr.Zero;
                    case 0x0083 when edge && w != IntPtr.Zero: // NCCALCSIZE
                        var box = (Box)Marshal.PtrToStructure(l, typeof(Box));
                        box.l += 10; box.t += 2; box.r -= 10; box.b -= 10;
                        Marshal.StructureToPtr(box, l, false);
                        return IntPtr.Zero;
                    case Sizes: return (IntPtr)sizes;
                    case 5: sizes++; break; // WM_SIZE
                    case 2: PostQuitMessage(0); return IntPtr.Zero;
                }
                return DefWindowProc(h, m, w, l);
            };
            var c = new Class { proc = keep, name = cls };
            RegisterClass(ref c);
            var win = CreateWindowEx(0x00080000 | 0x80 | 0x08000000, cls, "faux", Style & ~0x10000000, -5000, 100, 900, 650, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            SetLayeredWindowAttributes(win, 0, 0, 2); // transparente : jamais vue, meme si Windows la ramene a l'ecran
            ShowWindow(win, 4);
            Console.WriteLine(win.ToInt64()); Console.Out.Flush();
            while (GetMessage(out var g, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref g);
        }
    }

    static class WindowTests
    {
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint k);
        [DllImport("user32")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, ref R l);
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out R r);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out R r);
        [DllImport("user32")] static extern int MapWindowPoints(IntPtr a, IntPtr b, ref R r, uint n);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct R { public int l, t, r, b; public int W => r - l; public int H => b - t; }

        static void Pump(int ms)
        {
            var f = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); f.Continue = false; };
            t.Start(); Dispatcher.PushFrame(f);
        }
        static Process Start(string args, out string line)
        {
            var p = Process.Start(new ProcessStartInfo(typeof(VodkaTests).Assembly.Location, args) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
            line = p.StandardOutput.ReadLine();
            return p;
        }
        static (Window w, Border b) Host()
        {
            var b = new Border();
            var w = new Window { Left = -6000, Top = 100, Width = 700, Height = 500, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, Content = b, WindowStartupLocation = WindowStartupLocation.Manual };
            w.Show();
            return (w, b);
        }
        static bool Filled(IntPtr h) { GetWindowRect(h, out var a); GetWindowRect(GetAncestor(h, 1), out var b); return a.l == b.l && a.t == b.t && a.W == b.W && a.H == b.H && a.W > 100; }
        static bool ContentFilled(IntPtr h)
        {
            GetClientRect(h, out var a); MapWindowPoints(h, IntPtr.Zero, ref a, 2); GetWindowRect(GetAncestor(h, 1), out var b);
            return a.l == b.l && a.t == b.t && a.r == b.r && a.b == b.b && a.W > 100;
        }
        static bool Free(IntPtr h) => IsWindow(h) && GetAncestor(h, 1) == GetDesktopWindow();

        public static void Run()
        {
            var p = Start("--fenetre", out var line);
            var h = new IntPtr(long.Parse(line));
            var (w, b) = Host();
            EngineHost host = null;
            bool Embed(IntPtr x, int pid) { host = new EngineHost(); b.Child = host; w.UpdateLayout(); return host.Attach(x, pid); }
            void Drop() { host.Detach(); b.Child = null; host.Dispose(); Pump(100); }
            try
            {
                Check("fenetre trouvee et integree", EngineHost.FindWindow(p.Id, FakeWindow.Tauri) == h && Embed(h, p.Id) && Filled(h));

                PostMessage(h, FakeWindow.Maximize, IntPtr.Zero, IntPtr.Zero); Pump(300);
                Check("VODKA s'agrandit lui-meme : toujours integre", host.Attached);
                var seen = host.Check();
                Check("VODKA s'agrandit lui-meme : signale puis remis en place", seen == EngineWindow.Maximized && host.Check() == EngineWindow.InPlace
                    && (GetWindowLong(h, -16) & 0x40000000) != 0 && (GetWindowLong(h, -16) & 0x00C00000) == 0 && Filled(h), seen.ToString());

                PostMessage(h, FakeWindow.Maximize, IntPtr.Zero, IntPtr.Zero); Pump(300);
                Drop();
                Check("fermer juste apres un agrandissement : la fenetre survit", Free(h) && !p.HasExited);

                Check("nouvelle integration", Embed(h, p.Id));
                PostMessage(h, FakeWindow.Minimize, IntPtr.Zero, IntPtr.Zero); Pump(300);
                seen = host.Check();
                Check("VODKA se reduit : signale puis remis en place", seen == EngineWindow.Minimized && host.Check() == EngineWindow.InPlace && Filled(h), seen.ToString());
                PostMessage(h, FakeWindow.Minimize, IntPtr.Zero, IntPtr.Zero); Pump(300);
                host.Restore();
                Check("reduit page cachee : revenir dessus ne reduit pas Scarlett", host.Check() == EngineWindow.InPlace && Filled(h));

                PostMessage(h, FakeWindow.Move, IntPtr.Zero, IntPtr.Zero); Pump(300);
                bool moved = !Filled(h); host.Check();
                Check("fenetre glissee : remise en place", moved && Filled(h));

                // La page de VODKA se charge apres l'integration : elle doit recevoir de vrais changements de taille ensuite.
                Drop(); Embed(h, p.Id);
                int Sizes() => (int)SendMessage(h, FakeWindow.Sizes, IntPtr.Zero, IntPtr.Zero);
                int start = Sizes(); host.RefreshLayout();
                bool early = Sizes() == start, twice = true, undone = true;
                foreach (int wait in new[] { 2300, 3000 })
                {
                    Pump(wait);
                    int n = Sizes(); host.RefreshLayout(); twice &= Sizes() == n + 1;
                    n = Sizes(); undone &= host.Check() == EngineWindow.InPlace && Sizes() == n + 1 && Filled(h);
                }
                int end = Sizes(); Pump(1000); host.RefreshLayout(); host.Check();
                Check("VODKA recoit deux changements de taille une fois charge, puis plus rien", early && twice && undone && Sizes() == end && Filled(h), $"{early} {twice} {undone} {start}->{end}");

                Drop(); Embed(h, p.Id);
                PostMessage(h, FakeWindow.Edge, IntPtr.Zero, IntPtr.Zero); Pump(300);
                bool gap = !ContentFilled(h); host.Check();
                Check("bord vide autour de VODKA : son contenu remplit quand meme la page", gap && ContentFilled(h) && host.Check() == EngineWindow.InPlace && ContentFilled(h));
                w.Width += 40; w.UpdateLayout(); Pump(100);
                Check("bord vide : toujours juste apres un redimensionnement", ContentFilled(h));

                // Ecran avec une autre echelle.
                var hw = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                uint from = GetDpiForWindow(hw), to = from == 96u ? 144u : 96u;
                GetWindowRect(hw, out var r); r.r = r.l + (int)(r.W * to / from); r.b = r.t + (int)(r.H * to / from);
                double scale = 0; w.DpiChanged += (s, e) => scale = e.NewDpi.DpiScaleX;
                SendMessage(hw, 0x02E0, new IntPtr((int)(to << 16 | to)), ref r); Pump(400);
                Check("changement d'echelle : Scarlett le suit et VODKA remplit toujours sa place", scale == to / 96.0 && ContentFilled(h), $"{from}->{to}, recu {scale}");
                r = new R { l = r.l, t = r.t, r = r.l + (int)(r.W * from / to), b = r.t + (int)(r.H * from / to) };
                SendMessage(hw, 0x02E0, new IntPtr((int)(from << 16 | from)), ref r); Pump(200);

                PostMessage(h, FakeWindow.Freeze, new IntPtr(4000), IntPtr.Zero); Pump(200);
                var t = Stopwatch.StartNew();
                seen = host.Check();
                w.Width += 60; w.UpdateLayout();
                host.Restore(); host.Detach();
                Check("VODKA fige : Scarlett ne se fige pas", seen == EngineWindow.Frozen && t.ElapsedMilliseconds < 1500, seen + " " + t.ElapsedMilliseconds + " ms");
                Check("VODKA fige : il reste integre au lieu d'etre detruit", host.Attached);
                Pump(4500);
                Check("VODKA degele : de nouveau bien place", host.Check() == EngineWindow.InPlace && ContentFilled(h));

                PostMessage(h, FakeWindow.Freeze, new IntPtr(2500), IntPtr.Zero); Pump(200);
                b.Child = null; host.Dispose(); Pump(3000);
                Check("page retiree pendant que VODKA est fige : sa fenetre n'est pas detruite", IsWindow(h));
            }
            finally { if (!p.HasExited) p.Kill(); }

            // Fenetre deja agrandie au depart.
            p = Start("--fenetre", out line); h = new IntPtr(long.Parse(line));
            try
            {
                PostMessage(h, FakeWindow.Maximize, IntPtr.Zero, IntPtr.Zero); Pump(300);
                bool ok = Embed(h, p.Id) && Filled(h);
                Drop(); Pump(200);
                GetWindowRect(h, out var big);
                Check("ouvert en grand : redevient grand une fois separe", ok && Free(h) && IsZoomed(h) && big.W > 1000, big.W + "x" + big.H);
            }
            finally { if (!p.HasExited) p.Kill(); }

            p = Start("--fenetre \"Erreur WebView\"", out line);
            try { Check("une boite d'erreur n'est pas integree", EngineHost.FindWindow(p.Id, FakeWindow.Tauri) == IntPtr.Zero); } finally { p.Kill(); }

            foreach (var release in new[] { true, false })
            {
                p = Start("--fenetre", out line); h = new IntPtr(long.Parse(line));
                try
                {
                    var other = Start($"--plante {p.Id} {(release ? "oui" : "non")}", out var embedded); other.WaitForExit(10000); Thread.Sleep(300);
                    if (release) Check("plantage de Scarlett : la fenetre de VODKA survit", embedded == "True" && Free(h), embedded);
                    else Console.WriteLine("(connu)  Scarlett tue de force : fenetre de VODKA " + (IsWindow(h) ? "gardee" : "detruite"));
                }
                finally { if (!p.HasExited) p.Kill(); }
            }
            w.Close();

            var g = new MinimizeWithGame();
            g.Minimized();
            var game = new[] { false, true, false, false, true, true, false, false, false, false, false };
            var back = game.Select(open => g.Tick(true, open)).ToArray();
            Check("jeu ferme : Scarlett revient une fois, pas entre la preparation et le jeu", back.Last() && back.Count(x => x) == 1);
            g.Minimized();
            Check("reduit sans jeu : Scarlett reste reduit", !Enumerable.Range(0, 60).Any(_ => g.Tick(true, false)));
            g.Minimized(); g.Tick(true, true); g.Tick(false, true);
            Check("rouvert a la main pendant le jeu : plus rien d'automatique", !Enumerable.Range(0, 60).Any(_ => g.Tick(true, false)));
        }

        public static void CrashHost(int pid, bool release)
        {
            var (w, b) = Host();
            var host = new EngineHost(); b.Child = host; w.UpdateLayout();
            bool ok = host.Attach(EngineHost.FindWindow(pid, FakeWindow.Tauri), pid);
            if (release) AppDomain.CurrentDomain.UnhandledException += (s, e) => { EngineHost.ReleaseOnCrash(); Process.GetCurrentProcess().Kill(); };
            Console.WriteLine(ok); Console.Out.Flush();
            Pump(200);
            if (!release) Process.GetCurrentProcess().Kill();
            throw new Exception("plantage simule");
        }
    }
}

// Fausse fenetre du launcher de VODKA (ou de WingVIn, si le programme porte ce nom) : meme classe Win32 que la vraie, meme mode DPI (FakeVodka.manifest).
// Transparente et hors ecran tant qu'elle est independante ; affiche son PID et un compteur une fois integree.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

static class FakeVodka
{
    // Messages du banc (WM_APP + n), les memes que dans runner\Tests.cs.
    const uint Click = 0x8001, Quit = 0x8002, Count = 0x8003, Maximize = 0x8005;
    const int Style = 0x00CF0000 | 0x02000000; // OVERLAPPEDWINDOW, CLIPCHILDREN
    const int Visible = 0x10000000, Child = 0x40000000;
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Class { public uint Style; public Proc Proc; public int A, B; public IntPtr Instance, Icon, Cursor, Brush; public string Menu, Name; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr H; public uint M; public IntPtr W, L; public uint T; public int X, Y; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref Class c);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string c, string t, int s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr z);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetMessage(out Msg m, IntPtr h, uint a, uint b);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref Msg m);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr h, string t);
    [DllImport("user32")] static extern bool TranslateMessage(ref Msg m);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport("user32")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint k, byte a, uint f);
    [DllImport("user32")] static extern void PostQuitMessage(int c);
    static readonly Proc Keep = WndProc; // garde en vie : Windows l'appelle
    static readonly int Pid = Process.GetCurrentProcess().Id;
    static IntPtr label;
    static int clicks;
    static string how = "";

    static void Clicked() { clicks++; Refresh(); }
    static void Refresh() { SetWindowText(label, "PID " + Pid + "  -  clics : " + clicks); }

    static IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        switch (m)
        {
            case Click: Clicked(); return (IntPtr)clicks;
            case Count: return (IntPtr)clicks;
            case Quit: DestroyWindow(h); return IntPtr.Zero;
            // Bouton Agrandir de sa propre barre de titre : la vraie reecrit alors tout son style, sans WS_CHILD.
            case Maximize: SetWindowLong(h, -16, Style | Visible); ShowWindow(h, 3); return IntPtr.Zero;
            case 0x0111: Clicked(); return IntPtr.Zero; // WM_COMMAND : le bouton Compter
            case 0x0047: SetLayeredWindowAttributes(h, 0, (byte)(GetAncestor(h, 1) == GetDesktopWindow() ? 0 : 255), 2); break; // WM_WINDOWPOSCHANGED
            case 0x0010: // WM_CLOSE : certains launchers finissent d'abord un travail (« stay »), ou se rangent a cote de l'heure (« tray »)
                if (how == "stay") return IntPtr.Zero;
                if (how == "tray") { ShowWindow(h, 0); return IntPtr.Zero; }
                break;
            case 0x0002: PostQuitMessage(0); return IntPtr.Zero;
        }
        return DefWindowProc(h, m, w, l);
    }

    static void Main()
    {
        var exe = Process.GetCurrentProcess().MainModule.FileName;
        bool wing = Path.GetFileName(exe) == "WingVIn.exe";
        var dir = Path.GetDirectoryName(exe);
        Thread.Sleep(400); // la vraie fenetre arrive aussi un peu apres le processus
        var mode = Path.Combine(dir, "fake-mode.txt");
        how = File.Exists(mode) ? File.ReadAllText(mode).Trim() : "";
        if (how == "crash") Environment.Exit(1);
        new Thread(() => { Thread.Sleep(15 * 60 * 1000); Environment.Exit(2); }) { IsBackground = true }.Start(); // filet de securite

        var c = new Class { Proc = Keep, Name = wing ? "Window Class" : "Tauri Window", Brush = (IntPtr)6 }; // fond COLOR_WINDOW
        RegisterClass(ref c);
        // LAYERED, TOOLWINDOW, NOACTIVATE : ni barre des taches ni prise du focus.
        var h = CreateWindowEx(0x00080000 | 0x80 | 0x08000000, c.Name, (wing ? "WingVIn" : "VODKA") + " (faux launcher de test)", Style, -7000, 100, 1000, 700, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        SetLayeredWindowAttributes(h, 0, 0, 2);
        label = CreateWindowEx(0, "STATIC", "", Child | Visible, 20, 20, 400, 24, h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        CreateWindowEx(0, "BUTTON", "Compter", Child | Visible, 20, 60, 160, 36, h, (IntPtr)1, IntPtr.Zero, IntPtr.Zero);
        Refresh();
        ShowWindow(h, 4); // SHOWNOACTIVATE
        File.WriteAllText(Path.Combine(dir, "fake-" + Pid + ".hwnd"), h.ToInt64().ToString());
        if (how == "slow") Thread.Sleep(3000); // PC lent : la fenetre est visible mais ne repond pas encore
        Msg g;
        while (GetMessage(out g, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref g); DispatchMessage(ref g); }
    }
}

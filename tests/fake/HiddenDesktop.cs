// Les tests ouvrent de vraies fenetres. Sur le bureau de l'utilisateur, meme hors de l'ecran, elles lui prennent le clavier. Le programme de
// test se relance donc sur un bureau Windows a part, invisible : tout ce qu'il ouvre y reste.
using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

static class HiddenDesktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        public int Size; public string Reserved, Desktop, Title; public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags; public short Show, Reserved2;
        public IntPtr Reserved3, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct Started { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(int thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetUserObjectInformation(IntPtr o, int what, StringBuilder value, int size, out int needed);
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, StringBuilder command, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string directory, ref Startup startup, out Started started);
    [DllImport("kernel32.dll")] static extern int WaitForSingleObject(IntPtr handle, int ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    // Un bureau par lancement : plusieurs bancs peuvent tourner en meme temps (chacun dans son dossier).
    const string Name = "scarlett-tests-";

    // Sur le bureau de l'utilisateur : relance ce programme a part, attend la fin et rend son code de sortie. Deja a part : null, on continue.
    public static int? Rerun(string[] args)
    {
        var here = new StringBuilder(256);
        if (GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, here, here.Capacity * 2, out _) && here.ToString().StartsWith(Name)) return null;
        var name = Name + System.Diagnostics.Process.GetCurrentProcess().Id;
        var desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero); // GENERIC_ALL
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
        var command = new StringBuilder("\"" + exe + "\"" + string.Concat(args.Select(a => " \"" + a + "\"")));
        var startup = new Startup { Desktop = "winsta0\\" + name, Flags = 0x100, Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
        startup.Size = Marshal.SizeOf(startup);
        if (!CreateProcess(exe, command, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref startup, out var run)) throw new Win32Exception();
        WaitForSingleObject(run.Process, -1);
        GetExitCodeProcess(run.Process, out int code);
        CloseHandle(run.Thread); CloseHandle(run.Process); CloseDesktop(desktop);
        return code;
    }
}

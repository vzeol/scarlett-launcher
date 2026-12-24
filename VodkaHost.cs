using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace ScarlettLauncher;

// WPF possede le conteneur. Le processus externe reste proprietaire de sa fenetre.
sealed class VodkaHost : HwndHost
{
    const int StyleIndex = -16;
    const int Child = 0x40000000, Popup = unchecked((int)0x80000000);
    const int Visible = 0x10000000, ClipChildren = 0x02000000, ClipSiblings = 0x04000000;
    const int Frame = 0x00CF0000;
    const uint ResizeFlags = 0x0004 | 0x0010 | 0x0020; // NOZORDER, NOACTIVATE, FRAMECHANGED
    IntPtr container, window;
    int originalStyle;
    Placement originalPlacement;
    uint processId;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Placement
    {
        public int Length, Flags, ShowCommand, MinX, MinY, MaxX, MaxY;
        public Rect Normal;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int exStyle, string cls, string title, int style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    delegate bool WindowCallback(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr hwnd, IntPtr parent);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int style);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        container = CreateWindowEx(0, "STATIC", "", Child | Visible | ClipChildren | ClipSiblings,
            0, 0, 1, 1, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, container);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Detach();
        DestroyWindow(hwnd.Handle);
        container = IntPtr.Zero;
    }

    bool SameWindow => window != IntPtr.Zero && GetWindowThreadProcessId(window, out var pid) != 0 && pid == processId;
    public bool Attached => SameWindow && GetParent(window) == container;
    public bool Minimized => Attached && IsIconic(window);
    public bool Maximized => Attached && IsZoomed(window);

    public static IntPtr FindWindow(int pid)
    {
        var result = IntPtr.Zero;
        var name = new StringBuilder(128);
        EnumWindows((hwnd, param) =>
        {
            if (GetWindowThreadProcessId(hwnd, out var owner) == 0 || owner != pid || !IsWindowVisible(hwnd)
                || GetParent(hwnd) != IntPtr.Zero || !GetClientRect(hwnd, out var size) || size.Right < 320 || size.Bottom < 240)
                return true;
            GetClassName(hwnd, name, name.Capacity);
            result = hwnd;
            return name.ToString() != "Tauri Window";
        }, IntPtr.Zero);
        return result;
    }

    public bool Attach(IntPtr handle, int pid)
    {
        if (container == IntPtr.Zero || handle == IntPtr.Zero || !IsWindowVisible(handle) ||
            GetWindowThreadProcessId(handle, out var owner) == 0 || owner != pid || GetParent(handle) != IntPtr.Zero)
            return false;

        // SetParent peut reinitialiser le DPI d'un autre processus si les contextes different.
        if (!AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(container), GetWindowDpiAwarenessContext(handle)))
            return false;

        originalPlacement = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
        if (!GetWindowPlacement(handle, ref originalPlacement)) return false;
        originalStyle = GetWindowLong(handle, StyleIndex);
        if (originalStyle == 0 || (originalStyle & Child) != 0) return false;
        window = handle;
        processId = owner;
        if (IsIconic(window) || IsZoomed(window)) ShowWindow(window, 9); // SW_RESTORE
        var style = (GetWindowLong(window, StyleIndex) & ~(Popup | Frame)) | Child | ClipSiblings;
        SetWindowLong(window, StyleIndex, style);
        if ((GetWindowLong(window, StyleIndex) & Child) != 0)
        {
            SetParent(window, container);
            if (Attached && Resize()) return true;
        }
        Detach();
        return false;
    }

    bool Resize()
    {
        if (!GetClientRect(container, out var bounds) || bounds.Right <= 0 || bounds.Bottom <= 0) return false;
        return SetWindowPos(window, IntPtr.Zero, 0, 0, bounds.Right, bounds.Bottom, ResizeFlags);
    }

    protected override void OnWindowPositionChanged(System.Windows.Rect bounds)
    {
        base.OnWindowPositionChanged(bounds);
        if (Attached && !IsIconic(window)) Resize();
    }

    public void Restore()
    {
        if (!Attached) return;
        ShowWindow(window, 9);
        Resize();
    }

    public void Detach()
    {
        if (SameWindow)
        {
            if (GetParent(window) == container) SetParent(window, IntPtr.Zero);
            SetWindowLong(window, StyleIndex, originalStyle);
            SetWindowPlacement(window, ref originalPlacement);
            SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, ResizeFlags | 0x0001 | 0x0002);
        }
        window = IntPtr.Zero;
    }
}

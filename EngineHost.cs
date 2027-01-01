using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace ScarlettLauncher;

// Ce que le moteur (VODKA, WingVIn, Suspect) a fait de la fenetre de son launcher depuis la derniere verification.
// Ci-dessous, « VODKA » vaut pour tous : tout a ete mis au point avec lui.
enum EngineWindow { Gone, InPlace, Minimized, Maximized, Frozen }

// WPF possede le conteneur. Le processus externe reste proprietaire de sa fenetre.
sealed class EngineHost : HwndHost
{
    const int StyleIndex = -16;
    const int Child = 0x40000000, Popup = unchecked((int)0x80000000);
    const int Visible = 0x10000000, ClipChildren = 0x02000000, ClipSiblings = 0x04000000;
    const int Frame = 0x00CF0000;
    const int StateBits = 0x01000000 | 0x20000000; // MAXIMIZE, MINIMIZE
    const uint ResizeFlags = 0x0004 | 0x0010 | 0x0020; // NOZORDER, NOACTIVATE, FRAMECHANGED
    const int MaxEdge = 32; // pixels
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
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint kind);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr result);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr hwnd, IntPtr parent);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int style);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect points, uint count);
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
        if (Attached)
        {
            // VODKA fige n'a pas pu sortir : detruire le conteneur detruirait sa fenetre. On le garde cache, a part.
            ShowWindow(container, 0);
            SetParent(container, new IntPtr(-3)); // HWND_MESSAGE
        }
        else DestroyWindow(hwnd.Handle);
        container = IntPtr.Zero;
    }

    bool SameWindow => window != IntPtr.Zero && GetWindowThreadProcessId(window, out var pid) != 0 && pid == processId;
    // GetParent renvoie zero des que VODKA reecrit son style (en s'agrandissant) alors qu'il est toujours dans le conteneur.
    bool Inside => container != IntPtr.Zero && GetAncestor(window, 1) == container; // GA_PARENT
    public bool Attached => SameWindow && Inside;

    // VODKA repond-il ? A verifier avant tout appel qui attendrait sa fenetre.
    public bool Responding
    {
        get
        {
            frozen = SameWindow && !Responds(window);
            return SameWindow && !frozen;
        }
    }
    public static bool Responds(IntPtr hwnd) => SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero, 0x0002, 250, out _) != IntPtr.Zero; // ABORTIFHUNG
    bool frozen; // derniere reponse connue : pendant un redimensionnement, on n'attend VODKA qu'une fois

    // A appeler regulierement quand la page est visible : remet la fenetre en place et dit ce que VODKA voulait faire.
    public EngineWindow Check()
    {
        if (!Attached) return EngineWindow.Gone;
        if (!Responding) return EngineWindow.Frozen;
        if (IsIconic(window)) { PutInPlace(); return EngineWindow.Minimized; }
        if (IsZoomed(window)) { PutInPlace(); return EngineWindow.Maximized; }
        if (!Aligned || (GetWindowLong(window, StyleIndex) & Child) == 0) PutInPlace();
        return EngineWindow.InPlace;
    }

    // VODKA choisit son zoom d'apres la taille de sa fenetre, au demarrage puis quand elle change. Integree avant que sa page
    // soit chargee, elle rate ce changement et ses onglets debordent. On lui en envoie donc deux autres un peu apres :
    // quelques pixels de plus en bas, hors de la page donc invisibles, que Check retire au passage suivant.
    static readonly double[] LayoutSeconds = { 2, 5 };
    const int LayoutPixels = 3;
    readonly System.Diagnostics.Stopwatch sinceAttach = new();
    int layoutsSent;
    public void RefreshLayout()
    {
        if (layoutsSent >= LayoutSeconds.Length || sinceAttach.Elapsed.TotalSeconds < LayoutSeconds[layoutsSent] || !Attached || !Responding) return;
        if (!Aligned || !Place(out var x, out var y, out var width, out var height)) return;
        layoutsSent++;
        SetWindowPos(window, IntPtr.Zero, x, y, width, height + LayoutPixels, ResizeFlags);
    }

    bool Aligned => Place(out var x, out var y, out var width, out var height) && GetWindowRect(window, out var a) && GetWindowRect(container, out var b)
        && a.Left == b.Left + x && a.Top == b.Top + y && a.Right - a.Left == width && a.Bottom - a.Top == height;

    // Place de la fenetre dans la page. VODKA garde un fin bord vide autour de son contenu, meme sans cadre : la fenetre
    // deborde d'autant (le conteneur coupe ce qui depasse), et c'est le contenu qui remplit la page.
    bool Place(out int x, out int y, out int width, out int height)
    {
        x = y = width = height = 0;
        if (!GetClientRect(container, out var page) || page.Right <= 0 || page.Bottom <= 0) return false;
        if (!GetWindowRect(window, out var outer) || !GetClientRect(window, out var inner)) return false;
        MapWindowPoints(window, IntPtr.Zero, ref inner, 2);
        int left = inner.Left - outer.Left, top = inner.Top - outer.Top, right = outer.Right - inner.Right, bottom = outer.Bottom - inner.Bottom;
        // Au-dela d'un bord normal, la mesure n'a pas de sens (fenetre en train de changer) : on ne compense rien.
        if (new[] { left, top, right, bottom }.Any(edge => edge < 0 || edge > MaxEdge)) left = top = right = bottom = 0;
        x = -left; y = -top;
        width = page.Right + left + right; height = page.Bottom + top + bottom;
        return true;
    }

    void PutInPlace()
    {
        if (IsIconic(window) || IsZoomed(window)) ShowWindow(window, 9); // SW_RESTORE
        SetWindowLong(window, StyleIndex, ChildStyle(GetWindowLong(window, StyleIndex)));
        Resize();
    }

    static int ChildStyle(int style) => (style & ~(Popup | Frame | StateBits)) | Child | ClipSiblings;

    public static IntPtr FindWindow(int pid, string windowClass)
    {
        var result = IntPtr.Zero;
        var name = new StringBuilder(128);
        EnumWindows((hwnd, param) =>
        {
            double scale = GetDpiForWindow(hwnd) / 96.0; // le logo que Suspect montre avant sa fenetre reste trop petit, meme sur un ecran a 300 %
            if (GetWindowThreadProcessId(hwnd, out var owner) == 0 || owner != pid || !IsWindowVisible(hwnd)
                || GetParent(hwnd) != IntPtr.Zero || !GetClientRect(hwnd, out var size) || size.Right < 320 * scale || size.Bottom < 240 * scale)
                return true;
            // Seulement la vraie fenetre : une boite d'erreur de VODKA reste une fenetre a part.
            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() != windowClass) return true;
            result = hwnd;
            return false;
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
        originalStyle = GetWindowLong(handle, StyleIndex) & ~StateBits; // l'etat agrandi revient avec originalPlacement
        if (originalStyle == 0 || (originalStyle & Child) != 0) return false;
        window = handle;
        processId = owner;
        if (!Responding) { window = IntPtr.Zero; return false; }
        if (IsIconic(window) || IsZoomed(window)) ShowWindow(window, 9); // SW_RESTORE
        SetWindowLong(window, StyleIndex, ChildStyle(GetWindowLong(window, StyleIndex)));
        if ((GetWindowLong(window, StyleIndex) & Child) != 0)
        {
            SetParent(window, container);
            if (Attached && Resize()) { current = this; layoutsSent = 0; sinceAttach.Restart(); return true; }
        }
        if (SameWindow && !Inside && Responding) GiveBack(); // SetParent refuse : le style a deja change
        Detach();
        return false;
    }

    bool Resize()
    {
        // Le bord peut changer avec le style : une deuxieme passe si la premiere ne tombe pas juste.
        for (int pass = 0; pass < 2; pass++)
        {
            if (!Place(out var x, out var y, out var width, out var height)
                || !SetWindowPos(window, IntPtr.Zero, x, y, width, height, ResizeFlags)) return false;
            if (Aligned) break;
        }
        return true;
    }

    protected override void OnWindowPositionChanged(System.Windows.Rect bounds)
    {
        base.OnWindowPositionChanged(bounds);
        // Deja fige : Check remettra la fenetre a la bonne taille quand VODKA repondra.
        // (SWP_ASYNCWINDOWPOS ne sert a rien ici : SetParent lie les files de messages des deux programmes.)
        if (Attached && !frozen && Responding && !IsIconic(window)) Resize();
    }

    // Avant de remontrer la page : VODKA a pu se reduire pendant qu'elle etait cachee.
    public void Restore()
    {
        if (Attached && Responding) PutInPlace();
    }

    // Scarlett redevient actif sur la page de VODKA : le clavier va a VODKA.
    public void FocusWindow()
    {
        if (Attached && Responding) SetFocus(window);
    }

    // Comme son propre bouton « fermer » : a lui de quitter, de finir ce qu'il fait ou de poser une question.
    public void AskToClose()
    {
        if (Attached) PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
    }

    // Rend sa fenetre a VODKA. Si VODKA est fige, elle reste dans Scarlett (Attached reste vrai).
    public void Detach()
    {
        if (SameWindow && Inside)
        {
            if (!Responding) return;
            SetParent(window, IntPtr.Zero);
            GiveBack();
        }
        window = IntPtr.Zero;
        if (current == this) current = null;
    }

    void GiveBack()
    {
        // Il s'est cache lui-meme (range a cote de l'heure, par exemple) : il le reste.
        bool hidden = (GetWindowLong(window, StyleIndex) & Visible) == 0;
        SetWindowLong(window, StyleIndex, hidden ? originalStyle & ~Visible : originalStyle);
        if (hidden) originalPlacement.ShowCommand = 0; // SW_HIDE
        SetWindowPlacement(window, ref originalPlacement);
        SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, ResizeFlags | 0x0001 | 0x0002);
    }

    // Plantage de Scarlett : Windows detruirait la fenetre de VODKA avec la sienne. (Rien a faire si Scarlett est tue de force.)
    static EngineHost current;
    public static void ReleaseOnCrash() => current?.Detach();
}

// VODKA se reduit au lancement du jeu : Scarlett s'est reduit avec lui, et revient quand le jeu est vraiment ferme.
// (vodka.exe s'arrete et repart entre la preparation et le jeu, d'ou les quelques secondes d'attente.)
sealed class MinimizeWithGame
{
    const int GoneTicks = 5;
    bool sawGame;
    int gone;

    public bool Following { get; private set; }
    public void Minimized() { Following = true; sawGame = false; gone = 0; }

    // Une fois par seconde. Vrai = il faut ramener Scarlett.
    public bool Tick(bool stillMinimized, bool gameOpen)
    {
        if (!Following) return false;
        if (!stillMinimized) { Following = false; return false; } // la personne l'a deja rouvert
        if (gameOpen) { sawGame = true; gone = 0; return false; }
        if (!sawGame || ++gone < GoneTicks) return false;
        Following = false;
        return true;
    }
}

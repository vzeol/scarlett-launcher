// vodka.exe, larp.exe et suspect-native.exe factices : attendent sans fenetre, puis s'arretent seuls (10 min, ou n secondes en argument).
// « enfant <programme> » : lance d'abord ce programme, comme l'assistant de Suspect quand il prepare les shaders.
static class Idle
{
    static void Main(string[] a)
    {
        int s = 600;
        if (a.Length == 2 && a[0] == "enfant") System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(a[1], "60") { UseShellExecute = false });
        else if (a.Length > 0) int.TryParse(a[0], out s);
        System.Threading.Thread.Sleep(s * 1000);
    }
}

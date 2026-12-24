// vodka.exe et larp.exe factices : attendent sans fenetre, puis s'arretent seuls (10 min, ou n secondes en argument).
static class Idle { static void Main(string[] a) { int s; System.Threading.Thread.Sleep((a.Length > 0 && int.TryParse(a[0], out s) ? s : 600) * 1000); } }

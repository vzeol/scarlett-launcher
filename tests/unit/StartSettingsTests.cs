// Reglages de depart de larp (Ops.WriteStartSettings) : ecrits une fois, pour une version qui n'en a pas encore.
using System;
using System.IO;
using System.Linq;

namespace ScarlettLauncher;

static class StartSettingsTests
{
    static void Check(string what, bool ok, string detail = "") => VodkaTests.Check("depart de larp, " + what, ok, detail);

    public static void Run(string root)
    {
        root = Path.Combine(root, "depart"); int n = 0;
        Install New()
        {
            var dir = Path.Combine(root, "larp v" + n++); Directory.CreateDirectory(Path.Combine(dir, "bin"));
            foreach (var f in new[] { "larp.exe", "launch.ps1" }) File.WriteAllText(Path.Combine(dir, "bin", f), "");
            return Install.Scan(root).Single(i => i.Dir == dir);
        }
        string Picture(Install i) => string.Join("|", File.ReadAllLines(i.SettingsIni).Where(l => l.Contains("=")).Select(l => l.Replace(" = ", "=")).OrderBy(l => l, StringComparer.Ordinal));

        var big = New();
        Check("version neuve : pas encore de reglages", !Ops.HasPicture(big) && !Ops.HasPicture(null));
        Ops.WriteStartSettings(big, "eleve", "amd");
        Check("grosse carte AMD", Picture(big) == "texture_detail=default|upscaler=fsr|upscaler_mode=quality", Picture(big));
        var small = New(); Ops.WriteStartSettings(small, "bas", "nvidia");
        Check("petite carte NVIDIA : image legere", Picture(small) == "frame_generation=off|texture_detail=2 levels down|upscaler=dlss|upscaler_mode=ultra performance", Picture(small));

        // Change dans le jeu (F10). larp garde le fichier de Scarlett tel quel, sans y mettre ses commentaires.
        Ops.WritePicture(small.SettingsIni, new() { ["upscaler_mode"] = "native", ["frame_generation"] = "2x" }); var mine = File.ReadAllText(small.SettingsIni);
        Ops.WriteStartSettings(small, "bas", "nvidia");
        Check("parties suivantes : les choix du joueur ne bougent plus", File.ReadAllText(small.SettingsIni) == mine);

        // Options que Scarlett ecrivait dans launch.ps1 jusqu'a la 1.8.1.
        void Script(string what, string before, string after, bool bom = false)
        {
            File.WriteAllText(big.LaunchPs1, before, new System.Text.UTF8Encoding(bom));
            Ops.RemoveOldOptions(big);
            var bytes = File.ReadAllBytes(big.LaunchPs1);
            Check("launch.ps1, " + what, File.ReadAllText(big.LaunchPs1) == after && (bytes.Length > 2 && bytes[0] == 0xEF) == bom, File.ReadAllText(big.LaunchPs1));
        }
        const string block = "# >>> Scarlett Launcher (ecrit par le launcher, modifier dans le launcher)\r\n$env:LARP_CONTROLS = 'pad'\r\n$env:LARP_CORES = 'title'\r\n# <<< Scarlett Launcher\r\n";
        Script("bloc retire, le reste garde", "$env:LARP_PROMPTS = 'auto'\r\n" + block + "$logs = 'é'\r\n", "$env:LARP_PROMPTS = 'auto'\r\n$logs = 'é'\r\n", bom: true);
        Script("ancien nom du bloc, fins de ligne Unix", "a\n" + block.Replace("Scarlett Launcher", "Vieux Launcher").Replace("\r\n", "\n") + "b\n", "a\nb\n");
        Script("bloc en toute fin de fichier", "a\r\n" + block.TrimEnd(), "a\r\n");
        Script("deux blocs", block + "a\r\n" + block + "b", "a\r\nb");
        Script("sans bloc : rien ne change", "$logs = 'x'\r\n# un commentaire", "$logs = 'x'\r\n# un commentaire");
        Script("bloc sans fin : on n'y touche pas", "a\r\n# >>> Scarlett Launcher\r\nsuite importante\r\n", "a\r\n# >>> Scarlett Launcher\r\nsuite importante\r\n");
    }
}

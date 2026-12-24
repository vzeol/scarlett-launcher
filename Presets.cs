using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ScarlettLauncher;

// Profil du PC pour choisir un prereglage : memoire de la carte, processeur, RAM, portable ou non.
// Lecture seule : rien n'est modifie sur le PC.
public class PcProfile
{
    public double RamGb;
    public bool Laptop;
    public int RamMts, RamRatedMts;     // vitesse reelle et vitesse prevue de la RAM (0 si inconnue)
    public string PageFileIssue;        // null si le fichier d'echange semble correct

    public static PcProfile Detect(GpuInfo gpu)
    {
        var p = new PcProfile();
        try { var m = new MemoryStatus(); if (GlobalMemoryStatusEx(m)) p.RamGb = m.Total / 1073741824.0; } catch { }
        // Type de boitier (portable, notebook, convertible...) plutot que la batterie : un onduleur USB en a une aussi.
        try
        {
            using var q = new System.Management.ManagementObjectSearcher("select ChassisTypes from Win32_SystemEnclosure");
            foreach (var o in q.Get())
                if (o["ChassisTypes"] is ushort[] types && types.Any(t => t is 8 or 9 or 10 or 14 or 31 or 32)) p.Laptop = true;
        }
        catch { }
        if (Regex.IsMatch(gpu?.Name ?? "", @"Laptop|Mobile|\d{3,4}M\b", RegexOptions.IgnoreCase)) p.Laptop = true;
        try { ReadRamSpeed(p); } catch { }
        try { p.PageFileIssue = CheckPageFile(p.RamGb); } catch { }
        return p;
    }

    // 2 = processeur a l'aise, 1 = correct, 0 = juste (larp depend beaucoup du processeur).
    public static int CpuTier(CpuInfo cpu, bool laptop)
    {
        string n = cpu?.Name ?? "";
        if (Regex.IsMatch(n, "X3D", RegexOptions.IgnoreCase)) return laptop ? 1 : 2;
        if (cpu != null && cpu.CoresDetected && cpu.Cores < 6) return 0;
        if (Regex.IsMatch(n, @"Xeon|Pentium|Celeron|Athlon|FX-", RegexOptions.IgnoreCase)) return 0;
        var amd = Regex.Match(n, @"Ryzen\s+\d+\s+(?:PRO\s+)?(\d)(\d)\d\d", RegexOptions.IgnoreCase);
        if (amd.Success)
        {
            int gen = amd.Groups[1].Value[0] - '0';
            if (gen <= 2) return 0;
            if (laptop) return 1;
            return gen >= 7 ? 2 : 1;
        }
        var intel = Regex.Match(n, @"i\d-(\d{4,5})", RegexOptions.IgnoreCase);
        if (intel.Success)
        {
            string num = intel.Groups[1].Value;
            // i7-12700K -> 12 ; i5-9600K -> 9 ; portables i5-1135G7, i7-1260P -> 11, 12.
            int gen = num.Length == 5 || num[0] == '1' ? int.Parse(num.Substring(0, 2)) : num[0] - '0';
            if (gen <= 9) return 0;
            if (laptop) return 1;
            return gen >= 13 ? 2 : 1;
        }
        if (Regex.IsMatch(n, @"Core\s*\(?TM\)?\s*Ultra|Core Ultra", RegexOptions.IgnoreCase)) return laptop ? 1 : 2;
        return 1;
    }

    // ---- Config requise (accueil). D'apres 179 releves de joueurs (Windows, en jeu, sans generation d'images) :
    // a carte egale, Zen 3 / Intel 12e : ~28 i/s ; X3D et recents : ~30. Ryzen 3000 et Intel 10e-11e : peu de releves
    // et tres disperses (10 a 30 i/s), un 3950X tient 25-36 i/s : classes au minimum. Ryzen 2000 et Intel 9e : sous le minimum.
    // A processeur egal, carte 8 Go : ~22 i/s ; 10-12 Go : ~28 ; 16 Go+ : ~30. La RAM (16 ou 32 Go) ne change
    // presque rien aux images par seconde. 0 = sous le minimum, 1 = minimum, 2 = conseille, -1 = inconnu.
    public static int CpuLevel(CpuInfo cpu)
    {
        string n = cpu?.Name ?? "";
        if (n == "" || n == "Processeur inconnu") return -1;
        if (Regex.IsMatch(n, "X3D", RegexOptions.IgnoreCase)) return 2;
        if (cpu.CoresDetected && cpu.Cores < 6) return 0;
        if (Regex.IsMatch(n, @"Xeon|Pentium|Celeron|Athlon|FX-", RegexOptions.IgnoreCase)) return 0;
        // Ryzen 3 / Core i3 : 4 coeurs le plus souvent, alors que larp en occupe deja ~5 en jeu : un cran plus bas.
        // Entre R5, R7 et R9 d'une meme generation, l'ecart est faible pour larp (vitesse par coeur proche).
        // Suffixe U / T (portables et PC basse consommation) : bien plus lents que les modeles de bureau
        // du meme nom (un Ryzen 5 5500U est meme un Zen 2) : un cran plus bas aussi.
        var amd = Regex.Match(n, @"Ryzen\s+(\d+)\s+(?:PRO\s+)?((\d)\d(\d)\d)([A-Z]*)", RegexOptions.IgnoreCase);
        if (amd.Success)
        {
            int gen = amd.Groups[3].Value[0] - '0';
            // 3000 = Zen 2 : juste mais jouable (25-36 i/s mesures sur un 3950X) ; 4000 = portables Zen 2 ;
            // 5000/6000 = Zen 3 ; 7000 et plus = Zen 4/5.
            int level = gen <= 2 ? 0 : gen <= 6 ? 1 : 2;
            // Portables 7000 : le 3e chiffre donne l'architecture (7520U = Zen 2, 7735HS = Zen 3+, 7840HS = Zen 4).
            if (gen == 7 && amd.Groups[5].Value != "" && !amd.Groups[5].Value.StartsWith("X", StringComparison.OrdinalIgnoreCase))
            {
                int arch = amd.Groups[4].Value[0] - '0';
                if (arch is 2 or 3) level = arch == 2 ? 0 : 1;
            }
            if (amd.Groups[1].Value == "3") level--;
            if (Regex.IsMatch(amd.Groups[5].Value, "^[UT]", RegexOptions.IgnoreCase)) level--;
            return Math.Max(0, level);
        }
        var intel = Regex.Match(n, @"i(\d)-(\d{4,5})([A-Z]*)", RegexOptions.IgnoreCase);
        if (intel.Success)
        {
            string num = intel.Groups[2].Value;
            int gen = num.Length == 5 || num[0] == '1' ? int.Parse(num.Substring(0, 2)) : num[0] - '0';
            int level = gen <= 9 ? 0 : gen <= 12 ? 1 : 2;
            if (intel.Groups[1].Value == "3") level--;
            if (Regex.IsMatch(intel.Groups[3].Value, "^[UT]", RegexOptions.IgnoreCase)) level--;
            return Math.Max(0, level);
        }
        if (Regex.IsMatch(n, @"Core\s*\(?TM\)?\s*Ultra|Core Ultra", RegexOptions.IgnoreCase)) return 2;
        return -1;
    }

    public static int GpuLevel(GpuInfo gpu)
    {
        double vram = Math.Round(gpu?.VramGb ?? 0);
        if (gpu == null || vram == 0) return -1;
        if (gpu.IsIntegrated == true) return 0;
        return vram < 10 ? 0 : vram < 16 ? 1 : 2;
    }

    public static int RamLevel(double ramGb) => ramGb <= 0 ? -1 : ramGb < 15 ? 0 : ramGb < 30 ? 1 : 2;

    // Prereglage conseille. Les retours de joueurs de larp (300+ PC) donnent, en mediane :
    // 16 Go en Series X ~30 i/s, 12 Go en Series S ~25, 8 Go en Series S ~22 ; un processeur juste,
    // un PC portable ou 16 Go de RAM coutent encore quelques images. Ultra n'est jamais conseille.
    public static string Recommend(GpuInfo gpu, CpuInfo cpu, PcProfile pc)
    {
        double vram = Math.Round(gpu?.VramGb ?? 0);
        int level = vram == 0 ? 1 : vram >= 16 ? 2 : vram >= 10 ? 1 : 0;
        if (level > 0 && (pc.Laptop || CpuTier(cpu, pc.Laptop) == 0 || (pc.RamGb > 0 && pc.RamGb < 20))) level--;
        return level == 2 ? "eleve" : level == 1 ? "moyen" : "bas";
    }

    public static string RecommendReason(GpuInfo gpu, CpuInfo cpu, PcProfile pc)
    {
        var parts = new List<string>();
        double vram = Math.Round(gpu?.VramGb ?? 0);
        if (vram > 0) parts.Add($"carte de {vram} Go");
        parts.Add(CpuTier(cpu, pc.Laptop) switch { 2 => "processeur à l'aise", 0 => "processeur un peu juste", _ => "processeur correct" });
        if (pc.RamGb > 0) parts.Add($"{Math.Round(pc.RamGb)} Go de RAM");
        if (pc.Laptop) parts.Add("PC portable");
        return string.Join(", ", parts);
    }

    // Budget de streaming conseille par le guide de larp pour les cartes de 6 a 12 Go (0 = ne rien changer).
    public static int PresetStreaming(string preset, GpuInfo gpu)
    {
        if (gpu == null || gpu.IsIntegrated == true || (gpu.Vendor != "amd" && gpu.Vendor != "nvidia")) return 0;
        int guide = HardwareFixes.StreamingLimit(gpu); // 2500 sur 8-12 Go, 1500 sur 6-7 Go, 0 sinon
        if (guide == 0) return 0;
        if (preset == "bas") return Math.Min(guide, Math.Round(gpu.VramGb) < 10 ? 2000 : 2500);
        if (preset == "moyen") return guide;
        return 0;
    }

    // ---- RAM : vitesse reelle et prevue (tables SMBIOS, type 17). Une RAM bien plus lente que prevu
    // veut souvent dire que le profil XMP / EXPO n'est pas active dans le BIOS.
    [DllImport("kernel32.dll")] static extern uint GetSystemFirmwareTable(uint provider, uint id, byte[] buf, uint size);

    static void ReadRamSpeed(PcProfile p)
    {
        const uint RSMB = 0x52534D42;
        uint size = GetSystemFirmwareTable(RSMB, 0, null, 0);
        if (size < 16 || size > 4 * 1024 * 1024) return;
        var buf = new byte[size];
        uint got = GetSystemFirmwareTable(RSMB, 0, buf, size);
        if (got < 16 || got > size) return;
        int i = 8, end = (int)got;
        while (i + 4 <= end)
        {
            int kind = buf[i], len = buf[i + 1];
            if (len < 4 || i + len > end) break;
            if (kind == 17 && len >= 0x22)
            {
                int memSize = BitConverter.ToUInt16(buf, i + 0x0C);
                int rated = BitConverter.ToUInt16(buf, i + 0x15);
                int conf = BitConverter.ToUInt16(buf, i + 0x20);
                if (memSize != 0 && memSize != 0xFFFF && rated >= 2400 && rated < 20000 && conf >= 1600 && conf < 20000)
                    if (p.RamMts == 0 || conf - rated < p.RamMts - p.RamRatedMts) { p.RamMts = conf; p.RamRatedMts = rated; }
            }
            int j = i + len;
            bool done = false;
            while (j + 1 < end) { if (buf[j] == 0 && buf[j + 1] == 0) { j += 2; done = true; break; } j++; }
            if (!done) break;
            i = j;
        }
    }

    // Prudent pour eviter les fausses alertes : pas sur portable (pas de XMP), seulement quand la RAM tourne
    // a une vitesse standard de base (2133/2400/2666 en DDR4, 4800 en DDR5) bien en dessous de la prevue.
    public bool RamBelowRated => !Laptop && RamMts > 0 && RamMts + 400 <= RamRatedMts
        && (RamMts == 2133 || RamMts == 2400 || RamMts == 2666 || RamMts == 4800);

    // ---- Fichier d'echange : desactive ou trop petit = arret du jeu au demarrage (guide larp, WaterTarget).
    static string CheckPageFile(double ramGb)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
        var files = k?.GetValue("PagingFiles") as string[];
        if (files == null) return null;
        var list = files.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        if (list.Count == 0) return "Le fichier d'échange de Windows est désactivé.";
        // "?:\pagefile.sys" = gere par Windows ; "C:\pagefile.sys 0 0" = taille geree par le systeme.
        long maxMb = 0;
        foreach (var f in list)
        {
            var parts = f.Trim().Split(' ');
            if (parts[0].StartsWith("?")) return null;
            if (parts.Length < 3 || (parts[1] == "0" && parts[2] == "0")) return null;
            if (long.TryParse(parts[2], out var mx)) maxMb += mx;
        }
        if (ramGb > 0 && maxMb > 0 && maxMb < 16 * 1024)
            return $"Le fichier d'échange de Windows est limité à {maxMb / 1024.0:0.#} Go.";
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
        public uint Load;
        public ulong Total, Avail, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus m);

}

public partial class MainWin
{
    PcProfile pcProfile;
    bool askOpen;
    PcProfile Pc => pcProfile ??= PcProfile.Detect(gpu);

    string Recommended => PcProfile.Recommend(gpu, cpu, Pc);

    void ChoosePreset(string id)
    {
        if (!Ops.PresetIds.Contains(id)) return;
        var v = Ops.PresetValues(id);
        cfg.SeriesS = v.s; cfg.Upscale = v.up; cfg.Textures = v.tex; cfg.Preset = id;
        cfg.PresetExtras = true;
        cfg.Save();
        if (Running) presetChangedWhileRunning = true;
        ApplyGraphicsNow();
    }

    bool presetChangedWhileRunning;

    // Reglages en plus du prereglage. Bas et Moyen : streaming plafonne et generation d'images coupee, une fois
    // (ensuite le joueur reste libre). Le plafond pose par le launcher est ajuste ou retire si on change de
    // prereglage, tant que personne d'autre n'y a touche. Jamais pendant une partie.
    void ApplyPresetExtras()
    {
        if (!cfg.PresetExtras || cur == null || Running) return;
        try
        {
            var options = Path.Combine(cur.Dir, "options.ini");
            string now = Ops.ReadFlat(options, "stream_budget");
            string key = cur.Dir + "|";
            string mine = cfg.StreamBudgetOurs != null && cfg.StreamBudgetOurs.StartsWith(key) ? cfg.StreamBudgetOurs.Substring(key.Length) : null;
            bool ours = mine != null && now == mine;
            bool light = cfg.Preset == "bas" || cfg.Preset == "moyen";
            int limit = light ? PcProfile.PresetStreaming(cfg.Preset, gpu) : 0;
            if (limit > 0 && (ours || HardwareFixes.NeedsLowerBudget(now, limit, out _)))
            {
                if (!ours) cfg.StreamBudgetBefore = string.IsNullOrEmpty(now) ? "default" : now;
                Ops.WriteFlat(options, "stream_budget", limit.ToString());
                cfg.StreamBudgetOurs = key + limit;
            }
            else if (limit == 0 && ours)
            {
                Ops.WriteFlat(options, "stream_budget", string.IsNullOrEmpty(cfg.StreamBudgetBefore) ? "default" : cfg.StreamBudgetBefore);
                cfg.StreamBudgetOurs = "";
            }
            if (light)
            {
                if (Ops.NotLaunched(cur)) { cfg.Save(); return; } // settings.ini pas encore cree : au prochain lancement
                Ops.WritePicture(cur.SettingsIni, new Dictionary<string, string> { ["frame_generation"] = "off" });
            }
            cfg.PresetExtras = false; cfg.Save();
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    // 1.5.2 : Bas et Moyen ont change. Qui avait l'ancien Bas ou Moyen passe au nouveau au lieu de tomber
    // en « Personnalisé » sans comprendre pourquoi. Ecrit tout de suite dans settings.ini ; si le jeu tourne,
    // on reessaie au prochain demarrage du launcher.
    void MigrateOldPresets()
    {
        if (cfg.DefaultsVersion >= 2) return;
        if (cfg.SeriesS && (cfg.Preset == "perso" || cfg.Preset == "bas" || cfg.Preset == "moyen"))
        {
            string id = cfg.Upscale == "performance" && cfg.Textures == "2 levels down" ? "bas"
                      : cfg.Upscale == "balanced" && cfg.Textures == "1 level down" ? "moyen" : null;
            if (id != null)
            {
                if (Running) return;
                var v = Ops.PresetValues(id);
                cfg.SeriesS = v.s; cfg.Upscale = v.up; cfg.Textures = v.tex; cfg.Preset = id;
                if (cur != null && File.Exists(cur.SettingsIni))
                    try { Ops.ApplyGraphics(cur, cfg, Vendor); } catch { return; }
            }
        }
        cfg.DefaultsVersion = 2;
    }

    // Premier lancement : prereglage choisi tout seul selon le PC.
    void AutoPresetIfNew()
    {
        if (cfg.Preset != "") return; // "" = aucun reglage connu (pas de settings.ini a lire)
        var v = Ops.PresetValues(Recommended);
        cfg.SeriesS = v.s; cfg.Upscale = v.up; cfg.Textures = v.tex; cfg.Preset = Recommended; cfg.PresetExtras = true;
    }

    void PcAdvice()
    {
        if (Pc.RamBelowRated)
            Muted($"Ta RAM tourne à {Pc.RamMts} MT/s alors qu'elle est prévue pour {Pc.RamRatedMts} MT/s. Le profil XMP ou EXPO n'est peut-être pas activé dans le BIOS : si ton BIOS le permet, l'activer peut donner quelques images par seconde, car larp dépend beaucoup du processeur et de la RAM. Le launcher ne change rien lui-même.", hardwareSuggestions, 8).TextWrapping = TextWrapping.Wrap;
        if (Pc.PageFileIssue != null)
            Muted(Pc.PageFileIssue + " Le guide de larp conseille de le laisser géré par Windows (ou d'au moins 16 Go) : sinon le jeu peut s'arrêter au démarrage. À régler dans Windows : Paramètres système avancés → Performances → Mémoire virtuelle. Le launcher ne change rien lui-même.", hardwareSuggestions, 8).TextWrapping = TextWrapping.Wrap;
    }

    // ---- Config requise sur l'accueil : minimum, conseille, et le PC de la personne en couleur.
    string ShortCpuName => Regex.Replace(cpu?.Name ?? "", @"\((R|TM)\)|^AMD\s+|^Intel\s+|\s+\d+-Core Processor|\s+with Radeon.*|\s+CPU\s*@.*|\s+Processor", "", RegexOptions.IgnoreCase).Trim();

    void BuildSpecCard()
    {
        var card = F<Border>("SpecCard");
        if (card == null) return;
        var muted = new SolidColorBrush(Color.FromRgb(0x8A, 0x83, 0x98));
        Brush Level(int l) => l switch
        {
            2 => new SolidColorBrush(Color.FromRgb(0x5B, 0xD1, 0x8A)),
            1 => new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E)),
            0 => new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
            _ => muted,
        };
        string cpuName = ShortCpuName;
        double vram = Math.Round(gpu?.VramGb ?? 0);
        string gpuName = Regex.Replace(gpu?.Name ?? "", @"^(AMD|NVIDIA|Intel\(R\))\s+|\(R\)|\(TM\)", "").Trim();
        var rows = new (string label, string min, string rec, string mine, int level)[]
        {
            ("Processeur", "Ryzen 5 3600 / Core i5-10400 (mieux : Ryzen 5 5600 / i5-12400F)", "Ryzen 5 7600 et plus, X3D / Core i5-13600 et plus",
                cpuName == "" ? "inconnu" : cpuName, PcProfile.CpuLevel(cpu)),
            ("Carte graphique", "10 à 12 Go de mémoire", "16 Go de mémoire",
                gpuName == "" ? "inconnue" : vram > 0 ? $"{gpuName} · {vram} Go" : gpuName, PcProfile.GpuLevel(gpu)),
            ("RAM", "16 Go", "32 Go", Pc.RamGb > 0 ? $"{Math.Round(Pc.RamGb)} Go" : "inconnue", PcProfile.RamLevel(Pc.RamGb)),
        };
        var g = new Grid();
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star) }) // se resserre dans une petite fenetre
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Cell(string text, int row, int col, Brush fg, bool bold = false, double size = 12)
        {
            var t = new TextBlock { Text = text, Foreground = fg, FontSize = size, Margin = new Thickness(0, 3, col < 3 ? 22 : 0, 3),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, MaxWidth = col == 0 ? 120 : col == 3 ? 220 : 175, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(t, row); Grid.SetColumn(t, col); g.Children.Add(t);
        }
        g.RowDefinitions.Add(new RowDefinition());
        Cell("Pour jouer", 0, 0, Brushes.White, true, 13);
        Cell("Minimum (~25\u00A0i/\u2060s)", 0, 1, muted, true);
        Cell("Conseillé (~30\u00A0i/\u2060s)", 0, 2, muted, true);
        Cell("Ton PC", 0, 3, muted, true);
        int worst = 2;
        for (int i = 0; i < rows.Length; i++)
        {
            var r = rows[i];
            g.RowDefinitions.Add(new RowDefinition());
            Cell(r.label, i + 1, 0, new SolidColorBrush(Color.FromRgb(0xC9, 0xC2, 0xD6)));
            Cell(r.min, i + 1, 1, muted);
            Cell(r.rec, i + 1, 2, muted);
            Cell("●  " + r.mine, i + 1, 3, Level(r.level), true);
            if (r.level >= 0) worst = Math.Min(worst, r.level);
        }
        var sp = new StackPanel { MaxWidth = 700 };
        sp.Children.Add(g);
        string verdict = worst switch
        {
            2 => "Ton PC a ce qu'il faut pour bien jouer.",
            1 => "Ton PC a le minimum : jouable, avec des baisses en ville.",
            _ => "Ce qui est en rouge est sous le minimum : le jeu risque de ramer (souvent sous 20 images par seconde).",
        };
        sp.Children.Add(new TextBlock { Text = verdict, Foreground = Level(worst), FontSize = 12, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = "Vert : conseillé  ·  jaune : minimum  ·  rouge : sous le minimum. D'après les retours de joueurs de larp : "
            + "le processeur et la mémoire de la carte graphique comptent le plus, plus de RAM aide peu.",
            Foreground = new SolidColorBrush(Color.FromRgb(0x6F, 0x68, 0x80)), FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        card.Child = sp;
    }

    // ---- Preparation des shaders : duree annoncee avant, progression pendant
    string ModeKey => cur == null ? "" : cur.Folder + "|" + (cfg.SeriesS ? "S" : "X");
    static int CompileThreads(Config c) => c.FastCompile ? Math.Max(8, Environment.ProcessorCount * 3 / 4) : 8;

    // Mesure de reference : 9 min 45 pour une preparation complete avec 24 threads (16 coeurs, carte AMD).
    (int lo, int hi) WarmupEstimate()
    {
        double sec = cfg.WarmupSec > 0 && cfg.WarmupThreads > 0 ? cfg.WarmupSec * cfg.WarmupThreads : 585.0 * 24;
        sec /= CompileThreads(cfg);
        int Round5(double m) => Math.Max(5, (int)Math.Round(m / 5) * 5);
        int lo = Round5(sec / 60 * 0.8), hi = Round5(sec / 60 * 1.6);
        return (lo, Math.Max(hi, lo + 5));
    }

    // Avant le lancement : la version et le mode choisis n'ont encore jamais ete prepares.
    string FirstWarmupNote()
    {
        if (cur == null || cfg.WarmedModes == null || cfg.WarmedModes.Contains(ModeKey)) return "";
        var (lo, hi) = WarmupEstimate();
        return $"\nPremier lancement de cette version en {(cfg.SeriesS ? "Series S" : "Series X")} : le jeu prépare ses shaders, "
             + $"environ {lo} à {hi} min sur ton PC. Il n'est pas planté, laisse-le faire : les fois suivantes, ça démarre vite.";
    }

    // Une seule fois : avant cette fonction, on ne savait pas quels modes etaient prets.
    // On considere pret le mode actuel de la version actuelle si elle a deja un cache.
    void SeedWarmedModes()
    {
        if (cfg.WarmedModes != null) return;
        cfg.WarmedModes = new List<string>();
        if (cur != null && Directory.Exists(Path.Combine(cur.Dir, "cache"))) cfg.WarmedModes.Add(ModeKey);
    }

    // Pendant le demarrage : pourcentage et temps restant d'apres le journal de larp.
    string WarmupStatus()
    {
        if (log.Left < 0 || log.Total < 2000) return "Démarrage du jeu…";
        int pct = (int)(100.0 * (log.Total - log.Left) / log.Total);
        string eta = "calcul du temps restant…";
        var spent = DateTime.Now - log.T0;
        int done = log.L0 - log.Left;
        if (spent.TotalSeconds >= 20 && done > 0)
        {
            double min = log.Left * spent.TotalSeconds / done / 60;
            eta = min < 1 ? "moins d'une minute" : $"encore environ {Math.Ceiling(min)} min";
        }
        else if (log.Left > 0 && cfg.WarmedModes != null && !cfg.WarmedModes.Contains(launchKey))
        {
            var (lo, hi) = WarmupEstimate();
            eta = $"environ {lo} à {hi} min en tout";
        }
        return $"Préparation des shaders : {pct} %  ·  {eta}  ·  le jeu n'est pas planté, laisse-le faire";
    }

    string launchKey = "";
    DateTime launchedAt;

    // Le jeu vient d'etre pret : on retient le mode, et la duree si c'etait une vraie preparation complete.
    void OnGameReady()
    {
        if (cfg.WarmedModes == null) cfg.WarmedModes = new List<string>();
        bool first = launchKey != "" && !cfg.WarmedModes.Contains(launchKey);
        if (first) cfg.WarmedModes.Add(launchKey);
        // Avec un cache pret, larp relit ses shaders en quelques secondes : seule une vraie preparation sert de mesure.
        if (first && (log.ReadyAt - launchedAt).TotalSeconds > 120)
        {
            cfg.WarmupSec = (log.ReadyAt - launchedAt).TotalSeconds;
            cfg.WarmupThreads = CompileThreads(cfg);
        }
        cfg.Save();
    }
}

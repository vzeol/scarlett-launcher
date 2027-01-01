using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ScarlettLauncher;

// Profil du PC pour choisir les reglages de depart de larp : memoire de la carte, processeur, RAM, portable ou non.
// Lecture seule : rien n'est modifie sur le PC.
public class PcProfile
{
    public double RamGb;
    public bool Laptop;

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
        return p;
    }

    // 2 = processeur a l'aise, 1 = correct, 0 = juste (larp depend beaucoup du processeur).
    public static int CpuTier(CpuInfo cpu, bool laptop)
    {
        string n = cpu?.Name ?? "";
        if (Regex.IsMatch(n, "X3D", RegexOptions.IgnoreCase)) return laptop ? 1 : 2;
        if (cpu != null && cpu.Cores is > 0 and < 6) return 0;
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

    // Depart conseille (Ops.StartSettings). Les retours de joueurs de larp (300+ PC) donnent, en mediane :
    // 16 Go en Series X ~30 i/s, 12 Go en Series S ~25, 8 Go en Series S ~22 ; un processeur juste,
    // un PC portable ou 16 Go de RAM coutent encore quelques images.
    public static string Recommend(GpuInfo gpu, CpuInfo cpu, PcProfile pc)
    {
        double vram = Math.Round(gpu?.VramGb ?? 0);
        int level = vram == 0 ? 1 : vram >= 16 ? 2 : vram >= 10 ? 1 : 0;
        if (level > 0 && (pc.Laptop || CpuTier(cpu, pc.Laptop) == 0 || (pc.RamGb > 0 && pc.RamGb < 20))) level--;
        return level == 2 ? "eleve" : level == 1 ? "moyen" : "bas";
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

    // Depart conseille pour ce PC, tant que larp n'a pas ses propres reglages. Refait seulement si le conseil change (autre carte graphique,
    // pilote installe entre-temps) : un choix Series X / S fait a la main est garde.
    void ChooseStart()
    {
        if (cfg.Preset == Recommended || cfg.Preset != "" && Ops.HasPicture(cur)) return;
        cfg.Preset = Recommended;
        if (!Ops.HasPicture(cur)) cfg.SeriesS = Ops.StartSettings(cfg.Preset).seriesS;
    }

    string ShortCpuName => Regex.Replace(cpu?.Name ?? "", @"\((R|TM)\)|^AMD\s+|^Intel\s+|\s+\d+-Core Processor|\s+with Radeon.*|\s+CPU\s*@.*|\s+Processor", "", RegexOptions.IgnoreCase).Trim();

    // ---- Preparation des shaders : duree annoncee avant, progression pendant
    string ModeKey => cur == null ? "" : cur.Folder + "|" + (cfg.SeriesS ? "S" : "X");
    // Ce que larp utilise de lui-meme, pour estimer la duree : 8 sur AMD (le compilateur du pilote plante avec plus), les trois quarts sinon.
    int CompileThreads => Vendor == "amd" ? 8 : Math.Max(8, Environment.ProcessorCount * 3 / 4);

    // Mesure de reference : 9 min 45 pour une preparation complete avec 24 threads (16 coeurs, carte AMD).
    (int lo, int hi) WarmupEstimate()
    {
        double sec = cfg.WarmupSec > 0 && cfg.WarmupThreads > 0 ? cfg.WarmupSec * cfg.WarmupThreads : 585.0 * 24;
        sec /= CompileThreads;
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
            cfg.WarmupThreads = CompileThreads;
        }
        cfg.Save();
    }
}

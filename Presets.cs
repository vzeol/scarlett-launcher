using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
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
        try { p.Laptop = GetSystemPowerStatus(out var s) && s.BatteryFlag != 128 && s.BatteryFlag != 255; } catch { }
        if (Regex.IsMatch(gpu?.Name ?? "", @"Laptop|Mobile|\d{3,4}M\b", RegexOptions.IgnoreCase)) p.Laptop = true;
        try { ReadRamSpeed(p); } catch { }
        try { p.PageFileIssue = CheckPageFile(p.RamGb); } catch { }
        return p;
    }

    // 2 = processeur a l'aise, 1 = correct, 0 = juste (larp depend beaucoup du processeur).
    public static int CpuTier(CpuInfo cpu, bool laptop)
    {
        string n = cpu?.Name ?? "";
        if (Regex.IsMatch(n, "X3D", RegexOptions.IgnoreCase)) return 2;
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
            int gen = num.Length == 5 ? int.Parse(num.Substring(0, 2)) : num[0] - '0';
            if (gen <= 9) return 0;
            if (laptop) return 1;
            return gen >= 13 ? 2 : 1;
        }
        if (Regex.IsMatch(n, @"Core\s*\(?TM\)?\s*Ultra|Core Ultra", RegexOptions.IgnoreCase)) return laptop ? 1 : 2;
        return 1;
    }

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
        double vram = Math.Round(gpu.VramGb);
        if (vram <= 0 || vram > 12) return 0;
        if (preset == "bas") return vram < 10 ? 2000 : 2500;
        if (preset == "moyen") return 2500;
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

    public bool RamBelowRated => RamMts > 0 && RamMts + 200 < RamRatedMts;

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

    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetSystemPowerStatus(out PowerStatus s);
}

public partial class MainWin
{
    PcProfile pcProfile;
    System.Windows.Controls.Button autoPresetBtn;
    PcProfile Pc => pcProfile ??= PcProfile.Detect(gpu);

    string Recommended => PcProfile.Recommend(gpu, cpu, Pc);

    void ChoosePreset(string id)
    {
        if (!Ops.PresetIds.Contains(id)) return;
        var v = Ops.PresetValues(id);
        cfg.SeriesS = v.s; cfg.Upscale = v.up; cfg.Textures = v.tex; cfg.Preset = id;
        cfg.PresetExtras = true;
        cfg.Save();
        ApplyGraphicsNow();
    }

    // Reglages en plus du prereglage (Bas et Moyen) : streaming plafonne et generation d'images coupee.
    // Appliques une fois au choix du prereglage ; ensuite le joueur reste libre de les changer.
    void ApplyPresetExtras()
    {
        if (!cfg.PresetExtras || cur == null) return;
        if (cfg.Preset != "bas" && cfg.Preset != "moyen") { cfg.PresetExtras = false; cfg.Save(); return; }
        try
        {
            int limit = PcProfile.PresetStreaming(cfg.Preset, gpu);
            var options = Path.Combine(cur.Dir, "options.ini");
            if (limit > 0 && HardwareFixes.NeedsLowerBudget(Ops.ReadFlat(options, "stream_budget"), limit, out _))
                Ops.WriteFlat(options, "stream_budget", limit.ToString());
            if (Running || Ops.NotLaunched(cur)) return; // reessaye au prochain lancement
            Ops.WritePicture(cur.SettingsIni, new Dictionary<string, string> { ["frame_generation"] = "off" });
            cfg.PresetExtras = false; cfg.Save();
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    // Premier lancement : prereglage choisi tout seul selon le PC.
    void AutoPresetIfNew()
    {
        if (!cfg.IsNew || Ops.PresetIds.Contains(cfg.Preset)) return;
        var v = Ops.PresetValues(Recommended);
        cfg.SeriesS = v.s; cfg.Upscale = v.up; cfg.Textures = v.tex; cfg.Preset = Recommended; cfg.PresetExtras = true;
    }

    void PcAdvice()
    {
        if (Pc.RamBelowRated)
            Muted($"Ta RAM tourne à {Pc.RamMts} MT/s alors qu'elle est prévue pour {Pc.RamRatedMts} MT/s. Le profil XMP ou EXPO n'est sans doute pas activé dans le BIOS : larp dépend beaucoup du processeur et de la RAM, l'activer donne souvent plusieurs images par seconde. Le launcher ne change rien lui-même.", hardwareSuggestions, 8).TextWrapping = TextWrapping.Wrap;
        if (Pc.PageFileIssue != null)
            Muted(Pc.PageFileIssue + " Le guide de larp conseille de le laisser géré par Windows (ou au moins deux fois ta RAM) : sinon le jeu peut s'arrêter au démarrage. À régler dans Windows : Paramètres système avancés → Performances → Mémoire virtuelle. Le launcher ne change rien lui-même.", hardwareSuggestions, 8).TextWrapping = TextWrapping.Wrap;
    }
}

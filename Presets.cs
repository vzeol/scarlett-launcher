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
}

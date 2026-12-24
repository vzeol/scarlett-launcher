// Logique du launcher : config, carte graphique, installations larp, mises a jour, reglages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Scarlett Launcher")]
[assembly: System.Reflection.AssemblyProduct("Scarlett Launcher")]
[assembly: System.Reflection.AssemblyVersion(ScarlettLauncher.SelfUpdate.VersionText)]
[assembly: System.Reflection.AssemblyFileVersion(ScarlettLauncher.SelfUpdate.VersionText)]
// Sans cette ligne, WPF ne suit pas le changement d'echelle entre deux ecrans (csc ne la met pas tout seul).
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace ScarlettLauncher;

// Mise a jour du launcher lui-meme depuis les releases de son depot.
public static class SelfUpdate
{
    // A changer a chaque release (tag GitHub "v" + cette valeur).
    public const string VersionText = "1.8.1";
    public const string Repo = "vzeol/scarlett-launcher";

    public static Version Current => typeof(SelfUpdate).Assembly.GetName().Version;
    public static string ExePath => Process.GetCurrentProcess().MainModule.FileName;
    static string OldPath => Path.Combine(Path.GetDirectoryName(ExePath), Path.GetFileNameWithoutExtension(ExePath) + ".old.exe");

    public class Info { public Version Version; public string Tag = "", Url = "", Sha256 = "", Notes = ""; public long Size; }

    public static async Task<Info> Check()
    {
        using var http = Release.Http();
        http.Timeout = TimeSpan.FromSeconds(10); // verification seulement : l'ouverture de VODKA au demarrage l'attend
        var json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        var tag = r["tag_name"] as string ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var v)) return null;
        var asset = (r["assets"] as System.Collections.ArrayList)?.Cast<Dictionary<string, object>>()
            .FirstOrDefault(a => (a["name"] as string ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (asset == null) return null;
        return new Info
        {
            Version = v, Tag = tag,
            Url = asset["browser_download_url"] as string,
            Size = Convert.ToInt64(asset["size"]),
            Sha256 = ((asset.ContainsKey("digest") ? asset["digest"] as string : null) ?? "").Replace("sha256:", "").ToLowerInvariant(),
            Notes = r["body"] as string ?? "",
        };
    }

    public static bool IsNewer(Info i) => i != null && Normalize(i.Version) > Normalize(Current);
    static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    // Windows laisse renommer un exe en cours : l'ancien devient .old.exe, le nouveau prend sa place, puis on le relance.
    public static async Task DownloadAndSwap(Info i)
    {
        var exe = ExePath;
        var tmp = exe + ".new";
        using (var http = Release.Http())
        {
            var bytes = await http.GetByteArrayAsync(i.Url);
            if (i.Sha256 != "")
            {
                using var sha = SHA256.Create();
                var got = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                if (got != i.Sha256) throw new Exception("L'empreinte du nouveau launcher ne correspond pas à celle publiée : mise à jour annulée.");
            }
            File.WriteAllBytes(tmp, bytes);
        }
        // L'ancien .old.exe peut etre bloque (une ancienne fenetre encore ouverte, un antivirus) :
        // on prend alors un nom libre au lieu d'abandonner ; CleanupOld fera le menage plus tard.
        var old = OldPath;
        if (File.Exists(old))
        {
            try { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); }
            catch { old = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + ".old-" + DateTime.Now.Ticks + ".exe"); }
        }
        File.Move(exe, old);
        try { File.Move(tmp, exe); }
        catch { File.Move(old, exe); throw; }
        Process.Start(new ProcessStartInfo(exe, "--after-update " + Process.GetCurrentProcess().Id) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
    }

    // Au demarrage : supprime l'ancien exe laisse par une mise a jour.
    public static void CleanupOld()
    {
        for (int n = 0; n < 10 && File.Exists(OldPath); n++)
        {
            try { File.SetAttributes(OldPath, FileAttributes.Normal); File.Delete(OldPath); } catch { System.Threading.Thread.Sleep(300); }
        }
        // Les copies de secours nommees .old-<n>.exe (ancienne copie bloquee pendant une mise a jour).
        try
        {
            var dir = Path.GetDirectoryName(ExePath);
            foreach (var f in Directory.GetFiles(dir, Path.GetFileNameWithoutExtension(ExePath) + ".old-*.exe"))
                try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } catch { }
        }
        catch { }
    }
}

public class Config
{
    public string GameExe { get; set; } = "";
    public string VersionsRoot { get; set; } = "";
    public string Current { get; set; } = "";
    public string Gpu { get; set; } = "auto";          // auto | amd | nvidia
    public string Preset { get; set; } = "";           // bas | moyen | eleve | ultra | perso ("" = lire settings.ini)
    public bool SeriesS { get; set; }
    public bool PresetExtras { get; set; }
    public string StreamBudgetOurs { get; set; } = "";  // "dossier|valeur" : plafond de streaming pose par le launcher
    public string StreamBudgetBefore { get; set; } = ""; // valeur d'avant, remise si on quitte Bas / Moyen             // reglages en plus du prereglage encore a ecrire (streaming, generation d'images)
    public string Upscale { get; set; } = "quality";
    public string Textures { get; set; } = "full";
    public bool PadOnly { get; set; }
    public string Prompts { get; set; } = "auto";      // auto | playstation | xbox
    public bool TriggerRumble { get; set; }
    public bool CoresTitle { get; set; } = true;
    public bool FastCompile { get; set; } = true;
    public bool PipelineWait { get; set; } = true;
    public bool Imported { get; set; }
    public double WinW { get; set; }
    public double WinH { get; set; }
    public bool WinMax { get; set; }
    public bool AutoUpdateLauncher { get; set; } = true;
    public bool AutoBackup { get; set; } = true;
    public bool AutoCrashRepair { get; set; } = true;
    public bool DiscordStatus { get; set; } = true;
    public Dictionary<string, double> Playtime { get; set; } = new();
    public bool TestVersions { get; set; } = true;
    public int DefaultsVersion { get; set; }          // 1 : mises a jour auto et versions beta cochees par defaut (une fois)
    // Preparation des shaders : modes deja prets ("dossier|S" / "dossier|X", null = pas encore initialise)
    // et derniere preparation complete mesuree (secondes, threads de compilation utilises).
    public List<string> WarmedModes { get; set; }
    public double WarmupSec { get; set; }
    public int WarmupThreads { get; set; }
    public string IgnoredSelf { get; set; } = "";   // "Ignorer cette version" sur la fenetre de lancement
    public string IgnoredLarp { get; set; } = "";
    public string IgnoredVodka { get; set; } = "";  // version de VODKA que la personne a choisi de garder
    public string Engine { get; set; } = "ask";       // ask (ecran de choix au demarrage) | larp | vodka (choix retenu)
    public bool SaveFollows { get; set; } = true;     // copier la sauvegarde quand on change de moteur
    public string LastEngine { get; set; } = "";      // moteur du dernier lancement
    Dictionary<string, object> others = new(); // reglages d'une version plus recente du launcher : gardes tels quels
    [ScriptIgnore] public bool IsNew; // aucun launcher.json : premier lancement de cette copie

    [ScriptIgnore] public static string Dir => AppDomain.CurrentDomain.BaseDirectory;
    [ScriptIgnore] static string FilePath => Path.Combine(Dir, "launcher.json");

    public static Config Load()
    {
        Config c = null;
        try
        {
            if (File.Exists(FilePath))
            {
                var text = File.ReadAllText(FilePath);
                c = new JavaScriptSerializer().Deserialize<Config>(text);
                if (new JavaScriptSerializer().DeserializeObject(text) is Dictionary<string, object> all)
                    c.others = all.Where(k => typeof(Config).GetProperty(k.Key) == null).ToDictionary(k => k.Key, k => k.Value);
            }
        }
        catch { }
        if (c == null) { c = new Config(); c.IsNew = true; }
        if (c.DefaultsVersion < 1) { c.AutoUpdateLauncher = true; c.TestVersions = true; c.DefaultsVersion = 1; }
        // Premier lancement : on garde le dossier au-dessus s'il contient deja des versions de larp,
        // sinon un sous-dossier larp\ a cote du launcher (evite de remplir le Bureau ou Telechargements).
        if (string.IsNullOrEmpty(c.VersionsRoot)) c.VersionsRoot = Install.Scan(Abs("..")).Any() ? ".." : "larp";
        return c;
    }

    public void Save()
    {
        var json = new JavaScriptSerializer().Serialize(this);
        if (others.Count > 0) json = json.Substring(0, json.Length - 1) + "," + new JavaScriptSerializer().Serialize(others).Substring(1);
        json = json.Replace(",\"", ",\r\n  \"").Replace("{\"", "{\r\n  \"").Replace("}", "\r\n}");
        File.WriteAllText(FilePath, json, new UTF8Encoding(false));
    }

    // Les chemins sous le meme disque que le launcher sont gardes en relatif : deplacer le tout reste valide.
    public static string Abs(string p) => string.IsNullOrEmpty(p) ? "" : Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(Dir, p));
    public static string Rel(string p)
    {
        p = Path.GetFullPath(p);
        if (!string.Equals(Path.GetPathRoot(p), Path.GetPathRoot(Dir), StringComparison.OrdinalIgnoreCase)) return p;
        var rel = Uri.UnescapeDataString(new Uri(Dir).MakeRelativeUri(new Uri(p.TrimEnd('\\') + "\\")).ToString()).Replace('/', '\\').TrimEnd('\\');
        return rel == "" ? "." : rel;
    }
}

// Processeur : nom, vrais coeurs et threads, pour regler les options de performance selon le PC.
public class CpuInfo
{
    const int RelationProcessorCore = 0;

    public string Name = "Processeur inconnu";
    public int Cores, Threads;
    public bool CoresDetected { get; private set; }

    public static CpuInfo Detect()
    {
        var c = new CpuInfo { Threads = Environment.ProcessorCount };
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var n = (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
            if (n != "") c.Name = Regex.Replace(n, @"\s+", " ");
        }
        catch { }
        c.Cores = DetectPhysicalCores();
        if (c.Cores == 0)
        {
            try
            {
                using var s = new System.Management.ManagementObjectSearcher("select NumberOfCores from Win32_Processor");
                int cores = 0;
                foreach (var o in s.Get()) cores += Convert.ToInt32(o["NumberOfCores"]);
                c.Cores = cores;
            }
            catch { }
        }
        c.CoresDetected = c.Cores > 0;
        if (c.Cores <= 0) c.Cores = Math.Max(1, c.Threads / 2); // estimation si la requete echoue
        return c;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

    static int DetectPhysicalCores()
    {
        uint length = 0;
        GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0 || length > int.MaxValue) return 0;

        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length)) return 0;
            int count = 0;
            const int headerSize = 2 * sizeof(int); // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX : Relationship, Size
            for (int offset = 0; offset < length; count++)
            {
                if (length - offset < headerSize || Marshal.ReadInt32(buffer, offset) != RelationProcessorCore) return 0;
                int size = Marshal.ReadInt32(buffer, offset + sizeof(int));
                if (size < headerSize || size > length - offset) return 0;
                offset += size;
            }
            return count;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public int FastThreads => Math.Max(8, Threads * 3 / 4);
    // Le jeu tourne sur 8 coeurs console : il en faut au moins autant pour en donner un a chacun.
    public bool CoresTitleOk => Cores >= 8;
    // larp plafonne volontairement a 8 threads sur AMD (plantages du compilateur du pilote, larp #208).
    public static bool FastCompileOk(string vendor, CpuInfo cpu) => vendor != "amd" && cpu.Threads >= 12;

    public void ApplyRecommended(Config cfg, string vendor)
    {
        cfg.CoresTitle = CoresTitleOk;
        cfg.FastCompile = FastCompileOk(vendor, this);
        cfg.PipelineWait = true;
    }
}

public class GpuInfo
{
    public string Name = "Carte inconnue";
    public string Vendor = "";   // amd | nvidia | intel | ""
    public double VramGb;
    public bool? IsIntegrated;

    public string VendorLabel => Vendor switch { "amd" => "AMD", "nvidia" => "NVIDIA", "intel" => "Intel", _ => "inconnue" };

    public static IReadOnlyList<GpuInfo> DetectAll()
    {
        var all = new List<GpuInfo>();
        // DXCore décrit les cartes présentes et distingue la VRAM dédiée de la mémoire partagée.
        // Le registre reste disponible avec un ancien pilote ou une version de Windows sans DXCore.
        try
        {
            ReadDxCore(all);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (COMException) { }
        if (all.Count > 0) return all;

        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in (cls?.GetSubKeyNames() ?? Array.Empty<string>()).Where(n => Regex.IsMatch(n, @"^\d{4}$")))
            {
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    var id = Regex.Match(k?.GetValue("MatchingDeviceId") as string ?? "", @"ven_([0-9a-f]{4})", RegexOptions.IgnoreCase);
                    if (!id.Success) continue;
                    string vendor = VendorFromId(Convert.ToUInt32(id.Groups[1].Value, 16));
                    if (vendor == "") continue;
                    string name = k.GetValue("DriverDesc") as string;
                    var bytes = k.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long count when count > 0 => (ulong)count,
                        byte[] value when value.Length == sizeof(ulong) => BitConverter.ToUInt64(value, 0),
                        _ => 0UL,
                    };
                    all.Add(new GpuInfo { Name = string.IsNullOrWhiteSpace(name) ? "Carte inconnue" : name, Vendor = vendor, VramGb = bytes / 1073741824.0 });
                }
                catch { }
            }
        }
        catch { }
        return all;
    }

    public static GpuInfo Select(IEnumerable<GpuInfo> adapters, string vendor = "auto")
    {
        bool forced = vendor == "nvidia" || vendor == "amd" || vendor == "intel";
        return adapters.Where(g => !forced || g.Vendor == vendor)
            .OrderBy(g => g.IsIntegrated == true)
            .ThenBy(g => g.Vendor != "amd" && g.Vendor != "nvidia")
            .ThenByDescending(g => g.VramGb)
            .FirstOrDefault() ?? new GpuInfo();
    }

    public static GpuInfo Detect() => Select(DetectAll());

    static string VendorFromId(uint id) => id switch { 0x1002 => "amd", 0x10de => "nvidia", 0x8086 => "intel", _ => "" };

    enum AdapterProperty : uint
    {
        DriverDescription = 2, HardwareId = 3, DedicatedAdapterMemory = 7,
        IsHardware = 11, IsIntegrated = 12, HardwareIdParts = 14,
    }

    [ComImport, Guid("78ee5945-c36e-4b13-a669-005dd11c0f06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDxCoreFactory
    {
        [PreserveSig] int CreateAdapterList(uint attributeCount, ref Guid attribute, ref Guid iid, out IDxCoreAdapterList list);
    }

    [ComImport, Guid("526c7776-40e9-459b-b711-f32ad76dfc28"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDxCoreAdapterList
    {
        [PreserveSig] int GetAdapter(uint index, ref Guid iid, out IDxCoreAdapter adapter);
        [PreserveSig] uint GetAdapterCount();
    }

    [ComImport, Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDxCoreAdapter
    {
        [PreserveSig] [return: MarshalAs(UnmanagedType.I1)] bool IsValid();
        [PreserveSig] [return: MarshalAs(UnmanagedType.I1)] bool IsAttributeSupported(ref Guid attribute);
        [PreserveSig] [return: MarshalAs(UnmanagedType.I1)] bool IsPropertySupported(AdapterProperty property);
        [PreserveSig] int GetProperty(AdapterProperty property, UIntPtr size, IntPtr value);
        [PreserveSig] int GetPropertySize(AdapterProperty property, out UIntPtr size);
    }

    [DllImport("dxcore.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int DXCoreCreateAdapterFactory(ref Guid iid, out IDxCoreFactory factory);

    static void ReadDxCore(List<GpuInfo> all)
    {
        IDxCoreFactory factory = null;
        IDxCoreAdapterList list = null;
        try
        {
            var factoryId = typeof(IDxCoreFactory).GUID;
            if (DXCoreCreateAdapterFactory(ref factoryId, out factory) < 0 || factory == null) return;
            // Inclut aussi la puce intégrée sur un PC hybride même si elle ne prend pas en charge DirectX 12.
            var graphics = new Guid("8c47866b-7583-450d-f0f0-6bada895af4b");
            var listId = typeof(IDxCoreAdapterList).GUID;
            if (factory.CreateAdapterList(1, ref graphics, ref listId, out list) < 0 || list == null) return;
            var adapterId = typeof(IDxCoreAdapter).GUID;
            uint count = list.GetAdapterCount();
            for (uint index = 0; index < count; index++)
            {
                IDxCoreAdapter adapter = null;
                try
                {
                    if (list.GetAdapter(index, ref adapterId, out adapter) < 0 || adapter == null || !adapter.IsValid()) continue;
                    var hardware = ReadProperty(adapter, AdapterProperty.IsHardware);
                    if (hardware == null || hardware[0] == 0) continue;
                    var id = ReadProperty(adapter, AdapterProperty.HardwareIdParts) ?? ReadProperty(adapter, AdapterProperty.HardwareId);
                    var name = ReadProperty(adapter, AdapterProperty.DriverDescription);
                    var memory = ReadProperty(adapter, AdapterProperty.DedicatedAdapterMemory);
                    var integrated = ReadProperty(adapter, AdapterProperty.IsIntegrated);
                    var gpu = new GpuInfo
                    {
                        Vendor = id?.Length >= sizeof(uint) ? VendorFromId(BitConverter.ToUInt32(id, 0)) : "",
                        VramGb = memory?.Length == sizeof(ulong) ? BitConverter.ToUInt64(memory, 0) / 1073741824.0 : 0,
                        IsIntegrated = integrated == null ? (bool?)null : integrated[0] != 0,
                    };
                    if (name != null)
                    {
                        string description = Encoding.UTF8.GetString(name, 0, name.Length).TrimEnd('\0').Trim();
                        if (description != "") gpu.Name = description;
                    }
                    all.Add(gpu);
                }
                finally { if (adapter != null) Marshal.ReleaseComObject(adapter); }
            }
        }
        finally
        {
            if (list != null) Marshal.ReleaseComObject(list);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    static byte[] ReadProperty(IDxCoreAdapter adapter, AdapterProperty property)
    {
        if (!adapter.IsPropertySupported(property) || adapter.GetPropertySize(property, out var size) < 0) return null;
        ulong length = size.ToUInt64();
        if (length == 0 || length > 4096) return null;
        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (adapter.GetProperty(property, size, buffer) < 0) return null;
            var value = new byte[(int)length];
            Marshal.Copy(buffer, value, 0, value.Length);
            return value;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}

public class Install
{
    public string Dir = "";
    public string Folder => Path.GetFileName(Dir);
    public string Build = "";
    public string Tag = "";
    public string Flavor = "";   // amd | nvidia | intel (Intel Arc) | both
    public DateTime LastPlayed;

    public string FlavorLabel => Flavor switch { "amd" => "AMD", "intel" => "Intel Arc", _ => "NVIDIA" };
    public string Label => Tag == "" || Folder.IndexOf(Tag, StringComparison.OrdinalIgnoreCase) >= 0 ? Folder : $"{Folder}  ·  {Tag}{(Flavor == "amd" ? "" : Flavor == "nvidia" ? " (NVIDIA)" : Flavor == "intel" ? " (Intel Arc)" : "")}";
    public string DataDir => Path.Combine(Dir, "data", "7952987A");
    public string SettingsIni => Path.Combine(DataDir, "settings.ini");
    public string LaunchPs1 => Path.Combine(Dir, "bin", "launch.ps1");
    public string LogsDir => Path.Combine(Dir, "logs");

    public static List<Install> Scan(string root)
    {
        var list = new List<Install>();
        if (!Directory.Exists(root)) return list;
        foreach (var d in Directory.GetDirectories(root))
        {
            if (!File.Exists(Path.Combine(d, "bin", "larp.exe")) || !File.Exists(Path.Combine(d, "bin", "launch.ps1"))) continue;
            var i = new Install { Dir = d };
            var bt = Path.Combine(d, "BUILD.txt");
            if (File.Exists(bt)) i.Build = File.ReadLines(bt).FirstOrDefault() ?? "";
            var m = Regex.Match(i.Build, @"\bv?\d+\.\d+(?:\.\d+){0,2}[a-z]?(?:[-_.][0-9a-z]+)*", RegexOptions.IgnoreCase); // ex. v1.3.0-amd-rc.1, v1.3.1-rc.3-test1, v1.4-amd-rc.1, 1.4.0_amd_rc2 en entier
            i.Tag = m.Success ? m.Value : "";
            // "Windows AMD" / "Windows NVIDIA" / "Windows Intel Arc" dans BUILD.txt ; aucun = build commun (si larp fusionne), sans alerte.
            i.Flavor = Regex.IsMatch(i.Build, "amd", RegexOptions.IgnoreCase) ? "amd"
                     : Regex.IsMatch(i.Build, @"Intel Arc|-arc\b", RegexOptions.IgnoreCase) ? "intel"
                     : Regex.IsMatch(i.Build, "nvidia", RegexOptions.IgnoreCase) || i.Build == "" ? "nvidia" : "both";
            foreach (var f in new[] { "play.log", "play.log.err" })
            {
                var p = Path.Combine(i.LogsDir, f);
                if (File.Exists(p) && File.GetLastWriteTime(p) > i.LastPlayed) i.LastPlayed = File.GetLastWriteTime(p);
            }
            list.Add(i);
        }
        return list.OrderByDescending(i => i.LastPlayed).ToList();
    }
}

public class Release
{
    public string Tag = "", Name = "", Body = "", ZipName = "", ZipUrl = "", Sha256 = "", SumsUrl = "";
    public long ZipSize;
    public bool Prerelease;
    public DateTime Published;

    // Numero comparable d'un tag : v1.2.3 -> 1.2.3.1000 ; v1.2.3-amd.2 -> 1.2.3.1002 ; v1.2.3-amd-rc.1 -> 1.2.3.1 (null si illisible).
    public static Version Num(string tag)
    {
        // Une pre-version (rc, beta, alpha) passe avant la version finale : v1.3.0-amd-rc.1 < v1.3.0-amd < v1.3.0-amd.2.
        // Lecture tolerante, mot par mot, pour survivre aux noms imprevus :
        //   v1.4 = v1.4.0 ; v1.4.0.1 > v1.4.0 ; v1.4.0b > v1.4.0a > v1.4.0 ; separateurs - _ . ou rien (rc1, amd2) ;
        //   plusieurs mots de carte (windows-amd-arc-rc.1) ; ordre libre (rc1-amd) ;
        //   correctifs (hotfix, fix2, patch1, r2, v2, respin, rc.1.1) plus recents que la version qu'ils corrigent ;
        //   dev/nightly/test < alpha < beta < pre/preview < rc < finale (final/stable ne changent rien).
        var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?([a-z](?![a-z]))?", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        int I(Group g, int max) => g.Success && int.TryParse(g.Value, out var x) ? Math.Min(x, max) : 0;
        var rest = (tag ?? "").Substring(m.Index + m.Length);
        var stop = rest.IndexOfAny(new[] { ' ', '+', '(', '[', '\t' });
        if (stop >= 0) rest = rest.Substring(0, stop);
        var tok = Regex.Matches(rest.ToLowerInvariant(), @"[a-z]+|\d+").Cast<Match>().Select(t => t.Value).ToList();
        int pre = -1, preNum = 0, bump = 0;
        int Next(ref int i, int dflt) => i + 1 < tok.Count && char.IsDigit(tok[i + 1][0]) && int.TryParse(tok[++i], out var n) ? Math.Min(n, 9999) : dflt;
        for (int i = 0; i < tok.Count; i++)
        {
            var w = tok[i];
            int rank = w switch
            {
                "rc" => 4, "pre" or "preview" => 3, "beta" => 2, "alpha" => 1,
                "dev" or "nightly" or "test" or "canary" or "snapshot" or "exp" or "experimental" => 0, _ => -1,
            };
            if (char.IsDigit(w[0])) bump += int.TryParse(w, out var n) ? Math.Min(n, 9999) : 0; // rc.1.1, -1
            else if (rank >= 0) { if (pre < 0) { pre = rank; preNum = Next(ref i, 0); } else Next(ref i, 0); } // un 2e mot de test apres rc.1 ne change rien
            else if (w is "hotfix" or "fix" or "patch" or "respin" or "refresh" or "rebuild" or "r" or "v" or "rev") bump += Next(ref i, 1);
            else if (w is "final" or "stable" or "release" or "ga") { }
            else bump += Next(ref i, 0); // mot de carte (amd, arc, windows...) suivi d'un numero : amd.2, amd2
        }
        int letter = m.Groups[5].Success ? char.ToLowerInvariant(m.Groups[5].Value[0]) - 'a' + 1 : 0;
        int rev = pre >= 0 ? pre * 10000 + Math.Min(preNum, 999) * 10 + Math.Min(bump, 9)
                           : 100000 + I(m.Groups[4], 9999) * 10000 + letter * 1000 + Math.Min(bump, 999);
        return new Version(I(m.Groups[1], 99999), I(m.Groups[2], 99999), I(m.Groups[3], 99999), rev);
    }

    // Vraiment plus recente que la version installee ? (une stable plus ancienne qu'une version de test n'est pas "nouvelle")
    // Un tag illisible n'est jamais annonce comme "plus recent" (sinon il le serait pour toujours) ;
    // une version installee sans numero lisible (build perso) se voit proposer la derniere, comme avant.
    public bool NewerThan(string installedTag)
    {
        var a = Num(Tag); var b = Num(installedTag);
        if (a == null) return false;
        return b == null || a > b;
    }

    // Meme version ? Le tag de la release (v1.4-rc.1) et celui ecrit dans BUILD.txt (v1.4-amd-rc.1)
    // peuvent differer seulement par la carte : on compare les numeros, pas le texte.
    public static bool Same(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return !string.IsNullOrEmpty(a);
        var x = Num(a); var y = Num(b);
        return x != null && y != null && x == y;
    }

    // Stable = version officielle du depot ; Test = marquee "pre-release" par larp.
    public bool Stable => !Prerelease;
    public string Kind => Prerelease ? "Bêta" : "Stable";

    public static async Task<Release> Latest(string vendor, bool includeTest = false) =>
        (await All(vendor)).FirstOrDefault(r => includeTest || r.Stable);

    // Toutes les versions Windows publiees pour cette carte, de la plus recente a la plus ancienne.
    // Le build est reconnu au nom du fichier : "windows-amd" pour AMD, "windows-arc" pour Intel Arc,
    // "windows" sans "amd" ni "arc" pour NVIDIA. Une carte Intel prend le build Arc, sinon celui de NVIDIA (comme avant).
    // Carte visee d'apres le nom du zip ("amd64" n'est pas une carte AMD).
    public static bool Amd(string zipName) => Regex.IsMatch((zipName ?? "").ToLowerInvariant(), @"(^|[-_.])(amd|radeon)(?!64)([-_.]|$)");
    public static bool Arc(string zipName) => Regex.IsMatch((zipName ?? "").ToLowerInvariant(), @"(^|[-_.])(arc|intel)([-_.]|$)");

    // larp a quitte GitHub (16/12) pour son propre serveur, annonce sur son site officiel : on le lit en premier,
    // GitHub reste en secours s'il revient et que le serveur ne repond pas.
    public const string Home = "https://git.larpcity.xyz/larpcity/larp";
    const string ServerApi = "https://git.larpcity.xyz/api/v1/repos/larpcity/larp/releases";
    const string GitHubApi = "https://api.github.com/repos/larpcity/larp/releases?per_page=60";
    public static string Source = "git.larpcity.xyz/larpcity/larp"; // d'ou vient la derniere liste lue (affiche a l'ecran)

    static async Task<List<Dictionary<string, object>>> FetchList(HttpClient http)
    {
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        Exception first = null;
        try
        {
            var all = new List<Dictionary<string, object>>();
            for (int page = 1; page <= 4; page++)
            {
                var part = js.Deserialize<List<Dictionary<string, object>>>(await http.GetStringAsync($"{ServerApi}?limit=50&page={page}"));
                all.AddRange(part);
                if (part.Count < 50) break;
            }
            if (all.Count > 0) { Source = "git.larpcity.xyz/larpcity/larp"; return all; }
        }
        catch (Exception e) { first = e; }
        try
        {
            var gh = js.Deserialize<List<Dictionary<string, object>>>(await http.GetStringAsync(GitHubApi));
            Source = "github.com/larpcity/larp";
            return gh;
        }
        catch { if (first != null) throw first; throw; }
    }

    // Le serveur de larp ne donne pas l'empreinte de chaque fichier comme GitHub, mais publie SHA256SUMS.txt :
    // on y lit celle du zip avant de l'installer. Erreur si le fichier existe mais ne peut pas etre lu.
    public async Task EnsureSha()
    {
        if (Sha256 != "" || SumsUrl == "") return;
        using var http = Http();
        var text = await http.GetStringAsync(SumsUrl);
        foreach (var line in text.Split('\n'))
        {
            var m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (m.Success && string.Equals(Path.GetFileName(m.Groups[2].Value.Trim()), ZipName, StringComparison.OrdinalIgnoreCase))
            { Sha256 = m.Groups[1].Value.ToLowerInvariant(); return; }
        }
    }

    public static async Task<List<Release>> All(string vendor)
    {
        using var http = Http();
        var list = await FetchList(http);
        var result = new List<Release>();
        var unified = new List<Release>(); // AMD : zip "windows" commun, retenu seulement s'il est plus recent que le dernier build AMD
        foreach (var r in list)
        {
            var tag = r["tag_name"] as string ?? "";
            if (r["draft"] is bool d && d) continue;
            var body = r["body"] as string ?? "";
            var assets = r["assets"] as System.Collections.ArrayList;
            // Zip complet pour Windows : "...-FULL.zip" de preference, sinon un .zip qui n'est ni une mise a jour
            // partielle ni des symboles/sources. "windows", "win64", "win-x64" comptent ; "amd64" n'est PAS une carte AMD.
            static bool Win(string n) => (n.Contains("windows") || Regex.IsMatch(n, @"(^|[-_.])win(64|-?x64)?([-_.]|$)")) && !Regex.IsMatch(n, "linux|macos|darwin");
            Dictionary<string, object> Find(Func<string, bool> ok)
            {
                var zips = assets?.Cast<Dictionary<string, object>>().Select(a => (a, n: (a["name"] as string ?? "").ToLowerInvariant()))
                    .Where(x => x.n.EndsWith(".zip") && Win(x.n) && ok(x.n)).ToList() ?? new();
                return zips.FirstOrDefault(x => x.n.EndsWith("full.zip")).a
                    ?? zips.FirstOrDefault(x => !Regex.IsMatch(x.n, "update|patch|delta|symbol|pdb|debug|source|src")).a;
            }
            bool Nvidia(string n) => !Amd(n) && !Arc(n);
            var zip = vendor == "amd" ? Find(Amd)
                    : vendor == "intel" ? Find(Arc) ?? Find(Nvidia)
                    : Find(Nvidia);
            bool common = false;
            // Si larp fusionne un jour ses builds, le zip "windows" servira aussi aux cartes AMD.
            // Tant que les notes disent "Windows NVIDIA" (c'est le cas de toutes jusqu'a la v1.2.6), on ne le propose pas.
            if (zip == null && vendor == "amd" && body.IndexOf("Windows NVIDIA", StringComparison.OrdinalIgnoreCase) < 0)
            { zip = Find(Nvidia); common = zip != null; }
            if (zip == null) continue;
            var rel = new Release
            {
                Tag = tag,
                Name = r["name"] as string ?? tag,
                Body = r["body"] as string ?? "",
                Prerelease = r["prerelease"] is bool p && p,
                ZipName = zip["name"] as string,
                ZipUrl = zip["browser_download_url"] as string,
                ZipSize = Convert.ToInt64(zip["size"]),
                Sha256 = ((zip.ContainsKey("digest") ? zip["digest"] as string : null) ?? "").Replace("sha256:", "").ToLowerInvariant(),
                SumsUrl = assets?.Cast<Dictionary<string, object>>().FirstOrDefault(a => string.Equals(a["name"] as string, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))?["browser_download_url"] as string ?? "",
            };
            DateTime.TryParse(r["published_at"] as string, out rel.Published);
            (common ? unified : result).Add(rel);
        }
        // Un zip commun n'est garde que s'il est plus recent que tous les builds AMD : les anciens zips
        // "windows" (d'avant les builds AMD) ne sont pas proposes par erreur.
        // Carte Intel : une fois que larp publie des builds Arc, les builds NVIDIA de la meme epoque ne sont plus proposes.
        if (vendor == "intel")
        {
            var arc = result.Where(x => Arc(x.ZipName)).ToList();
            if (arc.Count > 0)
            {
                var firstArc = arc.Min(x => x.Published);
                result = result.Where(x => arc.Contains(x) || x.Published < firstArc).ToList();
            }
        }
        var newestAmd = result.Select(x => Num(x.Tag)).Where(x => x != null).DefaultIfEmpty(null).Max();
        var keep = unified.Where(u => newestAmd == null || (Num(u.Tag) is Version v && v > newestAmd)).ToList();
        if (keep.Count == 0) return result; // cas actuel : ordre de GitHub inchange
        result.AddRange(keep);
        return result.OrderByDescending(x => x.Published).ToList();
    }

    public static HttpClient Http()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");
        return h;
    }

    // Les notes de version en quelques lignes lisibles : les titres et les puces du debut.
    public string ShortNotes()
    {
        // La partie "What is new" si elle existe, sinon le debut ; puces seulement, raccourcies.
        var body = Body.Replace("\r", "");
        var m = Regex.Match(body, @"(?ms)^###[^\n]*new[^\n]*\n(.*?)(?=^### |\z)", RegexOptions.IgnoreCase);
        var part = m.Success ? m.Groups[1].Value : body;
        var lines = part.Split('\n')
            .Select(l => Regex.Replace(l.Trim().TrimStart('>').Trim(), @"\*\*|`|\[!WARNING\]|\(\s*`?#\d+`?[^)]*\)|\[([^\]]*)\]\([^)]*\)", "$1").Trim())
            .Where(l => l.StartsWith("- ") && l.Length > 4)
            .Select(l => l.Substring(2).Trim())
            .Select(l => l.Length > 150 ? l.Substring(0, l.LastIndexOf(' ', 147)) + "…" : l)
            .Take(10)
            .Select(l => "•  " + l);
        var s = string.Join("\n", lines);
        return s == "" ? "Pas de notes de version." : s + "\n\nNotes complètes : " + Source + "/releases";
    }

    public bool FullShaderRebuild => Regex.IsMatch(Body, @"Shader cache impact:?\s*FULL", RegexOptions.IgnoreCase);
}

public static class Ops
{
    public const string BlockStart = "# >>> Scarlett Launcher (ecrit par le launcher, modifier dans le launcher)";
    public const string BlockEnd = "# <<< Scarlett Launcher";

    static readonly string[] Managed = { "LARP_PRELOAD_THREADS", "LARP_DS_TRIGGER_RUMBLE", "LARP_PIPELINE_WAIT_MS", "LARP_CONTROLS", "LARP_PROMPTS", "LARP_CORES" };

    public static Dictionary<string, string> EnvFor(Config c)
    {
        var e = new Dictionary<string, string>();
        if (c.FastCompile) e["LARP_PRELOAD_THREADS"] = Math.Max(8, Environment.ProcessorCount * 3 / 4).ToString();
        if (c.TriggerRumble) e["LARP_DS_TRIGGER_RUMBLE"] = "1";
        if (c.PipelineWait) e["LARP_PIPELINE_WAIT_MS"] = "8";
        if (c.PadOnly) e["LARP_CONTROLS"] = "pad";
        if (c.Prompts != "auto") e["LARP_PROMPTS"] = c.Prompts;
        if (c.CoresTitle) e["LARP_CORES"] = "title";
        return e;
    }

    // Reprend les reglages deja mis a la main dans launch.ps1 (premiere ouverture du launcher).
    public static void ImportFrom(Install i, Config c)
    {
        var env = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(File.ReadAllText(i.LaunchPs1), @"(?m)^\s*\$env:(LARP_\w+)\s*=\s*'([^']*)'"))
            env[m.Groups[1].Value] = m.Groups[2].Value;
        string v;
        c.FastCompile = env.TryGetValue("LARP_PRELOAD_THREADS", out v) && v != "8";
        c.TriggerRumble = env.ContainsKey("LARP_DS_TRIGGER_RUMBLE");
        c.PipelineWait = env.ContainsKey("LARP_PIPELINE_WAIT_MS");
        c.PadOnly = env.TryGetValue("LARP_CONTROLS", out v) && v == "pad";
        c.Prompts = env.TryGetValue("LARP_PROMPTS", out v) && (v == "playstation" || v == "xbox" || v == "keys") ? v : "auto";
        c.CoresTitle = env.TryGetValue("LARP_CORES", out v) && v == "title";
    }

    public static void WriteEnvBlock(Install i, Config c)
    {
        var path = i.LaunchPs1;
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();

        var backup = path + ".avant-launcher";
        if (!File.Exists(backup)) File.Copy(path, backup);

        // Retire l'ancien bloc du launcher et les anciennes modifs faites a la main.
        var outl = new List<string>();
        bool inBlock = false;
        for (int n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            if (l.StartsWith("# >>> ") && l.Contains("Launcher")) { inBlock = true; continue; }
            if (inBlock) { if (l.StartsWith("# <<< ") && l.Contains("Launcher")) inBlock = false; continue; }
            if (l.StartsWith("# Modif locale")) { if (n + 1 < lines.Count && lines[n + 1].TrimStart().StartsWith("$env:LARP_")) n++; continue; }
            outl.Add(l);
        }
        int at = outl.FindIndex(l => l.StartsWith("$logs = Join-Path"));
        if (at < 0) at = outl.FindIndex(l => l.StartsWith("$p = Start-Process"));
        if (at < 0) throw new Exception("launch.ps1 de cette version a une forme inconnue : reglages non appliques.");
        var block = new List<string> { BlockStart };
        var env = EnvFor(c);
        foreach (var kv in env) block.Add($"$env:{kv.Key} = '{kv.Value}'");
        // Le launcher a le dernier mot sur ce qu'il gere : une ligne laissee plus haut dans launch.ps1
        // (par un guide, une ancienne install...) ne doit pas remettre, par exemple, "manette uniquement"
        // alors que l'interrupteur est coupe. Le bloc est place apres ces lignes, donc il passe devant.
        foreach (var k in Managed.Where(k => !env.ContainsKey(k)))
            block.Add(k == "LARP_PROMPTS" ? "$env:LARP_PROMPTS = 'auto'" : $"Remove-Item env:{k} -ErrorAction SilentlyContinue");
        block.Add(BlockEnd);
        outl.InsertRange(at, block);
        var result = string.Join(nl, outl);
        if (result != text.Replace("\r\n", "\n").Replace("\n", nl))
            File.WriteAllText(path, result, new UTF8Encoding(bom));
    }

    // ---- Preregages graphiques : uniquement des reglages testes par larp (section [picture]).
    public static readonly string[] PresetIds = { "bas", "moyen", "eleve", "ultra" };
    public static (bool s, string up, string tex) PresetValues(string p) => p switch
    {
        "bas" => (true, "ultra performance", "2 levels down"),   // = le prereglage de performances de larp (F10)
        "moyen" => (true, "performance", "1 level down"),
        "ultra" => (false, "native", "full"),
        _ => (false, "quality", "full"),
    };
    public static string MatchPreset(bool s, string up, string tex)
    {
        foreach (var p in PresetIds) { var v = PresetValues(p); if (v.s == s && v.up == up && v.tex == tex) return p; }
        return "perso";
    }

    public static Dictionary<string, string> ReadPicture(string ini)
    {
        var d = new Dictionary<string, string>();
        if (!File.Exists(ini)) return d;
        string sec = "";
        foreach (var raw in File.ReadAllLines(ini))
        {
            var l = raw.Trim();
            if (l.StartsWith("[")) { sec = l.Trim('[', ']'); continue; }
            if (sec != "picture" || l.StartsWith(";") || !l.Contains("=")) continue;
            var kv = l.Split(new[] { '=' }, 2);
            d[kv[0].Trim()] = kv[1].Trim();
        }
        return d;
    }

    public static void WritePicture(string ini, Dictionary<string, string> set)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ini));
        string text = File.Exists(ini) ? File.ReadAllText(ini) : "[picture]\n";
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        int secStart = lines.FindIndex(l => l.Trim() == "[picture]");
        if (secStart < 0) { lines.Insert(0, "[picture]"); secStart = 0; }
        int secEnd = lines.FindIndex(secStart + 1, l => l.Trim().StartsWith("["));
        if (secEnd < 0) secEnd = lines.Count;
        foreach (var kv in set)
        {
            int idx = -1;
            for (int n = secStart + 1; n < secEnd; n++)
                if (Regex.IsMatch(lines[n], @"^\s*" + Regex.Escape(kv.Key) + @"\s*=")) { idx = n; break; }
            var line = $"{kv.Key} = {kv.Value}";
            if (idx >= 0) lines[idx] = line; else { lines.Insert(secStart + 1, line); secEnd++; }
        }
        var result = string.Join(nl, lines);
        if (!File.Exists(ini) || result != text) File.WriteAllText(ini, result, new UTF8Encoding(false));
    }

    // ---- Reglages du jeu (F10) : lus dans les commentaires que larp ecrit lui-meme dans settings.ini.
    public class GameOption
    {
        public string Key = "", Label = "", Help = "", Value = "default", File = "";
        public List<string> Values = new();
        public bool NextStart;
    }

    public static List<GameOption> ReadGameOptions(string ini) =>
        File.Exists(ini) ? ReadGameOptions(File.ReadAllLines(ini), ini) : new List<GameOption>();

    // Modele embarque (larp-options-modele.ini) : la liste des options quand aucune version n'a encore ete lancee.
    public static List<GameOption> TemplateOptions(string ini)
    {
        using var s = typeof(Ops).Assembly.GetManifestResourceStream("larp-options-modele.ini");
        if (s == null) return new List<GameOption>();
        using var r = new StreamReader(s, Encoding.UTF8);
        return ReadGameOptions(r.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None), ini);
    }

    public static List<GameOption> ReadGameOptions(IEnumerable<string> lines, string ini)
    {
        var list = new List<GameOption>();
        string sec = "";
        var comments = new List<string>();
        foreach (var raw in lines)
        {
            var l = raw.Trim();
            if (l.StartsWith("[")) { sec = l.Trim('[', ']'); comments.Clear(); continue; }
            if (l.StartsWith(";")) { comments.Add(l.TrimStart(';').Trim()); continue; }
            if (l == "") { comments.Clear(); continue; }
            if (sec != "picture" || !l.Contains("=")) { comments.Clear(); continue; }
            var kv = l.Split(new[] { '=' }, 2);
            var o = new GameOption { Key = kv[0].Trim(), Value = kv[1].Trim(), File = ini };
            var head = comments.FirstOrDefault() ?? o.Key;
            int dot = head.IndexOf(". ");
            o.Label = dot > 0 ? head.Substring(0, dot) : head.TrimEnd('.');
            o.Help = dot > 0 ? head.Substring(dot + 2) : "";
            var vl = comments.FirstOrDefault(c => c.StartsWith("Values:"));
            if (vl != null)
            {
                o.NextStart = vl.Contains("at the next start");
                var vals = vl.Substring(7);
                int end = vals.IndexOf(". Takes effect");
                if (end >= 0) vals = vals.Substring(0, end);
                foreach (var v in vals.Split(',').Select(x => x.Trim()).Where(x => x != ""))
                {
                    var r = Regex.Match(v, @"^(-?\d+) to (-?\d+)$");
                    if (r.Success) for (int n = int.Parse(r.Groups[1].Value); n <= int.Parse(r.Groups[2].Value); n++) o.Values.Add(n.ToString());
                    else o.Values.Add(v.TrimEnd('.'));
                }
            }
            if (!o.Values.Contains(o.Value)) o.Values.Insert(0, o.Value);
            if (o.Values.Count > 1) list.Add(o);
            comments.Clear();
        }
        return list;
    }

    // Valeurs brutes de [picture], meme sans les commentaires de larp (fichier ecrit avant le premier lancement).
    public static Dictionary<string, string> ReadPictureRaw(string ini)
    {
        var d = new Dictionary<string, string>();
        if (!File.Exists(ini)) return d;
        string sec = "";
        foreach (var raw in File.ReadAllLines(ini))
        {
            var l = raw.Trim();
            if (l.StartsWith("[")) { sec = l.Trim('[', ']'); continue; }
            if (sec != "picture" || l.StartsWith(";") || !l.Contains("=")) continue;
            var kv = l.Split(new[] { '=' }, 2);
            d[kv[0].Trim()] = kv[1].Trim();
        }
        return d;
    }

    // Vrai tant que larp n'a pas ecrit ses propres reglages (version jamais lancee).
    public static bool NotLaunched(Install i) => ReadGameOptions(i.SettingsIni).Count == 0;

    // menu_style.ini : options de demarrage du menu F10 (cle = valeur, sans section).
    public static string ReadFlat(string ini, string key)
    {
        if (!File.Exists(ini)) return null;
        foreach (var l in File.ReadAllLines(ini))
        {
            var m = Regex.Match(l, @"^\s*" + Regex.Escape(key) + @"\s*=\s*(.*)$");
            if (m.Success) return m.Groups[1].Value.Trim();
        }
        return null;
    }

    public static void WriteFlat(string ini, string key, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ini));
        var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
        int idx = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*" + Regex.Escape(key) + @"\s*="));
        var line = $"{key} = {value}";
        if (idx >= 0) lines[idx] = line; else lines.Add(line);
        File.WriteAllLines(ini, lines, new UTF8Encoding(false));
    }

    public static void ApplyGraphics(Install i, Config c, string vendor)
    {
        var cur = ReadPicture(i.SettingsIni);
        var set = new Dictionary<string, string>
        {
            ["upscaler_mode"] = c.Upscale,
            ["texture_detail"] = c.Textures == "full" ? "default" : c.Textures,
        };
        cur.TryGetValue("upscaler", out var up);
        if (string.IsNullOrEmpty(up) || up == "default" || up == "off") set["upscaler"] = vendor == "nvidia" ? "dlss" : "fsr";
        WritePicture(i.SettingsIni, set);
    }

    public static void ReadGraphicsInto(Install i, Config c)
    {
        // Version jamais lancee : larp n'a pas encore ses reglages, on garde le prereglage choisi.
        if (!File.Exists(i.SettingsIni)) return;
        var cur = ReadPicture(i.SettingsIni);
        if (cur.TryGetValue("upscaler_mode", out var u) && u != "default") c.Upscale = u;
        if (cur.TryGetValue("texture_detail", out var t)) c.Textures = t == "default" ? "full" : t;
        c.Preset = MatchPreset(c.SeriesS, c.Upscale, c.Textures);
    }

    // ---- Jeu
    public static string CheckGame(string exe)
    {
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return "Jeu introuvable : sélectionne game_scarlett_master.exe.";
        if (!Path.GetFileName(exe).Equals("game_scarlett_master.exe", StringComparison.OrdinalIgnoreCase)) return "Ce n'est pas le bon fichier : il faut game_scarlett_master.exe.";
        var dir = Path.GetDirectoryName(exe);
        // Quelques reperes seulement (pas une verification complete) : l'exe et les fichiers du jeu sont bien ensemble.
        var missing = GameMarkers.Where(m => !File.Exists(Path.Combine(dir, m))).ToList();
        if (missing.Count == GameMarkers.Length)
            return "Ce .exe n'est pas dans le dossier du jeu : les fichiers du jeu (MicrosoftGame.Config, fichiers .rpf) doivent être à côté de lui.";
        if (missing.Count > 0)
            return "Le dossier du jeu est incomplet, il manque : " + string.Join(", ", missing) + ". Vérifie que le jeu a été copié en entier.";
        return null;
    }

    static readonly string[] GameMarkers = { "MicrosoftGame.Config", "common.rpf", "data.rpf", "levels.rpf" };

    public const string GameLayoutHelp =
        "Le .exe à choisir est celui qui se trouve DANS le dossier du jeu, au même niveau que MicrosoftGame.Config et les fichiers .rpf. " +
        "Une copie du .exe posée ailleurs (un dossier au-dessus, sur le bureau…) ne marche pas.";

    // Cherche un game_scarlett_master.exe valable dans le dossier choisi, ses sous-dossiers (3 niveaux) et le dossier parent.
    public static string FindGameNear(string exe)
    {
        if (string.IsNullOrEmpty(exe)) return null;
        var dir = File.Exists(exe) ? Path.GetDirectoryName(exe) : exe;
        if (!Directory.Exists(dir)) return null;
        string Scan(string d, int depth)
        {
            var c = Path.Combine(d, "game_scarlett_master.exe");
            if (CheckGame(c) == null) return c;
            if (depth == 0) return null;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(d))
                {
                    var name = Path.GetFileName(sub).ToLowerInvariant();
                    if (name.StartsWith("$") || name == "windows") continue;
                    var r = Scan(sub, depth - 1);
                    if (r != null) return r;
                }
            }
            catch { }
            return null;
        }
        var found = Scan(dir, 3);
        var parent = Path.GetDirectoryName(dir);
        if (found == null && parent != null && CheckGame(Path.Combine(parent, "game_scarlett_master.exe")) == null)
            found = Path.Combine(parent, "game_scarlett_master.exe");
        return found;
    }

    public static void WriteGameDir(Install i, string exe)
    {
        var p = Path.Combine(i.Dir, "game-dir.txt");
        var dir = Path.GetDirectoryName(exe);
        if (File.Exists(p) && File.ReadLines(p).FirstOrDefault()?.Trim() == dir) return;
        File.WriteAllText(p, dir + "\r\n", new UTF8Encoding(true));
    }

    public static string GameDirOf(Install i)
    {
        var p = Path.Combine(i.Dir, "game-dir.txt");
        if (!File.Exists(p)) return null;
        var d = File.ReadLines(p).FirstOrDefault()?.Trim();
        return string.IsNullOrEmpty(d) ? null : Path.Combine(d, "game_scarlett_master.exe");
    }

    public static string SetSavesAside(Install i)
    {
        var dest = Path.Combine(i.Dir, "saves-mises-de-cote-" + DateTime.Now.ToString("yyyy-MM-dd_HH'h'mm"));
        int moved = 0;
        foreach (var rel in new[] { "saves", @"storage\cloudcache", @"storage\cloudpers" })
        {
            var src = Path.Combine(i.DataDir, rel);
            if (!Directory.Exists(src)) continue;
            var dst = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            Directory.Move(src, dst);
            moved++;
        }
        return moved == 0 ? null : dest;
    }

    public static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    // ---- Installation d'une nouvelle version, a cote des autres
    public static async Task<Install> InstallRelease(Release r, string root, Install from, string gameExe, Config c, IProgress<(int pct, string msg)> prog)
    {
        var work = Path.Combine(root, ".launcher-telechargements");
        Directory.CreateDirectory(work);
        var zip = Path.Combine(work, r.ZipName);

        prog.Report((0, "Téléchargement…"));
        try { await r.EnsureSha(); }
        catch (Exception e) { throw new Exception("Impossible de lire l'empreinte publiée par larp (SHA256SUMS.txt) : installation annulée. " + e.Message); }
        using (var http = Release.Http())
        using (var resp = await http.GetAsync(r.ZipUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? r.ZipSize;
            using var s = await resp.Content.ReadAsStreamAsync();
            using var f = File.Create(zip);
            var buf = new byte[1 << 16];
            long done = 0; int read, last = -1;
            while ((read = await s.ReadAsync(buf, 0, buf.Length)) > 0)
            {
                await f.WriteAsync(buf, 0, read);
                done += read;
                int pct = total > 0 ? (int)(done * 60 / total) : 0;
                if (pct != last) { last = pct; prog.Report((pct, $"Téléchargement… {done / 1048576} / {total / 1048576} Mo")); }
            }
        }

        prog.Report((62, "Vérification de l'empreinte…"));
        string hash;
        using (var sha = SHA256.Create())
        using (var f = File.OpenRead(zip))
            hash = BitConverter.ToString(await Task.Run(() => sha.ComputeHash(f))).Replace("-", "").ToLowerInvariant();
        if (r.Sha256 != "" && hash != r.Sha256)
        {
            File.Delete(zip);
            throw new Exception("L'empreinte du fichier téléchargé ne correspond pas à celle publiée : installation annulée.");
        }

        prog.Report((70, "Décompression…"));
        var ex = Path.Combine(work, "extrait-" + r.Tag);
        if (Directory.Exists(ex)) Directory.Delete(ex, true);
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, ex));
        var larp = Directory.Exists(Path.Combine(ex, "Larp")) ? Path.Combine(ex, "Larp") : ex;
        if (!File.Exists(Path.Combine(larp, "bin", "larp.exe"))) throw new Exception("Archive inattendue : bin\\larp.exe absent.");

        var target = Path.Combine(root, "larp " + r.Tag);
        for (int n = 2; Directory.Exists(target); n++) target = Path.Combine(root, $"larp {r.Tag} ({n})");
        Directory.Move(larp, target);
        try { Directory.Delete(ex, true); File.Delete(zip); if (!Directory.EnumerateFileSystemEntries(work).Any()) Directory.Delete(work); } catch { }

        var ni = Install.Scan(root).First(x => x.Dir == target);
        if (from != null)
        {
            prog.Report((80, "Copie de tes saves et réglages…"));
            await Task.Run(() =>
            {
                var oldData = Path.Combine(from.Dir, "data");
                if (Directory.Exists(oldData)) CopyDir(oldData, Path.Combine(target, "data"));
                foreach (var name in new[] { "controls.ini" })
                    if (File.Exists(Path.Combine(from.Dir, name))) File.Copy(Path.Combine(from.Dir, name), Path.Combine(target, name), true);
                var sdl = Path.Combine(from.Dir, "bin", "SDL3.dll");
                if (File.Exists(sdl) && !File.Exists(Path.Combine(target, "bin", "SDL3.dll"))) File.Copy(sdl, Path.Combine(target, "bin", "SDL3.dll"));
                MergeOptions(Path.Combine(from.Dir, "options.ini"), Path.Combine(target, "options.ini"));
                if (!r.FullShaderRebuild && Directory.Exists(Path.Combine(from.Dir, "cache")))
                {
                    prog.Report((88, "Copie du cache de shaders…"));
                    CopyDir(Path.Combine(from.Dir, "cache"), Path.Combine(target, "cache"));
                }
            });
        }
        if (!string.IsNullOrEmpty(gameExe)) WriteGameDir(ni, gameExe);
        WriteEnvBlock(ni, c);
        prog.Report((100, "Installée."));
        return ni;
    }

    // Reporte les valeurs de l'ancien options.ini sur les cles que le nouveau connait.
    static void MergeOptions(string oldIni, string newIni)
    {
        if (!File.Exists(oldIni) || !File.Exists(newIni)) return;
        var old = new Dictionary<string, string>();
        foreach (var l in File.ReadAllLines(oldIni))
        {
            var t = Regex.Replace(l, "[;#].*$", "").Trim();
            if (t.Contains("=")) { var kv = t.Split(new[] { '=' }, 2); old[kv[0].Trim()] = kv[1].Trim(); }
        }
        var lines = File.ReadAllLines(newIni);
        for (int n = 0; n < lines.Length; n++)
        {
            var m = Regex.Match(lines[n], @"^\s*([a-z_]+)\s*=");
            if (m.Success && old.TryGetValue(m.Groups[1].Value, out var v)) lines[n] = $"{m.Groups[1].Value} = {v}";
        }
        File.WriteAllLines(newIni, lines);
    }

    // ---- Lancement et etat du jeu
    internal static Process Launch(Install i, bool seriesS, LarpRun run, (string key, string value) test)
    {
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -File \"{i.LaunchPs1}\"" + (seriesS ? " -SeriesS" : ""))
        {
            WorkingDirectory = i.Dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (test.key != null) psi.EnvironmentVariables[test.key] = test.value;
        var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (sender, e) => run.AddOutput(e.Data);
        process.ErrorDataReceived += (sender, e) => run.AddOutput(e.Data);
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    // VODKA n'est pas compte : il vit avec son propre launcher, Scarlett ne doit ni le suivre ni le fermer.
    public static Process[] Larps() => Named("larp");
#if TEST
    // Bancs d'essai : seulement les faux programmes du dossier de test, jamais ceux de la vraie installation.
    public static string TestHome => Environment.GetEnvironmentVariable("SCARLETT_TEST_HOME") ?? Path.Combine(Config.Dir, "test-home");
    public static Process[] Named(string name) => Process.GetProcessesByName(name).Where(p =>
    {
        try { return p.MainModule.FileName.StartsWith(TestHome, StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }).ToArray();
#else
    public static Process[] Named(string name) => Process.GetProcessesByName(name);
#endif

    // ---- Preparation des reglages d'une version jamais lancee.
    // larp n'ecrit la liste de ses reglages (settings.ini, avec noms et valeurs possibles) qu'en demarrant le jeu.
    // On le demarre donc dans un dossier temporaire, on le coupe des que le fichier est complet (~2 s, avant
    // toute compilation de shaders), on garde seulement settings.ini et on efface le reste. Les saves de la
    // version ne sont jamais touchees : larp ne voit que le dossier temporaire.
    public static bool Preparing;

    public static async Task<bool> PrepareSettings(Install i, Config c, string vendor)
    {
        if (!NotLaunched(i) || Larps().Length > 0) return false;
        var game = GameDirOf(i);
        if (game == null || CheckGame(game) != null) return false;
        var tmp = Path.Combine(Path.GetTempPath(), "scarlett-preparation-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var data = Path.Combine(tmp, "data");
        Directory.CreateDirectory(data); Directory.CreateDirectory(Path.Combine(tmp, "cache"));
        Preparing = true;
        Process p = null;
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(i.Dir, "bin", "larp.exe"), $"run \"{game}\" --execute")
            {
                WorkingDirectory = i.Dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.EnvironmentVariables["LARP_DATA_DIR"] = data;
            psi.EnvironmentVariables["LARP_CACHE_DIR"] = Path.Combine(tmp, "cache");
            p = Process.Start(psi);
            p.OutputDataReceived += (s, e) => { }; p.ErrorDataReceived += (s, e) => { };
            p.BeginOutputReadLine(); p.BeginErrorReadLine();

            string found = null; long last = -1; int stable = 0;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 30 && !p.HasExited)
            {
                await Task.Delay(250);
                var f = Directory.GetFiles(data, "settings.ini", SearchOption.AllDirectories).FirstOrDefault();
                if (f == null) continue;
                string text; try { text = File.ReadAllText(f); } catch { continue; }
                if (!text.Contains("; Values:")) continue;
                var len = new FileInfo(f).Length;
                if (len == last) stable++; else { stable = 0; last = len; }
                if (stable >= 4) { found = f; break; }
            }
            try { if (!p.HasExited) { p.Kill(); await Task.Run(() => p.WaitForExit(5000)); } } catch { }
            if (found == null) return false;

            // Meme sous-dossier que dans le temporaire (data\<id du jeu>\settings.ini).
            var dest = Path.Combine(i.Dir, "data", found.Substring(data.Length).TrimStart('\\'));
            var before = ReadPictureRaw(dest); // choix faits avant (prereglage ou a la main)
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(found, dest, true);
            if (PresetIds.Contains(c.Preset)) ApplyGraphics(i, c, vendor);
            if (before.Count > 0) WritePicture(dest, before);
            return true;
        }
        catch { try { if (p != null && !p.HasExited) p.Kill(); } catch { } return false; }
        finally
        {
            Preparing = false;
            for (int n = 0; n < 10; n++) { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); break; } catch { await Task.Delay(300); } }
        }
    }

    // Lit la fin du log en cours pour dire ou en est le jeu.
    // Lecture incrementale : seuls les octets ajoutes depuis la derniere fois sont lus.
    // Left/Total : shaders encore a preparer d'apres la ligne "(N being made)" ecrite toutes les 5 s ;
    // L0/T0 : premier releve, pour estimer le temps restant.
    public class LogState
    {
        public string File; public long Pos; public bool Ready; public string Pad;
        public DateTime After = DateTime.MinValue, T0, ReadyAt;
        public int Left = -1, Total, L0 = -1;
    }

    public static void ReadLog(Install i, LogState st)
    {
        var p = Path.Combine(i.LogsDir, "play.log.err");
        if (st.File != p) { st.File = p; st.Pos = 0; st.Ready = false; st.Pad = null; }
        if (!File.Exists(p)) return;
        // Juste apres le clic sur Jouer, c'est encore le journal de la partie d'avant : on l'ignore.
        if (File.GetLastWriteTime(p) < st.After) return;
        try
        {
            using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < st.Pos) { st.Pos = 0; st.Ready = false; st.Pad = null; }
            if (fs.Length == st.Pos) return;
            fs.Seek(st.Pos, SeekOrigin.Begin);
            var buf = new byte[fs.Length - st.Pos];
            int got = fs.Read(buf, 0, buf.Length);
            var nl = Array.LastIndexOf(buf, (byte)'\n', got - 1);
            if (nl < 0) return;
            st.Pos += nl + 1;
            var s = Encoding.UTF8.GetString(buf, 0, nl + 1);
            var made = Regex.Matches(s, @"\((\d+) being made\)");
            if (made.Count > 0 && !st.Ready)
                foreach (Match mm in made)
                {
                    st.Left = int.Parse(mm.Groups[1].Value);
                    if (st.Left > st.Total) st.Total = st.Left;
                    if (st.L0 < 0) { st.L0 = st.Left; st.T0 = DateTime.Now; }
                }
            if (s.Contains("render phases are built") && !st.Ready) { st.Ready = true; st.ReadyAt = DateTime.Now; }
            var m = Regex.Matches(s, @"host pads: connected: (.+?) slot=");
            if (m.Count > 0) st.Pad = m[m.Count - 1].Groups[1].Value;
        }
        catch { }
    }
}

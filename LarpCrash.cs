using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ScarlettLauncher;

internal enum CrashKind
{
    Unknown, DeviceRemoved, DeviceHung, AmdShader, AccessViolation, WaterTarget,
    Aborted, UnsupportedGpu, MissingShaders, BadOptions, GamePath,
    Breakpoint, TextureDatabase, Resolution, SeriesSNative, ArchiveMount, ArchiveCopy, Audio, Watchdog,
    Controls, GreyScreen, WhiteScreen, PhoneAudio, Defender, DisplaySignal, DualSense,
    CustomControls, Cache, WarmManifest, FirstPerson, Shadows, Stutter, SaveMigration, LinuxProton
}

internal sealed class LarpCrash
{
    public CrashKind Kind { get; }
    public int? Code { get; }
    public string Evidence { get; }
    public string VersionDirectory { get; }

    LarpCrash(CrashKind kind, int? code, string evidence, string dir)
    {
        Kind = kind;
        Code = code;
        Evidence = evidence;
        VersionDirectory = dir;
    }

    static readonly Regex ExitLine = new(
        @"(?:\bexit(?:ed)?(?:\s+with)?(?:\s+exit)?(?:\s+code)?(?:\s*[:=]\s*|\s+)|\bExitCode\s*[:=]\s*)(?<code>0x[0-9a-f]{1,8}|-?\d{1,10})\b",
        RegexOptions.IgnoreCase);

    internal static int? ReportedExit(string output)
    {
        var hits = ExitLine.Matches(output);
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            string value = hits[i].Groups["code"].Value;
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (uint.TryParse(value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex))
                    return unchecked((int)hex);
            }
            else if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number)
                && number >= int.MinValue && number <= uint.MaxValue)
                return unchecked((int)number);
        }
        return null;
    }

    static readonly Dictionary<string, CrashKind> Offsets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["3e42541"] = CrashKind.TextureDatabase,
        ["247af2d"] = CrashKind.Resolution,
        ["2219650"] = CrashKind.SeriesSNative,
        ["2237178"] = CrashKind.ArchiveMount,
        ["2237320"] = CrashKind.ArchiveMount,
        ["1ce6e13"] = CrashKind.ArchiveCopy,
        ["29defb1"] = CrashKind.ArchiveCopy,
        ["4dcbc9d"] = CrashKind.Audio,
        ["2215c35"] = CrashKind.Watchdog,
        ["23cf683"] = CrashKind.Watchdog,
    };

    const int Removed = unchecked((int)0x887A0005);
    const int Hung = unchecked((int)0x887A0006);
    const int AccessViolation = unchecked((int)0xC0000005);
    const int Aborted = unchecked((int)0xC0000409);
    const int Breakpoint = unchecked((int)0x80000003);

    internal static LarpCrash Diagnose(string dir, string vendor, int wrapperCode, string output, string play, string crashes)
    {
        var reported = ReportedExit(output) ?? ReportedExit(play);
        int code = wrapperCode != 0 && wrapperCode != 1 ? wrapperCode : reported ?? wrapperCode;
        string runtime = output + "\n" + play;
        string diagnostic = runtime + "\n" + crashes;
        bool Is(string marker) => diagnostic.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0;
        LarpCrash Result(CrashKind kind, string evidence = null, int? inferred = null)
            => new(kind, inferred ?? (code != 0 ? (int?)code : null), evidence, dir);

        if (code == Removed || code == Hung)
            return Result(code == Hung ? CrashKind.DeviceHung : CrashKind.DeviceRemoved);

        var exception = Regex.Matches(crashes, @"(?im)^[^\r\n]*\bunhandled exception\s+0x[0-9a-f]{8}[^\r\n]*(?:\r?\n\s*#0[^\r\n]*)?");
        string latestException = exception.Count == 0 ? "" : exception[exception.Count - 1].Value;
        string latestCrash = exception.Count == 0 ? crashes : crashes.Substring(exception[exception.Count - 1].Index);
        if (code == Breakpoint || (code <= 1 && code >= 0 && latestException.IndexOf("0x80000003", StringComparison.OrdinalIgnoreCase) >= 0))
        {
            var offset = Regex.Match(latestException, @"(?i)larp-image-[0-9a-f]+\.dll\+0x([0-9a-f]+)");
            return offset.Success && Offsets.TryGetValue(offset.Groups[1].Value, out var kind)
                ? Result(kind, "+0x" + offset.Groups[1].Value, Breakpoint)
                : Result(CrashKind.Breakpoint, inferred: Breakpoint);
        }

        if (code == AccessViolation || (code >= 0 && code <= 1 && latestException.IndexOf("0xc0000005", StringComparison.OrdinalIgnoreCase) >= 0))
            return vendor == "amd" && (latestCrash.IndexOf("amdxc64.dll", StringComparison.OrdinalIgnoreCase) >= 0
                || runtime.IndexOf("amdxc64.dll", StringComparison.OrdinalIgnoreCase) >= 0)
                ? Result(CrashKind.AmdShader, "amdxc64.dll", AccessViolation)
                : Result(CrashKind.AccessViolation, inferred: AccessViolation);

        if (Is("WaterTarget: no host copy"))
            return Result(CrashKind.WaterTarget, "WaterTarget");
        if (code == Aborted)
            return Result(CrashKind.Aborted);
        if (code == 78 || Is("host device: unsupported GPU"))
            return Result(CrashKind.UnsupportedGpu, inferred: 78);
        if (code != 0 && Is("host GPU has no mesh shaders"))
            return Result(CrashKind.UnsupportedGpu, "Mesh shaders / Shader Model 6.6");
        if (Is("no replacement shaders: none of these folders exists"))
            return Result(CrashKind.MissingShaders);
        if (Is("options.ini: not an option: game_dir"))
            return Result(CrashKind.BadOptions, "game_dir");
        if (Is("options.ini: not an option") || Is("options.ini: bad") || Is("options.ini: invalid"))
            return Result(CrashKind.BadOptions);
        if (Is("no game-dir.txt") || Is("no game_scarlett_master.exe"))
            return Result(CrashKind.GamePath);
        if (code != 0 && (Is("DXGI_ERROR_DEVICE_HUNG") || Is("0x887A0006")))
            return Result(CrashKind.DeviceHung, inferred: Hung);
        if (code != 0 && (Is("DXGI_ERROR_DEVICE_REMOVED") || Is("0x887A0005")))
            return Result(CrashKind.DeviceRemoved, inferred: Removed);
        if (latestException != "")
            return Result(CrashKind.Unknown);
        return code != 0 ? Result(CrashKind.Unknown) : null;
    }
}

internal sealed class LarpRun
{
    const int TailSize = 128 * 1024;
    readonly string dir;
    readonly string vendor;
    readonly LogTail[] logs;
    readonly StringBuilder output = new();
    public bool ForcedClose { get; set; }
    public string Directory => dir;

    public LarpRun(Install install, string vendor)
    {
        dir = install.Dir;
        this.vendor = vendor;
        logs = new[]
        {
            new LogTail(Path.Combine(install.LogsDir, "play.log")),
            new LogTail(Path.Combine(install.LogsDir, "play.log.err")),
            new LogTail(Path.Combine(install.DataDir, "crashes.log")),
        };
    }

    public void AddOutput(string line)
    {
        if (line == null) return;
        lock (output)
        {
            output.AppendLine(line);
            if (output.Length > TailSize) output.Remove(0, output.Length - TailSize);
        }
    }

    public LarpCrash Finish(Process process)
    {
        if (ForcedClose) return null;
        // WaitForExit also drains the redirected PowerShell output after HasExited is true.
        process.WaitForExit();
        return LarpCrash.Diagnose(dir, vendor, process.ExitCode, output.ToString(),
            logs[0].ReadNew() + "\n" + logs[1].ReadNew(), logs[2].ReadNew());
    }

    sealed class LogTail
    {
        readonly string path;
        readonly long length;
        readonly DateTime lastWrite;
        readonly byte[] boundary;

        public LogTail(string path)
        {
            this.path = path;
            try
            {
                using var file = Open();
                lastWrite = File.GetLastWriteTimeUtc(path);
                length = file.Length;
                boundary = ReadAt(file, Math.Max(0, length - 256), (int)Math.Min(256, length));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public string ReadNew()
        {
            try
            {
                using var file = Open();
                long end = file.Length;
                if (boundary != null && length == end && lastWrite == File.GetLastWriteTimeUtc(path))
                    return "";
                // crashes.log is appended to. The play logs can also be recreated between runs.
                bool appended = boundary != null && end >= length &&
                    boundary.SequenceEqual(ReadAt(file, Math.Max(0, length - boundary.Length), boundary.Length));
                long start = Math.Max(appended ? length : 0, end - TailSize);
                return Encoding.UTF8.GetString(ReadAt(file, start, (int)(end - start)));
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        FileStream Open() => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        static byte[] ReadAt(FileStream file, long start, int count)
        {
            file.Position = start;
            using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
            return reader.ReadBytes(count);
        }
    }
}


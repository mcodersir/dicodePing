using System.ComponentModel;

namespace ServiceLib.Services;

/// <summary>Report permanent loader failures once instead of relaunching an unusable binary hundreds of times.</summary>
public static class NativeLaunchPolicy
{
    private static readonly ConcurrentDictionary<string, string> Failures = new();
    private static string Fingerprint(string path)
    {
        var file = new FileInfo(path); return Path.GetFullPath(path) + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
    }
    public readonly record struct WindowsPeInfo(ushort Machine, ushort MajorOsVersion, ushort MinorOsVersion, ushort MajorSubsystemVersion, ushort MinorSubsystemVersion);

    public static WindowsPeInfo ReadWindowsPeInfo(string path)
    {
        using var stream = File.OpenRead(path); using var reader = new BinaryReader(stream);
        if (stream.Length < 64 || reader.ReadUInt16() != 0x5a4d) throw new InvalidDataException("The connection core is not a valid Windows executable. Reinstall the complete Windows package.");
        stream.Position = 0x3c; var offset = reader.ReadInt32();
        if (offset < 64 || offset > stream.Length - 24) throw new InvalidDataException("The connection core executable is incomplete.");
        stream.Position = offset; if (reader.ReadUInt32() != 0x00004550) throw new InvalidDataException("The connection core executable is damaged.");
        var machine = reader.ReadUInt16(); if (machine is not (0x014c or 0x8664 or 0xaa64)) throw new InvalidDataException("Unsupported Windows executable architecture.");
        var optionalHeaderStart = offset + 24L;
        if (optionalHeaderStart + 52 > stream.Length) throw new InvalidDataException("The connection core executable header is incomplete.");
        stream.Position = optionalHeaderStart + 40;
        var majorOs = reader.ReadUInt16();
        var minorOs = reader.ReadUInt16();
        stream.Position = optionalHeaderStart + 48;
        var majorSub = reader.ReadUInt16();
        var minorSub = reader.ReadUInt16();
        return new WindowsPeInfo(machine, majorOs, minorOs, majorSub, minorSub);
    }

    public static ushort ReadWindowsMachine(string path) => ReadWindowsPeInfo(path).Machine;

    public static bool IsLegacyWindowsCoreSupported(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        if (name is not ("sing-box.exe" or "sing-box-client.exe"))
            return false;
        try
        {
            var pe = ReadWindowsPeInfo(path);
            if (pe.MajorOsVersion >= 10 || pe.MajorSubsystemVersion >= 10)
                return false;
            // On Windows 7/8/8.1 x86, the standard sing-box binary is built with legacy-windows-7.
            // On Windows 7/8/8.1 x64, require either x86 (WOW64) or the staged legacy x64 binary.
            if (pe.Machine == 0x014c)
                return true;
            var parentDir = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
            return string.Equals(parentDir, "legacy", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void Validate(string path)
    {
        if (Failures.TryGetValue(Fingerprint(path), out var message)) throw new InvalidOperationException(message);
        if (!OperatingSystem.IsWindows()) return;
        var pe = ReadWindowsPeInfo(path);
        var machine = pe.Machine;
        if ((machine == 0x8664 && RuntimeInformation.OSArchitecture == Architecture.X86) || (machine == 0xaa64 && RuntimeInformation.OSArchitecture != Architecture.Arm64))
            throw new PlatformNotSupportedException("The connection core architecture does not match this Windows installation.");
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            if (IsLegacyWindowsCoreSupported(path))
                return;
            throw new PlatformNotSupportedException("This connection helper requires Windows 10 or newer. On Windows 7 SP1 and Windows 8.1, select the standard connection core (sing-box) in System Proxy mode.");
        }
    }
    public static bool RecordLoaderFailure(string path, Exception error)
    {
        if (error is not Win32Exception { NativeErrorCode: 127 or 193 or 216 }) return false;
        var message = OperatingSystem.IsWindowsVersionAtLeast(10)
            ? "Windows rejected the connection core (invalid or incompatible executable). Reinstall the complete package and check whether security software quarantined a file."
            : "This executable could not load on Windows 7/8.1. Use the legacy sing-box compatibility core in System Proxy mode.";
        Failures[Fingerprint(path)] = message; return true;
    }
}

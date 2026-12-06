# Windows QA only. Reads the current-user WinINet LAN options without opening a
# session, calling InternetSetOption, writing the registry, or contacting a proxy.
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne [Runtime.InteropServices.Architecture]::X64) { throw 'Windows x64 observation required' }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class DicodeWinInetLanObservation
{
    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList {
        public uint Size;
        public IntPtr Connection;
        public uint Count;
        public uint ErrorOption;
        public IntPtr Options;
    }
    [StructLayout(LayoutKind.Explicit)]
    private struct OptionValue {
        [FieldOffset(0)] public uint Flags;
        [FieldOffset(0)] public IntPtr StringPointer;
        [FieldOffset(0)] public System.Runtime.InteropServices.ComTypes.FILETIME FileTime;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Option {
        public uint Id;
        public OptionValue Value;
    }
    [DllImport("wininet.dll", EntryPoint = "InternetQueryOptionW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InternetQueryOption(IntPtr internet, uint option, ref OptionList buffer, ref uint bytes);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalFree(IntPtr pointer);

    private sealed class Snapshot {
        public uint Flags;
        public string Server;
        public string Bypass;
        public string Pac;
        public bool SameAs(Snapshot other) {
            return Flags == other.Flags && Server == other.Server && Bypass == other.Bypass && Pac == other.Pac;
        }
    }

    private static Snapshot Query(uint flagsOption, bool includeStrings, out int nativeError)
    {
        uint[] options = includeStrings ? new uint[] { flagsOption, 2, 3, 4 } : new uint[] { flagsOption };
        int size = Marshal.SizeOf(typeof(Option));
        IntPtr optionBuffer = Marshal.AllocHGlobal(checked(size * options.Length));
        var strings = new IntPtr[3];
        try {
            for (int i = 0; i < options.Length; i++)
                Marshal.StructureToPtr(new Option { Id = options[i] }, IntPtr.Add(optionBuffer, size * i), false);

            uint length = (uint)Marshal.SizeOf(typeof(OptionList));
            var list = new OptionList { Size = length, Connection = IntPtr.Zero,
                                        Count = (uint)options.Length, Options = optionBuffer };
            bool success = InternetQueryOption(IntPtr.Zero, 75, ref list, ref length);
            nativeError = success ? 0 : Marshal.GetLastWin32Error();
            // The buffers are initially zero, and WinINet owns allocation of string values.
            // Collect any populated pointers before interpreting success or reading strings.
            for (int i = 1; i < options.Length; i++)
                strings[i - 1] = Marshal.PtrToStructure<Option>(IntPtr.Add(optionBuffer, size * i)).Value.StringPointer;
            if (!success) return null;
            uint flags = Marshal.PtrToStructure<Option>(optionBuffer).Value.Flags;
            return new Snapshot {
                Flags = flags,
                Server = Marshal.PtrToStringUni(strings[0]),
                Bypass = Marshal.PtrToStringUni(strings[1]),
                Pac = Marshal.PtrToStringUni(strings[2])
            };
        }
        finally {
            for (int i = 0; i < strings.Length; i++)
                if (strings[i] != IntPtr.Zero && Array.IndexOf(strings, strings[i]) == i) GlobalFree(strings[i]);
            Marshal.FreeHGlobal(optionBuffer);
        }
    }

    public static string Observe()
    {
        // Positive structural check for the x64 ABI used by this runner.
        if (Marshal.SizeOf(typeof(OptionList)) != 32 || Marshal.SizeOf(typeof(Option)) != 16)
            throw new InvalidOperationException("Unexpected WinINet x64 ABI.");
        int error;
        Snapshot first = Query(1, true, out error); // Runtime flags and LAN proxy/PAC/bypass strings.
        if (first == null) throw new InvalidOperationException("First WinINet LAN query failed: " + error);
        Snapshot ui = Query(10, false, out int uiError); // Optional UI flags, not a proxy request.
        Snapshot second = Query(1, true, out error);
        if (second == null) throw new InvalidOperationException("Second WinINet LAN query failed: " + error);
        if (!first.SameAs(second)) throw new InvalidOperationException("WinINet LAN snapshot changed during observation.");
        // Do not print addresses, PAC URLs, bypass strings or their digests.
        return "PASS two matching read-only WinINet LAN snapshots; flagsUi=" +
               (ui == null ? "unavailable (" + uiError + ")" : (ui.Flags == first.Flags ? "matches" : "differs"));
    }
}
'@
[DicodeWinInetLanObservation]::Observe()

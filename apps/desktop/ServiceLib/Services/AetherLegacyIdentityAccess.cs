using Microsoft.Win32.SafeHandles;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ServiceLib.Services;

/// <summary>Repair only the known protected ACL shape written by Aether 2.5.0-2.5.2.</summary>
internal static class AetherLegacyIdentityAccess
{
    internal static void TryRepair(string path)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            if (!Utils.IsAdministrator()) return;
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not { } user) return;
            var file = new FileInfo(path);
            if (!file.Exists || !IsManagedName(file.Name) || HasReparseAncestor(file))
                return;
            // The portable configuration can be in a shared location. Only
            // repair within a directory actually owned by this user.
            if (file.Directory is not { } directory ||
                !user.Equals(directory.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))))
                return;
            // Keep the handle open exclusively while inspecting and changing
            // the ACL; do not follow a hard link to an unrelated protected file.
            const uint genericRead = 0x80000000, writeDac = 0x00040000, openExisting = 3, openReparsePoint = 0x00200000;
            using var handle = CreateFileW(file.FullName, genericRead | writeDac, 0, IntPtr.Zero,
                openExisting, openReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) || info.NumberOfLinks != 1
                || (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
                return;
            using var stream = new FileStream(handle, FileAccess.Read);
            var security = stream.GetAccessControl();
            if (!CanRepair(security, user)) return;
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.Modify, AccessControlType.Allow));
            stream.SetAccessControl(security);
        }
        // FAT/exFAT and other file systems may not implement Windows ACL APIs.
        // Leave the original permissions intact and do not interrupt core startup.
        catch (Exception ex)
        {
            Logging.SaveLog($"Aether identity permission repair failed ({ex.GetType().Name}).");
        }
    }

    private static bool IsManagedName(string name) =>
        name is "aether-wg-identity.toml" or "aether-masque-identity.toml"
            or "aether-gool-identity.toml" or "aether-mim-identity.toml";

    private static bool HasReparseAncestor(FileInfo file)
    {
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        for (var directory = file.Directory; directory != null; directory = directory.Parent)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        }
        return false;
    }

    [SupportedOSPlatform("windows")]
    internal static bool CanRepair(FileSecurity security, SecurityIdentifier user)
    {
        if (!security.AreAccessRulesProtected) return false;
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        if (admins.Equals(user) || system.Equals(user) || !admins.Equals(security.GetOwner(typeof(SecurityIdentifier)))) return false;
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .OfType<FileSystemAccessRule>().ToArray();
        // An unknown principal, inherited rule, deny, or existing user grant is
        // not the old core's ACL shape. Never replace or broaden such an ACL.
        return rules.Length > 0 && rules.Any(rule => admins.Equals(rule.IdentityReference))
            && rules.All(rule => !rule.IsInherited && rule.AccessControlType == AccessControlType.Allow
                && (admins.Equals(rule.IdentityReference) || system.Equals(rule.IdentityReference)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoByHandle
    {
        internal uint Attributes, CreateLow, CreateHigh, OpenLow, OpenHigh, WriteLow, WriteHigh,
            VolumeSerial, SizeHigh, SizeLow, NumberOfLinks, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoByHandle info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
        IntPtr securityAttributes, uint creationDisposition, uint flags, IntPtr template);
}

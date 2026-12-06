using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

if (args.Length != 4 || !OperatingSystem.IsWindows())
    return 2;

var cls = "ServiceLib.Services.FoxAutomaticWindowsWarpActivation";
var local = Path.GetFullPath(args[3]);
using (var file = File.OpenRead(local))
{
    if (!Convert.ToHexString(SHA256.HashData(file)).Equals(args[1], StringComparison.OrdinalIgnoreCase))
        return 3;
}
using var embedded = File.OpenRead(local);
var library = AssemblyLoadContext.Default.LoadFromStream(embedded);
var pins = library.GetCustomAttributes<AssemblyMetadataAttribute>()
    .Where(m => m.Key == "DicodeFoxOwnedProviderSha256").ToArray();
if (pins.Length != 1 || pins[0].Value != args[0])
    return 4;

// Call only the actual read-only package admission method. No app entrypoint,
// preparation, interface, provider or enrollment operation is executed.
var binding = library.GetType(cls, throwOnError: true)!
    .GetMethod("ReadEnrollmentPackage", BindingFlags.Static | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("The read-only package admission method was not found");
var found = binding.Invoke(null, null);
if (args[2] == "accept")
    return found is not null ? 0 : 5;
if (args[2] == "reject")
    return found is null ? 0 : 6;
return 2;

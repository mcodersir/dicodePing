#Requires -Version 7.4
<#
.SYNOPSIS
  Qualify one pinned Windows x64 installer -> optimized candidate in-place upgrade.
.DESCRIPTION
  Run one baseline per fresh disposable GitHub-hosted Windows job. Baseline release bytes
  use reviewed GitHub release asset SHA-256 pins; both candidate files use the exact
  digests computed by the same trusted build job. No app, real account, profile server,
  or installer uninstall is launched. The candidate must overwrite the same path.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('5.0.2', '5.1.0', '5.1.1', '5.1.2', '5.1.3', '5.1.4', '5.1.95')][string] $BaselineVersion,
    [ValidateSet('5.1.3', '5.1.4', '5.1.5', '5.1.9', '5.1.91', '5.1.92', '5.1.93', '5.1.94', '5.1.95', '5.1.96', '5.1.97')][string] $CandidateVersion = '5.1.3',
    [Parameter(Mandatory)][string] $CandidateInstaller,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string] $CandidateInstallerSha256,
    [Parameter(Mandatory)][string] $CandidatePortable,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string] $CandidatePortableSha256,
    [switch] $EnableDisposableRunner
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not ($IsWindows -and $EnableDisposableRunner -and
          $env:GITHUB_ACTIONS -ceq 'true' -and $env:RUNNER_ENVIRONMENT -ceq 'github-hosted' -and
          $env:GITHUB_REPOSITORY -ieq 'mcodersir/dicodePing')) {
    throw 'Windows upgrade proof runs only with explicit opt-in on a disposable GitHub-hosted Windows job for mcodersir/dicodePing.'
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    if (-not ([Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))) {
        throw 'Use an already elevated disposable Windows job; this script never requests elevation.'
    }
} finally { $identity.Dispose() }

$version = $CandidateVersion
if ([version]$BaselineVersion -ge [version]$version) { throw 'Baseline must be older than the candidate.' }
$baselineTag = if ($BaselineVersion -ceq '5.1.3') { 'v5.1.3-rc.1' } else { "v$BaselineVersion" }
$baselinePins = @{
    '5.0.2' = '403e1cd83aac5baa5472470481eb296ea2f7b777c94587157a15c3daf9d6ffd3'
    '5.1.0' = '6a9bbd89fb3c3686f42a53ac29381c286cf1a253d60a96bf7701930fa973335a'
    '5.1.1' = '0d29b23607ee3c066bec9afc2c0d374c319b182d77b693e80f27a55f803c3b8e'
    '5.1.2' = 'baf08b2d0aec78b48a9b6124a9cae6808d30db3b47c379db57b1db6e08e7f495'
    '5.1.3' = 'b5076af8f257a6977ecdeaee64a4d17d4d07f02b432ab142be1fe24d9e1ab744'
    '5.1.4' = '71a11e53dcdfb7dfde47f03905e29cce753aa3bab25df72fa58c6d17ed677d5a'
    '5.1.95' = '370f2ac2b885c34de0b57f81e2064d811105d81428a057f7a92a006823443941'
}
$fixture = [Guid]::NewGuid().ToString('N')
$runner = Get-Item -LiteralPath $env:RUNNER_TEMP
if (-not $runner.PSIsContainer -or $runner.FullName -notmatch '^[A-Za-z]:\\' -or
    ($runner.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Runner temp must be a physical local directory.'
}
$work = Join-Path $runner.FullName "dicode-upgrade-$fixture"
$installRoot = Join-Path $work 'installed'
$userRoot = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'DicodePing'
$uninstallKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{4B2D3F4A-2204-4F7C-B2C0-7B6606B587B2}_is1'
if ((Test-Path -LiteralPath $userRoot) -or (Test-Path -LiteralPath $uninstallKey)) {
    throw 'Existing DicodePing state detected; run each baseline in its own fresh job, before any other install.'
}
$null = New-Item -ItemType Directory -Path $work

function Assert-Asset([string] $Path, [string] $Name, [string] $Hash) {
    $file = Get-Item -LiteralPath $Path
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $file.Name -cne $Name -or $file.Length -le 0 -or $file.Length -ge 400MB) { throw "Unexpected asset: $Name" }
    if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ine $Hash) { throw "SHA-256 mismatch: $Name" }
    return $file.FullName
}

function Install-Verified([string] $Artifact, [string] $Name, [string] $Hash, [string] $LogName) {
    $asset = Assert-Asset $Artifact $Name $Hash
    $log = Join-Path $work $LogName
    # Inno [Run] entries with skipifsilent are not executed. No manual app
    # start or elevation occurs, and a requested system restart is suppressed.
    $arguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /MERGETASKS="!desktopicon"' +
        " /DIR=`"$installRoot`" /LOG=`"$log`""
    $process = Start-Process -FilePath $asset -ArgumentList $arguments -PassThru
    try {
        if (-not $process.WaitForExit(360000)) {
            $process.Kill($true)
            throw "Installer did not exit within six minutes ($LogName)."
        }
        if ($process.ExitCode -ne 0) { throw "Installer exit code $($process.ExitCode) ($LogName)." }
    } finally { $process.Dispose() }
}

function Assert-Installed([string] $Expected) {
    $binary = Get-Item -LiteralPath (Join-Path $installRoot 'DicodePing.exe')
    if ($binary.VersionInfo.ProductVersion -notmatch ('^' + [regex]::Escape($Expected) + '(?:[.+-]|$)')) {
        throw "Installed executable has an unexpected version for $Expected."
    }
    $registered = Get-ItemProperty -LiteralPath $uninstallKey
    if ([IO.Path]::TrimEndingDirectorySeparator($registered.InstallLocation) -ine $installRoot -or
        $registered.DisplayVersion -ne $Expected) { throw "The common Inno AppId does not identify $Expected at the expected path." }
}

$previousName = "DicodePing-$BaselineVersion-windows-x64-installer.exe"
$installerName = "DicodePing-$version-windows-x64-installer.exe"
$portableName = "DicodePing-$version-windows-x64-portable.zip"
$portable = Assert-Asset $CandidatePortable $portableName $CandidatePortableSha256
$candidate = Assert-Asset $CandidateInstaller $installerName $CandidateInstallerSha256
$candidateHere = Join-Path $work $installerName
Copy-Item -LiteralPath $candidate -Destination $candidateHere
$previous = Join-Path $work $previousName
$officialUrl = "https://github.com/mcodersir/dicodePing/releases/download/$baselineTag/$previousName"
Invoke-WebRequest -Uri $officialUrl -OutFile $previous -MaximumRedirection 5 -TimeoutSec 300

$required = @('DicodePing.exe', 'AmazTool.exe', 'wintun.dll', 'bin/xray/wintun.dll', 'bin/xray/LICENSE-Wintun',
    'bin/xray/xray.exe', 'bin/sing_box/sing-box.exe', 'bin/fox/dicode-fox.exe',
    'bin/geosite.dat', 'bin/geoip.dat', 'runtime-versions.json')
if ([version]$version -ge [version]'5.1.9') {
    $required += @('bin/usque/usque.exe', 'bin/aether/aether.exe')
}
$optionalFolders = if ([version]$version -ge [version]'5.1.9') { @('mihomo') } else { @('aether', 'mihomo') }
$optionalPattern = if ([version]$version -ge [version]'5.1.9') { '^bin/mihomo(/|$)' } else { '^bin/(aether|mihomo)(/|$)' }
$portableEntries = @{}
$zip = [IO.Compression.ZipFile]::OpenRead($portable)
try {
    $index = [Collections.Generic.Dictionary[string,IO.Compression.ZipArchiveEntry]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $zip.Entries) {
        $entryPath = $entry.FullName.Replace('\', '/')
        if ($entryPath -match '(^/|^[A-Za-z]:|(^|/)\.\.(/|$))') { throw 'Unsafe path in candidate ZIP.' }
        if ($entryPath -imatch $optionalPattern) { throw 'Candidate optimized ZIP still bundles optional cores.' }
        if (-not $index.TryAdd($entryPath, $entry)) { throw 'Duplicate candidate ZIP entry.' }
    }
    # If approved WARP is part of this package, ensure the installer ships the same files too.
    $hasProvider = $index.ContainsKey('bin/fox/dicode-fox-owned-provider.exe')
    $hasPin = $index.ContainsKey('bin/fox/owned-warp.sha256')
    if ($hasProvider -ne $hasPin) { throw 'Incomplete WARP payload in candidate ZIP.' }
    if ($hasProvider) { $required += @('bin/fox/dicode-fox-owned-provider.exe', 'bin/fox/owned-warp.sha256') }
    foreach ($name in $required) {
        if (-not $index.ContainsKey($name) -or $index[$name].Length -le 0) { throw "Missing essential candidate ZIP entry: $name" }
        $stream = $index[$name].Open()
        try { $portableEntries[$name] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }

Install-Verified $previous $previousName ($baselinePins[$BaselineVersion]) 'baseline-install.log'
Assert-Installed $BaselineVersion

# The OS's SQLite creates an actual profile DB file at the normal application
# path. No imported live account/profile, config URL, or credentials are used.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DicodeUpgradeSqlite
{
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    static extern void sqlite3_free(IntPtr ptr);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Result(IntPtr arg, int columns, IntPtr values, IntPtr names);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, Result result, IntPtr context, out IntPtr error);
    public static string Execute(string path, string sql, bool write)
    {
        IntPtr db = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out db, write ? 6 : 1, IntPtr.Zero) != 0) throw new InvalidOperationException("Fixture database open failed.");
            string value = null;
            Result capture = (arg, columns, values, names) => { if (columns > 0) value = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(values)); return 0; };
            IntPtr error;
            int rc = sqlite3_exec(db, sql, capture, IntPtr.Zero, out error);
            if (error != IntPtr.Zero) sqlite3_free(error);
            if (rc != 0) throw new InvalidOperationException("Fixture database SQL failed.");
            return value;
        }
        finally { if (db != IntPtr.Zero) sqlite3_close(db); }
    }
}
'@
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$utf8 = [Text.UTF8Encoding]::new($false)
$markers = @{}
function Write-ProfileAndSettings([string] $DataRoot) {
    $config = Join-Path $DataRoot 'guiConfigs'
    $null = New-Item -ItemType Directory -Path $config -Force
    $settings = Join-Path $config 'DicodePingConfig.json'
    $database = Join-Path $config 'guiNDB.db'
    if ((Test-Path -LiteralPath $settings) -or (Test-Path -LiteralPath $database)) { throw 'Unexpected non-fixture profile state.' }
    $settingsText = @{
        IndexId = $fixture
        CoreBasicItem = @{ LogEnabled = $true; Loglevel = 'warning' }
        UiItem = @{ CurrentLanguage = 'fa-IR'; CurrentFontSize = 17 }
    } | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText($settings, $settingsText, $utf8)
    $null = [DicodeUpgradeSqlite]::Execute($database, "CREATE TABLE ProfileItem (IndexId varchar PRIMARY KEY, ConfigType integer, ConfigVersion integer, Address varchar, Port integer, Remarks varchar); INSERT INTO ProfileItem VALUES ('$fixture',4,4,'127.0.0.1',9,'upgrade-fixture-$fixture');", $true)
    $markers[$settings] = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
    $markers[$database] = (Get-FileHash -LiteralPath $database -Algorithm SHA256).Hash
}
# Cover both supported desktop data roots: the install-dir settings/profile and
# the per-user local-appdata settings/profile. Fox's default vault is per-user.
Write-ProfileAndSettings $installRoot
Write-ProfileAndSettings $userRoot
$vaultDir = Join-Path $userRoot 'FoxAccounts'
$null = New-Item -ItemType Directory -Path $vaultDir
$vault = Join-Path $vaultDir 'accounts.enc'
$sample = '[{"Id":"' + $fixture + '","Country":"REC","State":{"email":"fixture@example.invalid"},"Info":{}}]'
[byte[]] $cipher = [Security.Cryptography.ProtectedData]::Protect($utf8.GetBytes($sample), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
[IO.File]::WriteAllBytes($vault, [byte[]] (@(1) + $cipher))
$markers[$vault] = (Get-FileHash -LiteralPath $vault -Algorithm SHA256).Hash

function Get-OptionalInventory {
    $inventory = @{}
    foreach ($name in $optionalFolders) {
        $folder = Join-Path $installRoot "bin/$name"
        if (Test-Path -LiteralPath $folder) {
            $inventory["$name/"] = '<directory>'
            foreach ($file in Get-ChildItem -LiteralPath $folder -File -Recurse -Force) {
                if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected optional core reparse point.' }
                $inventory[[IO.Path]::GetRelativePath($installRoot, $file.FullName)] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            }
        }
    }
    return $inventory
}
foreach ($name in $optionalFolders) {
    $folder = Join-Path $installRoot "bin/$name"
    if (Test-Path -LiteralPath $folder) {
        [IO.File]::WriteAllText((Join-Path $folder 'fixture-user-note.txt'), $fixture, $utf8)
    }
}
$oldOptional = Get-OptionalInventory

# Upgrade the original physical directory with the same app id. No uninstall.
Install-Verified $candidateHere $installerName $CandidateInstallerSha256 'candidate-install.log'
Assert-Installed $version
foreach ($name in $required) {
    $path = Join-Path $installRoot $name
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $portableEntries[$name]) {
        throw "Candidate installed payload does not match the optimized ZIP: $name"
    }
}
foreach ($item in $markers.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath $item.Key -Algorithm SHA256).Hash -cne $item.Value) {
        throw "Upgrade changed seeded data: $([IO.Path]::GetFileName($item.Key))"
    }
}
foreach ($rootPath in @($installRoot, $userRoot)) {
    $config = Join-Path $rootPath 'guiConfigs'
    $settings = Get-Content -LiteralPath (Join-Path $config 'DicodePingConfig.json') -Raw | ConvertFrom-Json
    if ($settings.IndexId -cne $fixture -or $settings.UiItem.CurrentLanguage -cne 'fa-IR' -or $settings.UiItem.CurrentFontSize -ne 17) {
        throw 'Upgrade did not preserve the profile selection and preferences.'
    }
    $database = Join-Path $config 'guiNDB.db'
    if ([DicodeUpgradeSqlite]::Execute($database, 'PRAGMA integrity_check;', $false) -cne 'ok' -or
        [DicodeUpgradeSqlite]::Execute($database, "SELECT Remarks FROM ProfileItem WHERE IndexId='$fixture';", $false) -cne "upgrade-fixture-$fixture") {
        throw 'The previously selected offline profile is unreadable after install.'
    }
}
$vaultBytes = [IO.File]::ReadAllBytes($vault)
if ($vaultBytes[0] -ne 1 -or $utf8.GetString([Security.Cryptography.ProtectedData]::Unprotect(
    $vaultBytes[1..($vaultBytes.Length - 1)], $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)) -cne $sample) {
    throw 'The seeded same-user Fox vault failed to decrypt after upgrade.'
}
$newOptional = Get-OptionalInventory
if ($oldOptional.Count -ne $newOptional.Count) { throw 'Upgrade added or removed pre-existing optional runtime entries.' }
foreach ($item in $oldOptional.GetEnumerator()) {
    if (-not $newOptional.ContainsKey($item.Key) -or $newOptional[$item.Key] -cne $item.Value) {
        throw 'Upgrade changed an optional engine or its user-owned data.'
    }
}
Write-Output "PASS $BaselineVersion -> $version in-place Windows installer, matching optimized payload, both settings/profile stores, same-user encrypted Fox vault, unchanged optional cores."

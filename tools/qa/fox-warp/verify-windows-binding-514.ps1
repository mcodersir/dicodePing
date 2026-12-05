# Windows CI only. No app, provider, or identity/network operation is invoked.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$r = $env:DICODE_WARP_BINDING_ROOT
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    -not $r -or (Split-Path $r -Parent) -ne $env:RUNNER_TEMP -or
    (Split-Path $r -Leaf) -cnotmatch '^dicode-warp-binding-514-[0-9a-f]{32}$') {
    throw 'The Windows package probe requires the exact disposable hosted lane'
}
$install = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'DicodePing'
$uninstaller = Join-Path $install 'unins000.exe'
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{4B2D3F4A-2204-4F7C-B2C0-7B6606B587B2}_is1'
if ((Test-Path -LiteralPath $key) -or (Test-Path -LiteralPath $install) -or (Get-Process DicodePing -ErrorAction SilentlyContinue)) {
    throw 'Refusing to touch an existing DicodePing installation'
}

$recipe = Join-Path $env:GITHUB_WORKSPACE '.github/installer/DicodePing.iss'
$expectedRecipe = '946a8f7210e33dd98ee885a6a9474cb78e54fac9'
if ((git rev-parse 'HEAD:.github/installer/DicodePing.iss') -cne $expectedRecipe) {
    throw 'The previously reviewed Inno recipe changed'
}
git diff --quiet HEAD -- .github/installer/DicodePing.iss
$contents = Get-Content -LiteralPath $recipe -Raw
# Refuse to execute a changed recipe that could launch anything in silent mode.
$sections = [regex]::Matches($contents, '(?m)^\s*\[([^\]\r\n]+)\]\s*$')
$expected = @('Setup','InstallDelete','Files','Icons','Tasks','Run')
if ((@($sections | ForEach-Object { $_.Groups[1].Value }) -join ',') -cne ($expected -join ',')) {
    throw 'Unexpected installer section; silent-start guarantee needs review'
}
$run = [regex]::Split($contents, '(?m)^\[Run\][ \t]*\r?\n')
if ($run.Count -ne 2 -or $run[1].Trim() -cne
    'Filename: "{app}\{#MyAppExeName}"; Description: "Launch DicodePing"; Flags: nowait postinstall skipifsilent shellexec; Verb: "runas"') {
    throw 'The only application launch must be the normal post-install, non-silent option'
}
if ($contents -match '(?im)^\s*#(?:include|file)\b' -or
    $contents -notmatch '(?m)^DefaultDirName=\{autopf\}\\DicodePing\r?$') {
    throw 'Installer is not the reviewed default-path recipe'
}

$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'
if (!(Test-Path -LiteralPath $iscc)) { choco install innosetup --no-progress --yes }
if (!(Test-Path -LiteralPath $iscc)) { throw 'Inno compiler unavailable' }
$archiveTree = Join-Path $r 'qa-roundtrip'
& $iscc /DMyAppVersion=5.1.4 "/DMySourceDir=$archiveTree" "/O$r" /FDicodePing-QA-ONLY-WARP-BINDING-514 $recipe
$setup = Join-Path $r 'DicodePing-QA-ONLY-WARP-BINDING-514.exe'
$probeSource = Join-Path $r 'probe-source'
$probeOutput = Join-Path $r 'probe-output'
dotnet new console -f net10.0 --no-restore --name DicodeWarpBindingProof -o $probeSource
Copy-Item "$env:GITHUB_WORKSPACE/tools/qa/fox-warp/WindowsBinding514.cs" "$probeSource/Program.cs" -Force
dotnet publish "$probeSource/DicodeWarpBindingProof.csproj" -c Release -o $probeOutput -p:UseAppHost=false
$helper = Join-Path $env:GITHUB_WORKSPACE 'tools/qa/fox-warp/windows-binding-514.py'
$embedded = Join-Path $r 'probe-servicelib.dll'
function Extract-Library([string]$Path) {
    python $helper $r (Join-Path $Path 'DicodePing.exe') extract
}
function Check-Pin([string]$Path, [string]$Kind) {
    $app = Join-Path $Path 'DicodePing.exe'
    if ((Get-FileHash $app -Algorithm SHA256).Hash -cne $appDigest) { throw 'Installed or staged single-file bytes changed' }
    Extract-Library $Path
    Copy-Item "$probeOutput/*" $Path -Force
    dotnet (Join-Path $Path 'DicodeWarpBindingProof.dll') $pin $assemblyDigest $Kind $embedded
}
function Run-QuietSetup([string]$Path) {
    $result = Start-Process -FilePath $Path -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -Wait -PassThru
    if ($result.ExitCode -ne 0) { throw 'The disposable installer operation failed' }
}

$pin = (Get-FileHash "$archiveTree/bin/fox/dicode-fox-owned-provider.exe" -Algorithm SHA256).Hash.ToLowerInvariant()
$appDigest = (Get-FileHash "$archiveTree/DicodePing.exe" -Algorithm SHA256).Hash
Extract-Library $archiveTree
$assemblyDigest = (Get-FileHash $embedded -Algorithm SHA256).Hash
Check-Pin $archiveTree reject
try {
    Run-QuietSetup $setup
    if (!(Test-Path -LiteralPath $uninstaller -PathType Leaf) -or
        (Get-ItemPropertyValue -LiteralPath $key -Name InstallLocation).TrimEnd('\') -ne $install) {
        throw 'Genuinely registered default Program Files install not found'
    }
    if (Get-Process DicodePing -ErrorAction SilentlyContinue) { throw 'The app unexpectedly launched' }
    $app = Get-Item -LiteralPath (Join-Path $install 'DicodePing.exe')
    if ($app.VersionInfo.ProductVersion -notmatch '^5\.1\.4(?:$|\+)') { throw 'Installed app version mismatch' }
    Check-Pin $install accept
    $sidecar = Join-Path $install 'bin/fox/owned-warp.sha256'
    $provider = Join-Path $install 'bin/fox/dicode-fox-owned-provider.exe'
    $original = [System.IO.File]::ReadAllBytes($sidecar)
    try {
        $altered = [byte[]]$original.Clone()
        $altered[0] = if ($altered[0] -eq 48) { 49 } else { 48 }
        [System.IO.File]::WriteAllBytes($sidecar, $altered)
        Check-Pin $install reject
    } finally { [System.IO.File]::WriteAllBytes($sidecar, $original) }
    try {
        [System.IO.File]::WriteAllBytes($provider, [byte[]]@(1, 2, 3))
        Check-Pin $install reject
    } finally { Copy-Item "$archiveTree/bin/fox/dicode-fox-owned-provider.exe" $provider -Force }
    Check-Pin $install accept
    Write-Output 'PASS Windows 5.1.4 package binding: genuine silent install accepted; portable, modified sidecar and modified provider rejected'
} finally {
    if (Test-Path -LiteralPath $uninstaller -PathType Leaf) {
        Get-ChildItem -LiteralPath $install -File -Filter 'DicodeWarpBindingProof.*' | Remove-Item -Force
        Run-QuietSetup $uninstaller
    }
}
if ((Test-Path -LiteralPath $key) -or (Test-Path -LiteralPath $install)) { throw 'Disposable installation cleanup incomplete' }

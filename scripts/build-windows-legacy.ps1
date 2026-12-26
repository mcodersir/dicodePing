[CmdletBinding()]
param(
    [string]$Downloads,[string]$Output,[string]$FoxArtifacts,
    [ValidateSet('x86','x64')][string[]]$Architectures=@('x86','x64'),
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$AppVersion='5.1.96',
    [switch]$CreateReleaseArchives
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
if(!$Downloads){$Downloads=Join-Path $root '.build-check\legacy\downloads'}
if(!$Output){$Output=Join-Path $root '.build-check\legacy\artifacts'}
New-Item -ItemType Directory -Force -Path $Downloads,$Output|Out-Null
$Output=(Resolve-Path -LiteralPath $Output).Path
$Downloads=(Resolve-Path -LiteralPath $Downloads).Path
$Architectures=@($Architectures|Sort-Object -Unique)
if($CreateReleaseArchives -and (!$FoxArtifacts -or $Architectures.Count -ne 2)){throw 'Production Legacy packages require both architectures and verified Fox helper artifacts.'}
$numeric=[version]$AppVersion
if($numeric.Major -gt 65535 -or $numeric.Minor -gt 65535 -or $numeric.Build -gt 65535){throw 'Version components exceed PE metadata limits'}
$src=Join-Path $root 'apps\desktop-legacy'
$compiler="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if(!(Test-Path -LiteralPath $compiler)){throw 'Install .NET Framework 4.8 on the build machine.'}
$runtime=Split-Path $compiler
$release=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full').Release
if($release -lt 528040){throw '.NET Framework 4.8 required'}
$pins=(Get-Content (Join-Path $root 'scripts\runtime-pins-5.1.9.json') -Raw|ConvertFrom-Json).singbox
Add-Type -AssemblyName System.IO.Compression.FileSystem
function AssertMachine([string]$file,[int]$expected){
    $stream=[IO.File]::OpenRead($file)
    try{
        $r=[IO.BinaryReader]::new($stream)
        if($r.ReadUInt16() -ne 0x5a4d){throw 'Not PE'}
        $stream.Position=0x3c;$offset=$r.ReadUInt32();$stream.Position=$offset
        if($r.ReadUInt32() -ne 0x4550 -or $r.ReadUInt16() -ne $expected){throw "Architecture mismatch: $file"}
        $stream.Position=$offset+24+40; $osMajor=$r.ReadUInt16();$osMinor=$r.ReadUInt16()
        $stream.Position=$offset+24+48; $subMajor=$r.ReadUInt16();$subMinor=$r.ReadUInt16()
        if($osMajor -gt 6 -or ($osMajor -eq 6 -and $osMinor -gt 1) -or $subMajor -gt 6 -or ($subMajor -eq 6 -and $subMinor -gt 1)){throw "PE minimum exceeds Win7: $file OS $osMajor.$osMinor subsystem $subMajor.$subMinor"}
    }finally{$stream.Dispose()}
}
function TestLegacy([string]$target,[string]$arch){
    foreach($mode in @('--self-test','--fox-self-test','--ui-smoke','--fox-ui-smoke')){
        $test=Start-Process -FilePath "$target\DicodePing.Legacy.exe" -ArgumentList $mode -WorkingDirectory $target -WindowStyle Hidden -PassThru
        try{
            if(!$test.WaitForExit(120000)){
                $test.Kill();$test.WaitForExit()
                throw "Legacy test timed out: $arch $mode"
            }
            if($mode -eq '--self-test'){Get-Content -LiteralPath "$target\self-test.log"}
            if($mode -eq '--fox-self-test'){Get-Content -LiteralPath "$target\fox-self-test.log"}
            if($test.ExitCode -ne 0){throw "Legacy test failed: $arch $mode exit=$($test.ExitCode)"}
            Write-Output "PASS $arch $mode"
        }finally{$test.Dispose()}
    }
}
function WriteLegacyArchive([string]$target,[string]$zipPath){
    # Explicit installer-free portable bundle. Test artifacts and temporary source files are never shipped.
    $files=@('DicodePing.Legacy.exe','DicodePing.Legacy.exe.config','LICENSE.txt','README.md',
        'core/LICENSE-sing-box.txt','core/runtime-versions.json','core/sing-box.exe','core/sing-box.sha256',
        'fox/dicode-fox.exe','fox/dicode-fox.sha256','fox/runtime-versions.json',
        'fox/LICENSE-Go.txt','fox/LICENSE-FoxyVPN.txt','fox/LICENSE-ArmanVPN.txt',
        'fox/NOTICE.md','fox/UPSTREAM.json','fox/LICENSE-DicodePing.txt')
    if(Test-Path -LiteralPath $zipPath){throw "Archive already exists: $zipPath"}
    $base=Split-Path -Leaf $target
    $fs=[IO.File]::Open($zipPath,[IO.FileMode]::CreateNew)
    try{
        $zip=[IO.Compression.ZipArchive]::new($fs,[IO.Compression.ZipArchiveMode]::Create,$true)
        try{
            foreach($rel in $files){
                $path=Join-Path $target $rel
                if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "Release input missing: $path"}
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,"$base/$rel",[IO.Compression.CompressionLevel]::Optimal)
            }
        }finally{$zip.Dispose()}
    }finally{$fs.Dispose()}
    $zip=[IO.Compression.ZipFile]::OpenRead($zipPath)
    try{
        if($zip.Entries.Count -ne $files.Count){throw 'Archive file count mismatch'}
        foreach($rel in $files){
            $entry=$zip.GetEntry("$base/$rel")
            if(!$entry){throw "Missing archive entry: $rel"}
            $stream=$entry.Open()
            try{
                if((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $target $rel) -Algorithm SHA256).Hash){throw "Archive content mismatch: $rel"}
            }finally{$stream.Dispose()}
        }
    }finally{$zip.Dispose()}
}
if($FoxArtifacts){
    $FoxArtifacts=(Resolve-Path -LiteralPath $FoxArtifacts).Path
    $sourceTree=git -C $root rev-parse HEAD:apps/fox-helper
    if($LASTEXITCODE -ne 0 -or $sourceTree -notmatch '^[a-f0-9]{40,64}$'){throw 'Cannot determine Fox source tree for staged package'}
    if(git -C $root status --porcelain -- apps/fox-helper){throw 'Fox helper source must be committed'}
}
# Generate PE metadata outside payload directories rather than relying on an outdated source constant.
$metadataDir=Join-Path $Output ('build-metadata-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $metadataDir|Out-Null
$assemblyFile=Join-Path $metadataDir 'ReleaseVersion.cs'
@"
using System.Reflection;
[assembly: AssemblyVersion("$AppVersion.0")]
[assembly: AssemblyFileVersion("$AppVersion.0")]
[assembly: AssemblyInformationalVersion("$AppVersion")]
"@ | Set-Content -LiteralPath $assemblyFile -Encoding utf8
$manifestFile=Join-Path $metadataDir 'app.manifest'
[xml]$manifest=Get-Content -LiteralPath "$src\app.manifest" -Raw
$manifest.DocumentElement.ChildNodes | Where-Object LocalName -eq 'assemblyIdentity' | ForEach-Object {$_.SetAttribute('version',"$AppVersion.0")}
$manifest.Save($manifestFile)
$archives=@()
foreach($arch in $Architectures){
    $key=if($arch -eq 'x86'){'win-x86'}else{'win-x64-legacy'}
    $asset=$pins.assets.$key
    $archive=Join-Path $Downloads $asset.name
    if(!(Test-Path -LiteralPath $archive)){
        & curl.exe -fsSL --retry 2 --connect-timeout 20 --max-time 600 $asset.url -o $archive
        if($LASTEXITCODE -ne 0){throw "Legacy core download failed: $key"}
    }
    if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $asset.sha256){throw "Pinned archive hash mismatch: $key"}
    $target=Join-Path $Output ("DicodePing-Legacy-win-"+$arch)
    if($CreateReleaseArchives -and (Test-Path -LiteralPath $target)){throw "Production staging directory must be fresh: $target"}
    New-Item -ItemType Directory -Force -Path "$target\core"|Out-Null
    $zip=[IO.Compression.ZipFile]::OpenRead($archive)
    try{
       $entry=@($zip.Entries|Where-Object {$_.Name -eq 'sing-box.exe'})
       if($entry.Count -ne 1){throw 'Expected exactly one pinned executable'}
       [IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0],"$target\core\sing-box.exe",$true)
    }finally{$zip.Dispose()}
    $hash=(Get-FileHash -LiteralPath "$target\core\sing-box.exe" -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$target\core\sing-box.sha256" -Value $hash -Encoding ascii
    Copy-Item -LiteralPath "$root\licenses\LICENSE-sing-box" "$target\core\LICENSE-sing-box.txt" -Force
    Copy-Item -LiteralPath "$root\LICENSE" "$target\LICENSE.txt" -Force
    $meta=@{version=$pins.version;app_version=$AppVersion;asset_sha256=$asset.sha256;binary_sha256=$hash;architecture=$arch;legacy_windows_7=$true;windows7_runtime_verified=$false}|ConvertTo-Json
    Set-Content -LiteralPath "$target\core\runtime-versions.json" -Value $meta -Encoding ascii
    $ver=& "$target\core\sing-box.exe" version
    if($LASTEXITCODE -ne 0 -or ($ver -join ' ') -notmatch [regex]::Escape($pins.version)){throw "Core version verification failed ($arch)"}
    $files=@((Get-ChildItem -LiteralPath $src -Filter '*.cs' -File).FullName)+$assemblyFile
    $refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Security.dll'|ForEach-Object{"/reference:$runtime\$_"})
    & $compiler /nologo /target:winexe "/platform:$arch" /langversion:5 /optimize+ "/out:$target\DicodePing.Legacy.exe" "/win32manifest:$manifestFile" "/win32icon:$root\apps\desktop\v2rayN.Desktop\Assets\DicodePing.ico" @refs @files
    if($LASTEXITCODE -ne 0){throw "Build failed: $arch"}
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo("$target\DicodePing.Legacy.exe")
    if($info.FileVersion -ne "$AppVersion.0" -or $info.ProductVersion -ne $AppVersion){throw "Legacy executable version mismatch: $arch"}
    Copy-Item -LiteralPath "$src\DicodePing.Legacy.exe.config" "$target\DicodePing.Legacy.exe.config" -Force
    Copy-Item -LiteralPath "$src\README.md" "$target\README.md" -Force
    $expected=if($arch -eq 'x86'){0x14c}else{0x8664}
    AssertMachine "$target\DicodePing.Legacy.exe" $expected
    AssertMachine "$target\core\sing-box.exe" $expected
    if($FoxArtifacts){
        $fox=Join-Path $FoxArtifacts ("win-"+$arch)
        $foxExe=Join-Path $fox "dicode-fox.exe"
        $metadata=Get-Content -LiteralPath "$fox\runtime-versions.json" -Raw|ConvertFrom-Json
        $actual=(Get-FileHash -LiteralPath $foxExe -Algorithm SHA256).Hash.ToLowerInvariant()
        if($metadata.version -ne $AppVersion -or $metadata.go -ne "1.27.3" -or $metadata.go_source_sha256 -ne '6e7749035cf360f06b2575d162ea79df9fda8ef671889e5c375f8e50777f26bb' -or
           $metadata.fox_source_tree -ne $sourceTree -or $metadata.architecture -ne $arch -or $metadata.sha256 -ne $actual -or
           (Get-Content -LiteralPath "$fox\dicode-fox.sha256" -Raw).Trim() -ne $actual){throw "Unexpected Fox staging metadata: $arch"}
        AssertMachine $foxExe $expected
        New-Item -ItemType Directory -Force -Path "$target\fox"|Out-Null
        foreach($name in @("dicode-fox.exe","dicode-fox.sha256","runtime-versions.json","LICENSE-Go.txt","LICENSE-FoxyVPN.txt","LICENSE-ArmanVPN.txt","NOTICE.md","UPSTREAM.json","LICENSE-DicodePing.txt")){Copy-Item -LiteralPath (Join-Path $fox $name) (Join-Path "$target\fox" $name) -Force}
    }
    Write-Output "Built and verified PE architecture + version for $arch at $target"
    if($CreateReleaseArchives){
        TestLegacy $target $arch
        $assetName="DicodePing-$AppVersion-windows-legacy-$arch-portable.zip"
        $zipPath=Join-Path $Output $assetName
        WriteLegacyArchive $target $zipPath
        $archiveHash=(Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $archives+= "$archiveHash  $assetName"
        Write-Output "PASS $assetName $((Get-Item -LiteralPath $zipPath).Length) bytes SHA256 $archiveHash"
    }
}
if($CreateReleaseArchives){
    if($archives.Count -ne 2){throw 'Both production Legacy archives are required'}
    $sums=Join-Path $Output 'SHA256SUMS-windows-legacy.txt'
    if(Test-Path -LiteralPath $sums){throw 'Checksum output already exists'}
    $archives|Sort-Object|Set-Content -LiteralPath $sums -Encoding ascii
}

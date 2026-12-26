[CmdletBinding()]
param([string]$Downloads,[string]$Output,[string]$FoxArtifacts,[ValidateSet('x86','x64')][string[]]$Architectures=@('x86','x64'))
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
if(!$Downloads){$Downloads=Join-Path $root '.build-check\legacy\downloads'}
if(!$Output){$Output=Join-Path $root '.build-check\legacy\artifacts'}
New-Item -ItemType Directory -Force -Path $Downloads,$Output|Out-Null
$src=Join-Path $root 'apps\desktop-legacy'
$compiler="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if(!(Test-Path -LiteralPath $compiler)){throw 'Install .NET Framework 4.8 on the build machine.'}
$runtime=Split-Path $compiler
$release=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full').Release
if($release -lt 528040){throw '.NET Framework 4.8 required'}
$pins=(Get-Content (Join-Path $root 'scripts\runtime-pins-5.1.9.json') -Raw|ConvertFrom-Json).singbox
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach($arch in $Architectures){
    $key=if($arch -eq 'x86'){'win-x86'}else{'win-x64-legacy'}
    $asset=$pins.assets.$key
    $archive=Join-Path $Downloads $asset.name
    if(!(Test-Path -LiteralPath $archive)){Invoke-WebRequest -UseBasicParsing -Uri $asset.url -OutFile $archive}
    if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $asset.sha256){throw "Pinned archive hash mismatch: $key"}
    $target=Join-Path $Output ("DicodePing-Legacy-win-"+$arch)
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
    $meta=@{version=$pins.version;asset_sha256=$asset.sha256;binary_sha256=$hash;architecture=$arch;legacy_windows_7=$true}|ConvertTo-Json
    Set-Content -LiteralPath "$target\core\runtime-versions.json" -Value $meta -Encoding ascii
    $ver=& "$target\core\sing-box.exe" version
    if($LASTEXITCODE -ne 0 -or ($ver -join ' ') -notmatch [regex]::Escape($pins.version)){throw "Core version verification failed ($arch)"}
    $files=@((Get-ChildItem -LiteralPath $src -Filter '*.cs' -File).FullName)
    $refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Security.dll'|ForEach-Object{"/reference:$runtime\$_"})
    & $compiler /nologo /target:winexe "/platform:$arch" /langversion:5 /optimize+ "/out:$target\DicodePing.Legacy.exe" "/win32manifest:$src\app.manifest" "/win32icon:$root\apps\desktop\v2rayN.Desktop\Assets\DicodePing.ico" @refs @files
    if($LASTEXITCODE -ne 0){throw "Build failed: $arch"}
    Copy-Item -LiteralPath "$src\DicodePing.Legacy.exe.config" "$target\DicodePing.Legacy.exe.config" -Force
    Copy-Item -LiteralPath "$src\README.md" "$target\README.md" -Force
    function AssertMachine([string]$file,[int]$expected){
        $stream=[IO.File]::OpenRead($file)
        try{$r=[IO.BinaryReader]::new($stream);if($r.ReadUInt16() -ne 0x5a4d){throw 'Not PE'};$stream.Position=0x3c;$stream.Position=$r.ReadUInt32();if($r.ReadUInt32() -ne 0x4550 -or $r.ReadUInt16() -ne $expected){throw "Architecture mismatch: $file"}}
        finally{$stream.Dispose()}
    }
    $expected=if($arch -eq 'x86'){0x14c}else{0x8664}
    AssertMachine "$target\DicodePing.Legacy.exe" $expected
    AssertMachine "$target\core\sing-box.exe" $expected
    if($FoxArtifacts){
        $fox=Join-Path $FoxArtifacts ("win-"+$arch)
        $foxExe=Join-Path $fox "dicode-fox.exe"
        $metadata=Get-Content -LiteralPath "$fox\runtime-versions.json" -Raw|ConvertFrom-Json
        $actual=(Get-FileHash -LiteralPath $foxExe -Algorithm SHA256).Hash.ToLowerInvariant()
        if($metadata.version -ne "5.1.95" -or $metadata.go -ne "1.27.3" -or $metadata.architecture -ne $arch -or $metadata.sha256 -ne $actual -or (Get-Content -LiteralPath "$fox\dicode-fox.sha256" -Raw).Trim() -ne $actual){throw "Unexpected Fox staging metadata: $arch"}
        AssertMachine $foxExe $expected
        New-Item -ItemType Directory -Force -Path "$target\fox"|Out-Null
        foreach($name in @("dicode-fox.exe","dicode-fox.sha256","runtime-versions.json","LICENSE-Go.txt","LICENSE-FoxyVPN.txt","LICENSE-ArmanVPN.txt","NOTICE.md","UPSTREAM.json","LICENSE-DicodePing.txt")){Copy-Item -LiteralPath (Join-Path $fox $name) (Join-Path "$target\fox" $name) -Force}
    }
    Write-Output "Built and verified PE architecture for $arch at $target"
}

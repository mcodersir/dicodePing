# Build an independent Fox Windows 7 compatibility candidate from pinned source.
# The seven commits are the Windows-only subset of the MetaCubeX Go 1.27 compatibility branch;
# SagerNet's 1.26 patches explicitly cannot be reused on Go 1.27.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Bootstrap,
    [string]$Work,
    [string]$Output,
    [switch]$UsePreparedToolchain, [ValidatePattern('^\d+\.\d+\.\d+$')][string]$AppVersion='5.1.97'
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
if(!$Work){$Work=Join-Path $root '.build-check\fox-legacy'}
if(!$Output){$Output=Join-Path $Work 'artifacts'}
New-Item -ItemType Directory -Force -Path $Work,$Output|Out-Null
$Work=(Resolve-Path -LiteralPath $Work).Path
$Output=(Resolve-Path -LiteralPath $Output).Path
$version='1.27.3'
$sourceHash='6e7749035cf360f06b2575d162ea79df9fda8ef671889e5c375f8e50777f26bb'
$patches=[ordered]@{
  '5bea096a8d38bcc2f7b29a423a2d7a677e7257b4'='892c0404dd7bd831efba00f7a36b8cbe5746c3cc00557fc71734570548a65f0f'
  '2fd9d96c8897586872cf00e335dad7d0e2d32601'='5e77558a1432e7a392aaf1632ee1c0ee57f60695bec42fb016357858875e7320'
  '51cbeef333241001a1106fbeeb7c7ef80054dac2'='07fb1f812442988a79b191a8ce6d4d0f61bf8a001ab3dca6369459d9e254be91'
  '4fd81ff5c9844620e836e8d2052e082ac26484f0'='d952ae63b9287539428a75e3430548dbc79911a07d00dcf57f1257237f6d63c5'
  '2924464d68627505f876d4d275bf8432dbf81da5'='55af4503d97b86f55c8f220597d54ff09e32b4767813344dc6bfc59a68700901'
  '5c36850df445d11d557c3d995e15a3ac159749ea'='bc98f8a69bf1fa7f7dd31183044db0da0a58f6e426088c86a724f7eaca877b94'
  '51c81072acbed32e4331026bc6ca308a3a495039'='d9e91f5b7ac302a0ddf1c02e3a06d259c111b3298907151e50faf7b8cd987849'
}
function VerifyHash([string]$path,[string]$hash){
    if(!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash){throw "Pinned input hash mismatch: $path"}
}
$archive=Join-Path $Work "go$version.src.tar.gz"
if(!(Test-Path -LiteralPath $archive)){
    & curl.exe -fsSL --connect-timeout 20 --max-time 600 "https://go.dev/dl/go$version.src.tar.gz" -o $archive
    if($LASTEXITCODE -ne 0){throw 'Go source download failed'}
}
VerifyHash $archive $sourceHash
foreach($commit in $patches.Keys){
    $patch=Join-Path $Work "$commit.diff"
    if(!(Test-Path -LiteralPath $patch)){
        & curl.exe -fsSL --connect-timeout 20 --max-time 60 "https://github.com/MetaCubeX/go/commit/$commit.diff" -o $patch
        if($LASTEXITCODE -ne 0){throw "Compatibility patch download failed $commit"}
    }
    VerifyHash $patch $patches[$commit]
}
$goRoot=Join-Path $Work 'go'
$go=Join-Path $goRoot 'bin\go.exe'
$env:GOMAXPROCS='3'
$env:GOFLAGS='-p=3'
$env:GOTOOLCHAIN='local'
$env:GOOS='windows'
$env:GOARCH='amd64'
$env:CGO_ENABLED='0'
if(!$UsePreparedToolchain){
    if(Test-Path -LiteralPath $goRoot){throw "Use a fresh Work directory for reproducible toolchain preparation"}
    & tar.exe -xzf $archive -C $Work
    if($LASTEXITCODE -ne 0){throw 'Go source extraction failed'}
    git -C $goRoot init -q
    if($LASTEXITCODE -ne 0){throw 'Could not isolate Go patch root'}
    foreach($commit in $patches.Keys){
        $patch=Join-Path $Work "$commit.diff"
        git -C $goRoot apply --check --ignore-space-change $patch
        if($LASTEXITCODE -ne 0){throw "Compatibility patch does not safely apply $commit"}
        git -C $goRoot apply --ignore-space-change $patch
        if($LASTEXITCODE -ne 0){throw "Compatibility patch failed $commit"}
    }
    $env:GOROOT_BOOTSTRAP=(Resolve-Path -LiteralPath $Bootstrap).Path
    Push-Location (Join-Path $goRoot 'src')
    try{& .\make.bat;if($LASTEXITCODE -ne 0){throw 'Patched Go compiler build failed'}}
    finally{Pop-Location}
}else{
    # Local continuation after a verified compiler build. Reconstruct the ordered patch set
    # in a fresh source directory and compare every patched file. Individual reverse checks
    # are not sufficient because the patches can modify overlapping runtime code.
    if(!(Test-Path -LiteralPath (Join-Path $goRoot '.git'))){throw 'Prepared source must be its own Git root'}
    $verifyRoot=Join-Path $Work ('verify-source-'+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $verifyRoot|Out-Null
    & tar.exe -xzf $archive -C $verifyRoot
    if($LASTEXITCODE -ne 0){throw 'Verification source extraction failed'}
    $verifyGo=Join-Path $verifyRoot 'go'; git -C $verifyGo init -q
    if($LASTEXITCODE -ne 0){throw 'Verification patch root failed'}
    $files=New-Object 'System.Collections.Generic.HashSet[string]'
    foreach($commit in $patches.Keys){
        $patch=Join-Path $Work "$commit.diff"
        $paths=git -C $verifyGo apply --numstat $patch
        if($LASTEXITCODE -ne 0){throw 'Could not list patch paths'}
        foreach($row in $paths){$fields=$row -split "\t";if($fields.Length -eq 3){[void]$files.Add($fields[2])}}
        git -C $verifyGo apply --check --ignore-space-change $patch
        if($LASTEXITCODE -ne 0){throw "Reconstruction patch mismatch $commit"}
        git -C $verifyGo apply --ignore-space-change $patch
        if($LASTEXITCODE -ne 0){throw "Reconstruction patch failure $commit"}
    }
    if($files.Count -lt 7){throw 'Prepared compiler verification did not find expected changed files'}
    foreach($path in $files){
        $expected=Join-Path $verifyGo $path; $actual=Join-Path $goRoot $path
        if((Test-Path -LiteralPath $expected) -ne (Test-Path -LiteralPath $actual)){throw "Patched file presence mismatch: $path"}
        if((Test-Path -LiteralPath $expected) -and (Get-FileHash -LiteralPath $expected -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $actual -Algorithm SHA256).Hash){throw "Prepared patched file mismatch: $path"}
    }
    Write-Output "Verified prepared source: $($files.Count) patched files"
}
$reported=& $go version
if($LASTEXITCODE -ne 0 -or $reported -notmatch 'go1\.27\.3'){throw 'Expected patched Go 1.27.3'}
$env:GOROOT=$goRoot
# Retain the content-addressed Go cache used to build this verified toolchain; toolchain/source hashes participate in cache keys.
$src=Join-Path $root 'apps\fox-helper'
Push-Location $src
try{
    # Source tree identity, not mutable environment version metadata, binds staging to the actual helper files.
    $sourceTree=git -C $root rev-parse HEAD:apps/fox-helper
    if($LASTEXITCODE -ne 0 -or $sourceTree -notmatch '^[a-f0-9]{40,64}$'){throw 'Cannot determine Fox source tree'}
    if(git -C $root status --porcelain -- apps/fox-helper){throw 'Fox helper source must be committed before reproducible builds'}
    foreach($arch in @('x86','x64')){
        $env:GOARCH=if($arch -eq 'x86'){'386'}else{'amd64'}
        # Real local fixture tests only. Test each architecture on the actual patched runtime.
        & $go test -mod=readonly -count=1 -run '^(TestBrowserSession406UsesArmanCodeGrant|TestRefresh406UsesOtherMozillaEndpoint|TestUnconfirmedSessionDoesNotBecomeAnAccount|TestUnlimitedAllowanceIsPreservedInThePrivateProtocol)$' .
        if($LASTEXITCODE -ne 0){throw "Fox private account fixture regression: $arch"}
        & $go test -mod=readonly -count=1 -run '^(TestProviderRestrictionNoticeIsReportedOncePerPort|TestUnobservedTrafficMeterDoesNotSample)$' ./internal/proxy
        if($LASTEXITCODE -ne 0){throw "Fox provider log/telemetry fixture regression: $arch"}
        $dir=Join-Path $Output ("win-"+$arch)
        if(Test-Path -LiteralPath $dir){throw "Fox artifact directory must be fresh: $dir"}
        New-Item -ItemType Directory -Path $dir|Out-Null
        $exe=Join-Path $dir 'dicode-fox.exe'
        & $go build -mod=readonly -trimpath -buildvcs=false "-ldflags=-s -w -buildid= -X main.version=$AppVersion" -o $exe .
        if($LASTEXITCODE -ne 0){throw "Fox helper compile failed: $arch"}
        $machine=if($arch -eq 'x86'){0x14c}else{0x8664}
        $stream=[IO.File]::OpenRead($exe)
        try{
            $r=[IO.BinaryReader]::new($stream);if($r.ReadUInt16() -ne 0x5a4d){throw 'Not PE'}
            $stream.Position=0x3c;$offset=$r.ReadUInt32();$stream.Position=$offset
            if($r.ReadUInt32() -ne 0x4550 -or $r.ReadUInt16() -ne $machine){throw 'Fox PE architecture mismatch'}
            $stream.Position=$offset+24+40; $osMajor=$r.ReadUInt16();$osMinor=$r.ReadUInt16()
            $stream.Position=$offset+24+48; $subMajor=$r.ReadUInt16();$subMinor=$r.ReadUInt16()
            if($osMajor -gt 6 -or ($osMajor -eq 6 -and $osMinor -gt 1) -or $subMajor -gt 6 -or ($subMajor -eq 6 -and $subMinor -gt 1)){throw "Patched PE minimum exceeds Windows 7: OS $osMajor.$osMinor subsystem $subMajor.$subMinor"}
        }finally{$stream.Dispose()}
        $v=& $exe --version
        if($LASTEXITCODE -ne 0 -or $v -ne "DicodePing Fox $AppVersion"){throw "Fox helper startup failed: $arch"}
        # Reject malformed input without contacting a provider, proving private protocol starts.
        $nativePreference=$PSNativeCommandUseErrorActionPreference
        try{
            $PSNativeCommandUseErrorActionPreference=$false
            $reply='invalid-json' | & $exe
            $malformedExit=$LASTEXITCODE
        }finally{$PSNativeCommandUseErrorActionPreference=$nativePreference}
        if($malformedExit -ne 2){throw 'Private protocol must reject malformed input'}
        $global:LASTEXITCODE=0 # Expected negative test must not make a successful CI step fail.
        $parsed=$reply|ConvertFrom-Json
        if($parsed.error -ne 'input'){throw 'Private protocol response mismatch'}
        $hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
        Set-Content -LiteralPath (Join-Path $dir 'dicode-fox.sha256') -Value $hash -Encoding ascii
        Copy-Item -LiteralPath "$goRoot\LICENSE" (Join-Path $dir 'LICENSE-Go.txt') -Force
        foreach($file in @('LICENSE-FoxyVPN.txt','LICENSE-ArmanVPN.txt','NOTICE.md','UPSTREAM.json')){Copy-Item -LiteralPath (Join-Path $src $file) (Join-Path $dir $file) -Force}
        Copy-Item -LiteralPath "$root\LICENSE" (Join-Path $dir 'LICENSE-DicodePing.txt') -Force
        $meta=[ordered]@{version=$AppVersion;fox_source_tree=$sourceTree;go=$version;go_source_sha256=$sourceHash;patches=$patches;sha256=$hash;architecture=$arch;minimum_pe_os="$osMajor.$osMinor";minimum_pe_subsystem="$subMajor.$subMinor";windows7_runtime_verified=$false}
        Set-Content -LiteralPath (Join-Path $dir 'runtime-versions.json') -Value ($meta|ConvertTo-Json -Depth 5) -Encoding ascii
        Write-Output "PASS $arch Fox helper native PE + startup + private malformed input"
    }
}finally{Pop-Location}

# The previous ilammy/setup-nasm@v1 action defaulted to 2.16.01.
# Keep that exact Windows x64 compiler; independently pinned SHA-256 from
# the historical Scoop manifest (ScoopInstaller/Main 2105d085dd1cef738cd35d60412cf64ebfb2646f).
# No installation to the runner system, registry, or persistent environment.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsWindows -or $env:RUNNER_OS -ne 'Windows' -or $env:RUNNER_ARCH -ne 'X64') {
    throw 'The verified NASM fixture is for Windows x64 runners only.'
}
if ([string]::IsNullOrWhiteSpace($env:RUNNER_TEMP) -or [string]::IsNullOrWhiteSpace($env:GITHUB_PATH)) {
    throw 'Missing isolated GitHub Actions runner paths.'
}

$root = Join-Path $env:RUNNER_TEMP ('dicode-nasm-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$archive = Join-Path $root 'nasm-2.16.01-win64.zip'
$uri = 'https://www.nasm.us/pub/nasm/releasebuilds/2.16.01/win64/nasm-2.16.01-win64.zip'
$sha256 = '029eed31faf0d2c5f95783294432cbea6c15bf633430f254bb3c1f195c67ca3a'
Invoke-WebRequest -Uri $uri -OutFile $archive -TimeoutSec 120
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha256) {
    throw 'NASM archive checksum mismatch.'
}
Expand-Archive -LiteralPath $archive -DestinationPath $root
$bin = Join-Path $root 'nasm-2.16.01'
$nasm = Join-Path $bin 'nasm.exe'
$ndisasm = Join-Path $bin 'ndisasm.exe'
if (-not (Test-Path -LiteralPath $nasm -PathType Leaf) -or -not (Test-Path -LiteralPath $ndisasm -PathType Leaf)) {
    throw 'NASM archive is incomplete.'
}
$version = & $nasm -v
if ($LASTEXITCODE -ne 0 -or $version -notmatch '^NASM version 2\.16\.01(?:\s|$)') {
    throw "Unexpected NASM version: $version"
}
# Only subsequent steps in this job receive the extracted binaries.
Add-Content -LiteralPath $env:GITHUB_PATH -Value $bin -Encoding utf8
Write-Output $version

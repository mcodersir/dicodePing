param(
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][ValidateSet('win-x86','win-x64')][string]$Rid,
    [switch]$ArchitectureOnly
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $PublishDir).Path
$expected = if ($Rid -eq 'win-x86') { 0x014c } else { 0x8664 }
function Assert-Pe([string]$name) {
    $file = Get-Item -LiteralPath (Join-Path $root $name)
    $stream = [IO.File]::OpenRead($file.FullName)
    try {
        $reader = [IO.BinaryReader]::new($stream)
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "$name is not a PE file" }
        $stream.Position = 0x3c
        $stream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550) { throw "$name has an invalid PE signature" }
        $machine = $reader.ReadUInt16()
        if ($machine -ne $expected) { throw "$name has architecture $machine, expected $expected" }
        Write-Output "PASS $Rid PE architecture: $name"
    } finally { $stream.Dispose() }
}
@('DicodePing.exe','av_libglesv2.dll','e_sqlite3.dll','libHarfBuzzSharp.dll','libSkiaSharp.dll','WebView2Loader.dll') |
    ForEach-Object { Assert-Pe $_ }
if ($ArchitectureOnly) { return }

# Run only in a clean, interactive Windows CI job. The product requests UAC.
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Native app launch requires an elevated, isolated Windows runner; no UAC bypass is used.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$exe = Join-Path $root 'DicodePing.exe'
foreach ($mode in @('default','software')) {
    $data = Join-Path ([IO.Path]::GetTempPath()) ('dicode-startup-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $data
    $previous = $env:DICODE_DATA_DIR
    $env:DICODE_DATA_DIR = $data
    $proc = $null
    try {
        $startArgs = @{FilePath=$exe;WorkingDirectory=$root;PassThru=$true}
        if ($mode -eq 'software') { $startArgs.ArgumentList = '--software-rendering' }
        $proc = Start-Process @startArgs
        $deadline = (Get-Date).AddSeconds(75)
        $found = $false
        do {
            Start-Sleep -Milliseconds 500
            $proc.Refresh()
            if ($proc.HasExited) { throw "DicodePing exited before onboarding: $($proc.ExitCode)" }
            if ($proc.MainWindowHandle -eq 0) { continue }
            # Identify the real onboarding control, so a native error dialog cannot pass.
            try {
                $window = [Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
                $condition = [Windows.Automation.PropertyCondition]::new(
                    [Windows.Automation.AutomationElement]::AutomationIdProperty, 'CompleteAppearanceSetup')
                $next = $window.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
                if ($null -ne $next -and -not $next.Current.IsOffscreen) { $found = $true }
            } catch [Windows.Automation.ElementNotAvailableException] { }
        } while (-not $found -and (Get-Date) -lt $deadline)
        if (-not $found) { throw "DicodePing $Rid $mode did not show a real onboarding window" }
        Write-Output "PASS $Rid $mode native onboarding; isolated profile; no tunnel started"
        $null = $proc.CloseMainWindow()
        if (-not $proc.WaitForExit(10000)) { throw 'Onboarding did not close normally' }
        if ($proc.ExitCode -ne 0) { throw "Startup smoke exit $($proc.ExitCode)" }
    } finally {
        if ($null -ne $proc) {
            if (-not $proc.HasExited) { $proc.Kill() }
            $proc.Dispose()
        }
        $env:DICODE_DATA_DIR = $previous
        # Keep the unique test directory for diagnostic evidence; no user's files are removed.
    }
}

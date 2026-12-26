#define MyAppName "DicodePing"
#ifndef MyAppVersion
#define MyAppVersion "4.9.991"
#endif
#ifndef MySourceDir
#define MySourceDir "..\..\publish"
#endif
#define MyAppPublisher "DicodePing"
#define MyAppExeName "DicodePing.exe"

[Setup]
AppId={{4B2D3F4A-2204-4F7C-B2C0-7B6606B587B2}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}.0
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\DicodePing
DefaultGroupName=DicodePing
OutputDir=..\..\dist
#ifndef MyTargetArch
#define MyTargetArch "x64"
#endif
OutputBaseFilename=DicodePing-{#MyAppVersion}-windows-{#MyTargetArch}-installer
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
; The current self-contained .NET 10 desktop cannot execute on Windows 7/8.1.
; A separate legacy target must be validated before lowering this guard.
MinVersion=10.0.14393
#if MyTargetArch != "x86"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
SetupIconFile=..\..\apps\desktop\v2rayN.Desktop\Assets\DicodePing.ico

[InstallDelete]
Type: filesandordirs; Name: "{app}\bin\sing_box"

[Files]
Source: "{#MySourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\DicodePing"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\DicodePing"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch DicodePing"; Flags: nowait postinstall skipifsilent shellexec; Verb: "runas"

[Code]
function HasWebView2Runtime(): Boolean;
var
  Version: String;
begin
  Result :=
    (RegQueryStringValue(HKEY_LOCAL_MACHINE, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '')) or
    (RegQueryStringValue(HKEY_LOCAL_MACHINE, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '')) or
    (RegQueryStringValue(HKEY_CURRENT_USER, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> ''));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Bootstrapper: String;
begin
  if (CurStep = ssPostInstall) and ((GetWindowsVersion shr 24) >= 10) and (not HasWebView2Runtime()) then
  begin
    Bootstrapper := ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe');
    if not FileExists(Bootstrapper) then
    begin
      try
        DownloadTemporaryFile('https://go.microsoft.com/fwlink/p/?LinkId=2124703', 'MicrosoftEdgeWebview2Setup.exe', '', nil);
      except
      end;
    end;
    if FileExists(Bootstrapper) then
    begin
      Exec(Bootstrapper, '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  end;
end;

; Islet for Windows, installed for the current user (no administrator rights needed).
; Built by CI: iscc /DVersion=0.3.0 installer\islet.iss
#ifndef Version
  #define Version "0.3.0"
#endif

[Setup]
AppId={{7C1E5B9A-3F2D-4C8E-9B61-2A4D8F0E6C13}
AppName=Islet
AppVersion={#Version}
AppPublisher=Rex Systems
AppPublisherURL=https://github.com/rexsystems/islet
DefaultDirName={localappdata}\Programs\Islet
DefaultGroupName=Islet
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=Islet-{#Version}-setup
SetupIconFile=..\islet.ico
UninstallDisplayIcon={app}\Islet.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=force

[Files]
Source: "..\Islet.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Islet"; Filename: "{app}\Islet.exe"

[Tasks]
Name: "startup"; Description: "Start Islet when you sign in"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Islet"; ValueData: """{app}\Islet.exe"""; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Islet.exe"; Parameters: "--open"; Description: "Open Islet now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /im Islet.exe /f"; Flags: runhidden; RunOnceId: "StopIslet"

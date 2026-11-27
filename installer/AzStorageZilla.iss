#ifndef Arch
  #define Arch "x64"
#endif
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{7AF6230B-E01E-4422-8474-946D3102C6E4}
AppName=AzStorageZilla
AppVersion={#AppVersion}
AppPublisher=judgewest2000
AppPublisherURL=https://github.com/judgewest2000/AzStorageZilla
DefaultDirName={localappdata}\Programs\AzStorageZilla
DefaultGroupName=AzStorageZilla
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\AzStorageZilla.exe
OutputDir=..\publish
OutputBaseFilename=AzStorageZilla-Setup-{#Arch}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
SetupIconFile=..\src\AzStorageZilla\Assets\AppIcon.ico
#if Arch == "x64"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#elif Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x86compatible
#endif

[Files]
Source: "..\publish\win-{#Arch}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\AzStorageZilla"; Filename: "{app}\AzStorageZilla.exe"
Name: "{autodesktop}\AzStorageZilla"; Filename: "{app}\AzStorageZilla.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\AzStorageZilla.exe"; Description: "Launch AzStorageZilla"; Flags: nowait postinstall skipifsilent
Filename: "{app}\AzStorageZilla.exe"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

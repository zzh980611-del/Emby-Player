#ifndef Arch
#define Arch "x64"
#endif
#ifndef AppVer
#define AppVer "0.4.1"
#endif
[Setup]
AppId=EmbyPlayer
AppName=Emby Player
AppVersion={#AppVer}
DefaultDirName={localappdata}\Programs\Emby Player
PrivilegesRequired=lowest
#if Arch == "x64"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
OutputDir=dist
OutputBaseFilename=EmbyPlayer-Setup-{#Arch}
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\EmbyPlayer.exe
[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion createallsubdirs
[InstallDelete]
Type: files; Name: "{app}\portable.marker"
[Tasks]
Name: "startmenu"; Description: "Create a Start Menu shortcut"; GroupDescription: "Additional shortcuts:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
[Icons]
Name: "{autoprograms}\Emby Player"; Filename: "{app}\EmbyPlayer.exe"; Tasks: startmenu; WorkingDir: "{app}"
Name: "{autodesktop}\Emby Player"; Filename: "{app}\EmbyPlayer.exe"; Tasks: desktopicon; WorkingDir: "{app}"
[Run]
Filename: "{app}\EmbyPlayer.exe"; Description: "Launch Emby Player"; Flags: nowait postinstall skipifsilent

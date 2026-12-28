#ifndef Arch
#define Arch "x64"
#endif
#ifndef AppVer
#define AppVer "0.3.2"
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
[Icons]
Name: "{autoprograms}\Emby Player"; Filename: "{app}\EmbyPlayer.exe"
[Run]
Filename: "{app}\EmbyPlayer.exe"; Description: "Launch Emby Player"; Flags: nowait postinstall skipifsilent

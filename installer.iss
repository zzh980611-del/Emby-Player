[Setup]
AppId=EmbyPlayer
AppName=Emby Player
AppVersion=0.3.0
DefaultDirName={localappdata}\Programs\Emby Player
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=EmbyPlayer-Setup-x64
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\EmbyPlayer.exe
[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion createallsubdirs
[Icons]
Name: "{autoprograms}\Emby Player"; Filename: "{app}\EmbyPlayer.exe"
[Run]
Filename: "{app}\EmbyPlayer.exe"; Description: "Launch Emby Player"; Flags: nowait postinstall skipifsilent

[Setup]
AppName=GeoAlign
AppVersion=1.0.0
DefaultDirName={autopf}\GeoAlign
DefaultGroupName=GeoAlign
OutputDir=installer
OutputBaseFilename=GeoAlign-Setup
Compression=lzma2/fast
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest

[Files]
Source: "publish\GeoAlign-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\GeoAlign"; Filename: "{app}\GeoAlign.Desktop.exe"
Name: "{autodesktop}\GeoAlign"; Filename: "{app}\GeoAlign.Desktop.exe"

[Run]
Filename: "{app}\GeoAlign.Desktop.exe"; Description: "Launch GeoAlign"; Flags: nowait postinstall skipifsilent
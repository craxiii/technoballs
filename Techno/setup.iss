[Setup]
AppName=Technigger
AppVersion=1.0.0
AppPublisher=Techno
DefaultDirName={autopf}\Technigger
DefaultGroupName=Techno Application
UninstallDisplayIcon={app}\Technigger.exe
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir=.\InstallerOutput
OutputBaseFilename=TechnoSetup_v1.0.0
ArchitecturesInstallIn64BitMode=x64

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Source path points directly to your local published binaries folder
Source: "bin\Release\net10.0-windows\Techno.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Release\net10.0-windows\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Techno Application"; Filename: "{app}\Techno.exe"
Name: "{autodesktop}\Techno Application"; Filename: "{app}\Techno.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Techno.exe"; Description: "{cm:LaunchProgram,Techno Application}"; Flags: nowait postinstall skipifsilent
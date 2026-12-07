; DcsFront installer (Inno Setup 6). Build: installer\build.cmd -> dist\DcsFront-Setup.exe
; No admin rights, no change to DCS. Save game (%LOCALAPPDATA%\DcsFront) survives uninstall.
; Own installation (folder, exe, AppId): saves of older installations are not taken over.
#define Src ".."
#define AppVer GetStringFileInfo(Src + "\tmp\sc\DcsFront.exe", "ProductVersion")

[Setup]
AppId={{9B310C5F-1692-4041-8D19-F131E8DB3C34}
AppName=DcsFront
AppVersion={#AppVer}
AppVerName=DcsFront {#AppVer}
AppPublisher=Iceman1991
VersionInfoVersion={#AppVer}
DefaultDirName={localappdata}\Programs\DcsFront
DefaultGroupName=DcsFront
UsePreviousGroup=no
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir={#Src}\dist
OutputBaseFilename=DcsFront-Setup
SetupIconFile={#Src}\src\DcsFront\app.ico
UninstallDisplayIcon={app}\DcsFront.exe
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
UninstallDisplayName=DcsFront
LanguageDetectionMethod=none
ShowLanguageDialog=no
CloseApplications=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "hook"; Description: "Live connection to DCS: hook in Saved Games\DCS\Scripts\Hooks (new flights and convoys during the mission; multiplayer: slot locking, the server loads the next mission itself)"; Flags: unchecked
Name: "splash"; Description: "Splash Damage script (Stevey666, recommended, download separately – see README): build it into every campaign mission (realistic blast radius, cook-offs)"

[Files]
Source: "{#Src}\tmp\sc\DcsFront.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Src}\tmp\sc\web\*"; DestDir: "{app}\web"; Flags: ignoreversion recursesubdirs
Source: "{#Src}\tmp\sc\mod\*"; DestDir: "{app}\mod"; Flags: ignoreversion recursesubdirs
Source: "{#Src}\tmp\sc\mod\DcsFrontHook.lua"; DestDir: "{code:SavedGames}\Scripts\Hooks"; Tasks: hook; Flags: ignoreversion
Source: "{#Src}\tmp\sc\scripts\Splash_Damage*.lua"; DestDir: "{localappdata}\DcsFront\scripts"; Tasks: splash; Flags: ignoreversion skipifsourcedoesntexist uninsneveruninstall
Source: "{#Src}\installer\README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "{#Src}\installer\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Src}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[INI]
; selection of the optional parts – the app reads them ({app}\options.ini)
Filename: "{app}\options.ini"; Section: "Options"; Key: "Splash"; String: "1"; Tasks: splash; Flags: uninsdeletesection
Filename: "{app}\options.ini"; Section: "Options"; Key: "Splash"; String: "0"; Tasks: not splash; Flags: uninsdeletesection

[Icons]
Name: "{group}\DcsFront"; Filename: "{app}\DcsFront.exe"; WorkingDir: "{app}"; Flags: runminimized
Name: "{group}\Campaign missions (folder)"; Filename: "{code:SavedGames}\Missions\Campaign"
Name: "{group}\Readme"; Filename: "{app}\README.txt"
Name: "{group}\Uninstall DcsFront"; Filename: "{uninstallexe}"

[InstallDelete]
; start menu folder before the name DcsFront
Type: filesandordirs; Name: "{userprograms}\DcsFront"

[Dirs]
Name: "{code:SavedGames}\Missions\Campaign"; Flags: uninsneveruninstall

[Run]
Filename: "{app}\DcsFront.exe"; WorkingDir: "{app}"; Description: "Start DcsFront now"; Flags: postinstall nowait skipifsilent runminimized

[Code]
var Saved: String;

{ Saved Games\DCS (or DCS.openbeta, if only that one exists) – same as DcsFront.exe }
function SavedGames(Param: String): String;
var Base: String;
begin
  if Saved = '' then begin
    Base := GetEnv('USERPROFILE') + '\Saved Games';
    if not DirExists(Base + '\DCS') and DirExists(Base + '\DCS.openbeta') then Saved := Base + '\DCS.openbeta'
    else Saved := Base + '\DCS';
  end;
  Result := Saved;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not DirExists(SavedGames('')) then
    Result := MsgBox('DCS World was not found (Saved Games\DCS is missing). Install anyway?', mbConfirmation, MB_YESNO) = IDYES;
end;

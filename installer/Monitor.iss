#define AppTitle "Codex Monitor"
#define AppExe "CodexMonitor.exe"
#define Repository "https://github.com/2002WYT/Codex-Monitor"
#ifndef Binary
#define Binary "..\Windows\CodexMonitor.exe"
#endif
#define FullVersion GetVersionNumbersString(Binary)
#define Release Copy(FullVersion,1,RPos(".",FullVersion)-1)

[Setup]
AppId=2002WYT.CodexMonitor
AppName={#AppTitle}
AppVersion={#Release}
AppPublisher=2002WYT
AppPublisherURL={#Repository}
AppSupportURL={#Repository}/issues
AppUpdatesURL={#Repository}/releases
VersionInfoVersion={#FullVersion}
VersionInfoProductName={#AppTitle}
DefaultDirName={localappdata}\Programs\Codex Monitor
DisableProgramGroupPage=yes
DisableDirPage=no
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\src\monitor.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppTitle}
WizardStyle=modern dynamic
LanguageDetectionMethod=none
ShowLanguageDialog=yes
UsePreviousLanguage=no
OutputDir=..\release
OutputBaseFilename=CodexMonitor-Setup-{#Release}-win-x64
Compression=lzma2
SolidCompression=yes
ChangesAssociations=no
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zhcn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "zhtw"; MessagesFile: "compiler:Languages\ChineseTraditional.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Binary}"; DestDir: "{app}"; DestName: "{#AppExe}"

[Icons]
Name: "{userprograms}\{#AppTitle}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Check: not WizardNoIcons
Name: "{userdesktop}\{#AppTitle}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#AppTitle}}"; Flags: postinstall nowait skipifsilent

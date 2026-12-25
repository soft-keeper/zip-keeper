#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif

#define MyAppName "ZipKeeper"
#define MyAppPublisher "ZipKeeper"
#define MyAppURL "https://github.com/soft-keeper/zip-keeper"
#define MyAppExeName "ZipKeeper.exe"
#define PublishDir AddBackslash(SourcePath) + "..\dist\ZipKeeper"

[Setup]
AppId={{A7B4F3E2-6C91-4D8A-9B57-2E6F1C3D8A40}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=ZipKeeper-Setup-{#MyAppVersion}-x64
SetupIconFile=..\src\ZipKeeper\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "associations"; Description: "关联压缩包文件（.zip、.7z、.rar 等，仅当前用户）"; GroupDescription: "资源管理器集成："
Name: "contextmenu"; Description: "添加资源管理器右键菜单（打开、解压、压缩到压缩包等）"; GroupDescription: "资源管理器集成："

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-associations"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated runasoriginaluser; Tasks: associations
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-context-menu"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated runasoriginaluser; Tasks: contextmenu
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister-shell"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveZipKeeperShellIntegration"

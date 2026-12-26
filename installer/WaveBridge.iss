; WaveBridge Windows Desktop Installer Script (Inno Setup 6)
; Builds a standard per-user/system Windows installer with Start Menu, Desktop shortcut,
; Windows Startup option, clean upgrade handling, and Add/Remove Programs uninstaller.

#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\desktop\publish\standalone"
#endif

#ifndef OutputDir
  #define OutputDir "..\release-desktop"
#endif

#define MyAppName "WaveBridge"
#define MyAppPublisher "WaveBridge"
#define MyAppURL "https://github.com/w5731/WaveBridge"
#define MyAppExeName "WaveBridge.exe"

[Setup]
AppId={{8D6B4F7A-9C3E-4E12-A5B8-3F7E12D90A41}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename=WaveBridge-v{#MyAppVersion}-win-x64-setup
SetupIconFile=..\desktop\Assets\wavebridge.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\WaveBridge.Desktop.SingleInstance
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
#ifexist "compiler:Languages\ChineseSimplified.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[CustomMessages]
english.TaskDesktop=Create a desktop shortcut
english.TaskAutostart=Launch WaveBridge automatically when Windows starts (minimized to tray)
english.LaunchAfterInstall=Launch WaveBridge now
#ifexist "compiler:Languages\ChineseSimplified.isl"
chinesesimplified.TaskDesktop=创建桌面快捷方式
chinesesimplified.TaskAutostart=开机自动启动 WaveBridge（静默最小化到系统托盘）
chinesesimplified.LaunchAfterInstall=立即启动 WaveBridge
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#PublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\PROTOCOL.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "WaveBridge 局域网低延迟双向音频同步"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "WaveBridge 局域网低延迟双向音频同步"

[Registry]
; Matches DesktopIntegration.cs so the in-app "开机自动启动" toggle stays 100% synced.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WaveBridge"; ValueData: """{app}\{#MyAppExeName}"" --autostart"; Tasks: autostart; Flags: uninsdeletevalue

[UninstallDelete]
Type: files; Name: "{userdesktop}\WaveBridge.lnk"
Type: files; Name: "{userprograms}\WaveBridge.lnk"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent

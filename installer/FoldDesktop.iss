; FoldDesktop Inno Setup installer script
; Build with: ISCC.exe /Qp FoldDesktop.iss (from this folder), or use build-installer.ps1

#define MyAppName "FoldDesktop"
#define MyAppVersion "0.0.2"
#define MyAppPublisher "FoldDesktop"
#define MyAppExeName "FoldDesktop.exe"

[Setup]
AppId={{6D0F5F4E-7B2F-4D2A-9B2D-1C0E7F9A6B31}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\public
OutputBaseFilename=FoldDesktop-Setup-{#MyAppVersion}
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
ShowLanguageDialog=no
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousTasks=yes
SetupLogging=yes
VersionInfoVersion={#MyAppVersion}.0
VersionInfoTextVersion={#MyAppVersion}
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoOriginalFileName=FoldDesktop-Setup-{#MyAppVersion}.exe
VersionInfoDescription=FoldDesktop Installer
VersionInfoCompany={#MyAppPublisher}
VersionInfoCopyright=Copyright (C) 2026 FoldDesktop

[Languages]
Name: "chinesesimplified"; MessagesFile: "languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "附加任务："; Flags: checkedonce

[Files]
Source: "..\obj\installer\payload\FoldDesktop.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\FoldDesktop"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "FoldDesktop 桌面堆叠整理"
Name: "{autodesktop}\FoldDesktop"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "FoldDesktop 桌面堆叠整理"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即启动 FoldDesktop"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Messages]
ConfirmUninstall=您确认要卸载 %1 吗？%n%n卸载只会移除程序本身，不会删除已收纳的桌面文件、堆叠配置和用户设置。%n%n如果您不再使用 FoldDesktop，建议先在软件中执行“还原所有已收纳的桌面文件”。
UninstalledAll=FoldDesktop 已从您的计算机中卸载。%n%n您的桌面文件、堆叠配置和设置仍保留在本地 AppData 的 FoldDesktop 目录中，不会被卸载程序删除。

[Code]
procedure CleanupOwnRegistryEntries();
var
  exePath: string;
  valueData: string;
begin
  exePath := Lowercase(ExpandConstant('{app}\FoldDesktop.exe'));

  // Remove the autostart value only if it points to this installation.
  if RegQueryStringValue(HKEY_CURRENT_USER,
    'Software\Microsoft\Windows\CurrentVersion\Run', 'FoldDesktop', valueData) then
  begin
    if Pos(exePath, Lowercase(valueData)) > 0 then
      RegDeleteValue(HKEY_CURRENT_USER,
        'Software\Microsoft\Windows\CurrentVersion\Run', 'FoldDesktop');
  end;

  // Remove the desktop "new stack" shell verb only if it points to this installation.
  if RegQueryStringValue(HKEY_CURRENT_USER,
    'Software\Classes\Directory\Background\shell\FoldDesktopNewStack\command', '', valueData) then
  begin
    if Pos(exePath, Lowercase(valueData)) > 0 then
      RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER,
        'Software\Classes\Directory\Background\shell\FoldDesktopNewStack');
  end;

  // Remove the desktop settings shell verb only if it points to this installation.
  if RegQueryStringValue(HKEY_CURRENT_USER,
    'Software\Classes\Directory\Background\shell\FoldDesktopSettings\command', '', valueData) then
  begin
    if Pos(exePath, Lowercase(valueData)) > 0 then
      RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER,
        'Software\Classes\Directory\Background\shell\FoldDesktopSettings');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    CleanupOwnRegistryEntries();
end;

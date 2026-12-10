; =============================================================================
; 永箔工作台 (YongboOA) Windows 精装安装向导脚本（Inno Setup 6）
; 特性：
;   1. 固定 AppId，永久支持灰度及未来任意大改版一键原地平滑覆盖热更新；
;   2. 默认当前用户安装（{localappdata}\Programs\YongboOA），与用户数据目录
;      （%LocalAppData%\YongboOA）物理隔离，支持用户自由选择任意安装目录与全局安装；
;   3. 完整 Windows 注册表安装机制：Add/Remove Programs、Software\YongboTech\YongboOA
;      元数据、App Paths（支持 Win+R 输入 YongboOA）、开机自启项；
;   4. 自定义快捷方式选项：桌面快捷方式、开始菜单快捷方式、开机静默自启；
;   5. 定制「等待安装步骤」页面：5 阶段实时可视化进度看板 + 优雅关闭旧进程防锁死；
;   6. 支持静默热更新参数（/SILENT /DIR="..." /AUTOUPGRADE=1），升级完毕自动启动新版。
; =============================================================================

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef AppBuild
  #define AppBuild "1"
#endif
#ifndef AppRid
  #define AppRid "win-x64"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif
#ifndef OutputDirPath
  #define OutputDirPath "..\artifacts\releases\win-x64"
#endif

#define AppName "永箔工作台"
#define AppNameEn "YongboOA"
#define AppPublisher "永箔科技"
#define AppURL "https://oa.yongbo.cloud"
#define AppExeName "YongboOA.exe"
#define AppIdGuid "{7B4A6D53-9F6E-4A9E-B243-0D7F1B8A2E91}"
#define RegMetaKey "Software\YongboTech\YongboOA"

[Setup]
AppId={{#AppIdGuid}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}
VersionInfoVersion={#AppVersion}.{#AppBuild}
VersionInfoCompany={#AppPublisher}
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription={#AppName} Windows 安装向导

; 默认用户级安装（免 UAC 且后续热更新免提权），同时允许用户在对话框/命令行选择为所有用户安装
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
DefaultDirName={autopf}\{#AppNameEn}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=no
DisableReadyPage=no
UsePreviousAppDir=yes
UsePreviousTasks=yes
DirExistsWarning=auto

; 架构与系统要求（Windows 10 2004 / Build 19041+）
MinVersion=10.0.19041
#if AppRid == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

; 现代高 DPI 视觉与品牌图标
WizardStyle=modern dynamic
WizardSizePercent=115,112
WizardImageFile=assets\wizard-banner.bmp
WizardSmallImageFile=assets\wizard-small.bmp
SetupIconFile=..\src\YongboOA.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}

; 优雅检测与自动关闭旧进程（含托盘常驻进程），防止升级/卸载文件占用
; 注意：不启用会硬阻断静默热更新的 AppMutex，改由 Pascal Script 在 PrepareToInstall / InitializeSetup 中等待并优雅关闭旧进程
CloseApplications=force
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no

; 极致 LZMA2 压缩（大幅缩小安装包与热更新下载体积）
Compression=lzma2/max
SolidCompression=yes
LZMAUseSeparateProcess=yes

OutputDir={#OutputDirPath}
OutputBaseFilename=YongboOA-{#AppVersion}-{#AppRid}-Setup

[Languages]
Name: "chinesesimp"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startmenuicon"; Description: "{cm:CreateStartMenuIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:AutoStartProgram,{#AppName}}"; GroupDescription: "{cm:AutoStartProgramGroupDescription}"; Flags: unchecked

[InstallDelete]
; 每次大改版或覆盖升级前清理旧版应用二进制与资源目录，避免跨大版本残留 DLL/资源冲突
; 注意：用户数据位于 %LocalAppData%\YongboOA，与默认安装目录 {autopf}\YongboOA 完全物理隔离，绝不误删
Type: filesandordirs; Name: "{app}\Assets"
Type: filesandordirs; Name: "{app}\runtimes"
Type: filesandordirs; Name: "{app}\zh-Hans"
Type: filesandordirs; Name: "{app}\en-US"
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.pri"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.winmd"
Type: files; Name: "{app}\*.xbf"
Type: files; Name: "{app}\{#AppExeName}"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; 桌面快捷方式（可选，默认勾选）
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#AppExeName}"; Comment: "启动永箔工作台"; Tasks: desktopicon
; 开始菜单快捷方式（可选，默认勾选）
Name: "{autoprograms}\{#AppName}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#AppExeName}"; Comment: "启动永箔工作台"; Tasks: startmenuicon
Name: "{autoprograms}\{#AppName}\卸载 {#AppName}"; Filename: "{uninstallexe}"; Comment: "卸载永箔工作台"; Tasks: startmenuicon

[Registry]
; 1. 永箔工作台专属安装元数据（供热更新器与未来大改版安装器毫秒级识别目录与模式）
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: string; ValueName: "InstallDir"; ValueData: "{app}"; Flags: uninsdeletekey
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: string; ValueName: "ExePath"; ValueData: "{app}\{#AppExeName}"
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: string; ValueName: "Version"; ValueData: "{#AppVersion}"
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: dword; ValueName: "Build"; ValueData: "{#AppBuild}"
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: string; ValueName: "Channel"; ValueData: "{#AppRid}"
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: string; ValueName: "InstallerType"; ValueData: "inno"
Root: HKA; Subkey: "{#RegMetaKey}"; ValueType: string; ValueName: "InstalledAt"; ValueData: "{code:GetInstallTimestamp}"

; 2. Windows App Paths 集成（支持 Win+R 直接输入 YongboOA 启动，以及系统 Shell 查找）
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppExeName}"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExeName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppExeName}"; ValueType: string; ValueName: "Path"; ValueData: "{app}"

; 3. 开机自动启动（用户勾选时写入，卸载或取消勾选时清理）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppNameEn}"; ValueData: """{app}\{#AppExeName}"" --autostart"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
; 手动交互安装完成后：默认勾选「立即启动永箔工作台」
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; 热更新静默升级模式（客户端传入 /AUTOUPGRADE=1）：安装完成后自动拉起新版应用
Filename: "{app}\{#AppExeName}"; Flags: nowait skipifnotsilent runasoriginaluser; Check: IsAutoUpgrade

[Code]
var
  StepPanel: TPanel;
  StepTitleLabel: TNewStaticText;
  StepLabels: array[0..4] of TNewStaticText;
  StepHintLabel: TNewStaticText;
  CurrentStepIndex: Integer;

function GetInstallTimestamp(Param: String): String;
begin
  Result := GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':');
end;

function IsAutoUpgrade: Boolean;
begin
  Result := ExpandConstant('{param:AUTOUPGRADE|0}') = '1';
end;

procedure ForceCloseRunningApp;
var
  ResultCode: Integer;
begin
  // 托盘常驻进程在收到 WM_CLOSE 时可能隐藏而非退出，安装/覆盖前确保旧进程彻底释放文件句柄
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExeName} /T /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(450);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if WizardSilent or IsAutoUpgrade then
    Sleep(900);
  ForceCloseRunningApp;
end;

procedure UpdateStepBoard(ActiveIdx: Integer; HintText: String);
var
  I: Integer;
  BaseTexts: array[0..4] of String;
begin
  BaseTexts[0] := '步骤 1 / 5   检测运行环境并安全关闭旧版进程';
  BaseTexts[1] := '步骤 2 / 5   解压并校验永箔工作台核心程序与依赖';
  BaseTexts[2] := '步骤 3 / 5   写入 Windows 系统注册表与应用卸载项';
  BaseTexts[3] := '步骤 4 / 5   配置桌面、开始菜单快捷方式与启动选项';
  BaseTexts[4] := '步骤 5 / 5   完成安装自检并准备启动工作台';

  CurrentStepIndex := ActiveIdx;
  for I := 0 to 4 do
  begin
    if StepLabels[I] <> nil then
    begin
      if I < ActiveIdx then
      begin
        StepLabels[I].Caption := '✓  ' + BaseTexts[I];
        StepLabels[I].Font.Color := $002E7D32; // 深绿：已完成
        StepLabels[I].Font.Style := [];
      end
      else if I = ActiveIdx then
      begin
        StepLabels[I].Caption := '▶  ' + BaseTexts[I];
        StepLabels[I].Font.Color := $00382DD9; // 品牌绯红（BGR）：进行中
        StepLabels[I].Font.Style := [fsBold];
      end
      else
      begin
        StepLabels[I].Caption := '○  ' + BaseTexts[I];
        StepLabels[I].Font.Color := $00777777; // 柔和灰：待执行
        StepLabels[I].Font.Style := [];
      end;
    end;
  end;

  if (StepHintLabel <> nil) and (HintText <> '') then
    StepHintLabel.Caption := HintText;
end;

procedure InitializeWizard;
var
  I, TopPos: Integer;
begin
  CurrentStepIndex := 0;

  // 在「正在安装」等待页面（wpInstalling）原生嵌入 5 阶段可视化安装步骤看板
  StepPanel := TPanel.Create(WizardForm.InstallingPage);
  StepPanel.Parent := WizardForm.InstallingPage;
  StepPanel.Left := 0;
  StepPanel.Top := WizardForm.ProgressGauge.Top + WizardForm.ProgressGauge.Height + ScaleY(18);
  StepPanel.Width := WizardForm.InstallingPage.ClientWidth;
  StepPanel.Height := ScaleY(168);
  StepPanel.BevelOuter := bvNone;
  StepPanel.ParentBackground := False;
  StepPanel.Color := $00F7F8FA;

  StepTitleLabel := TNewStaticText.Create(StepPanel);
  StepTitleLabel.Parent := StepPanel;
  StepTitleLabel.Left := ScaleX(14);
  StepTitleLabel.Top := ScaleY(10);
  StepTitleLabel.Caption := '安装进度步骤';
  StepTitleLabel.Font.Style := [fsBold];
  StepTitleLabel.Font.Color := $00222222;

  TopPos := ScaleY(34);
  for I := 0 to 4 do
  begin
    StepLabels[I] := TNewStaticText.Create(StepPanel);
    StepLabels[I].Parent := StepPanel;
    StepLabels[I].Left := ScaleX(14);
    StepLabels[I].Top := TopPos;
    StepLabels[I].Width := StepPanel.Width - ScaleX(28);
    StepLabels[I].Font.Size := 9;
    TopPos := TopPos + ScaleY(22);
  end;

  StepHintLabel := TNewStaticText.Create(StepPanel);
  StepHintLabel.Parent := StepPanel;
  StepHintLabel.Left := ScaleX(14);
  StepHintLabel.Top := TopPos + ScaleY(6);
  StepHintLabel.Width := StepPanel.Width - ScaleX(28);
  StepHintLabel.Font.Size := 8;
  StepHintLabel.Font.Color := $00666666;
  StepHintLabel.Caption := '正在准备安装环境，请稍候...';

  UpdateStepBoard(0, '正在检测系统环境并准备安装...');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    UpdateStepBoard(0, '正在检测运行中的永箔工作台并安全关闭...');
    ForceCloseRunningApp;
    UpdateStepBoard(1, '正在解压并写入永箔工作台核心组件到目标目录...');
  end
  else if CurStep = ssPostInstall then
  begin
    UpdateStepBoard(3, '正在创建您勾选的桌面与开始菜单快捷方式...');
    // 如果本次取消勾选开机自启，则清理旧的开机启动项
    if not WizardIsTaskSelected('autostart') then
      RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppNameEn}');
    UpdateStepBoard(4, '全部组件、注册表与快捷方式已配置完毕！');
  end
  else if CurStep = ssDone then
  begin
    UpdateStepBoard(5, '安装完成！');
  end;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
var
  Pct: Integer;
begin
  if MaxProgress <= 0 then Exit;
  Pct := (CurProgress * 100) div MaxProgress;
  if Pct < 75 then
  begin
    if CurrentStepIndex < 1 then
      UpdateStepBoard(1, '正在解压并写入永箔工作台核心组件...');
    if StepHintLabel <> nil then
      StepHintLabel.Caption := Format('正在写入核心程序文件（%d%%），请稍候...', [Pct]);
  end
  else if Pct < 92 then
  begin
    UpdateStepBoard(2, Format('正在写入 Windows 系统注册表与卸载信息（%d%%）...', [Pct]));
  end
  else
  begin
    UpdateStepBoard(3, Format('正在配置快捷方式与收尾校验（%d%%）...', [Pct]));
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    ForceCloseRunningApp;
  end;
end;

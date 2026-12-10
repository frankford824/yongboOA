; *** Inno Setup 6.5+ Simplified Chinese Messages (YongboOA) ***

[LangOptions]
LanguageName=简体中文
LanguageID=$0804
LanguageCodePage=936
DialogFontName=Microsoft YaHei UI
DialogFontSize=9
WelcomeFontName=Microsoft YaHei UI
WelcomeFontSize=13

[Messages]

; *** Application titles
SetupAppTitle=安装
SetupWindowTitle=%1 安装向导
UninstallAppTitle=卸载
UninstallAppFullTitle=卸载 %1

; *** Misc. common
InformationTitle=提示
ConfirmTitle=确认
ErrorTitle=错误

; *** SetupLdr messages
SetupLdrStartupMessage=即将安装 %1，是否继续？
LdrCannotCreateTemp=无法创建临时文件，安装已中止
LdrCannotExecTemp=无法在临时目录中执行文件，安装已中止
HelpTextNote=

; *** Startup error messages
LastErrorMessage=%1。%n%n错误 %2：%3
SetupFileMissing=安装目录中缺少文件 %1，请重新获取完整安装包。
SetupFileCorrupt=安装文件已损坏，请重新下载安装包。
SetupFileCorruptOrWrongVer=安装文件已损坏，或与当前安装程序版本不兼容。
InvalidParameter=命令行包含无效参数：%n%n%1
SetupAlreadyRunning=安装程序已在运行中。
WindowsVersionNotSupported=本程序不支持当前 Windows 版本。
WindowsServicePackRequired=本程序需要 %1 Service Pack %2 或更高版本。
NotOnThisPlatform=本程序无法在 %1 上运行。
OnlyOnThisPlatform=本程序必须在 %1 上运行。
OnlyOnTheseArchitectures=本程序仅支持以下处理器架构的 Windows 系统：%n%n%1
WinVersionTooLowError=本程序需要 %1 %2 或更高版本。
WinVersionTooHighError=本程序无法安装在 %1 %2 或更高版本上。
AdminPrivilegesRequired=安装本程序需要管理员权限。
PowerUserPrivilegesRequired=安装本程序需要管理员或高级用户权限。
SetupAppRunningError=检测到 %1 正在运行。%n%n请先关闭所有运行中的窗口与托盘进程，然后点击「确定」继续，或点击「取消」退出。
UninstallAppRunningError=检测到 %1 正在运行。%n%n请先关闭所有运行中的窗口与托盘进程，然后点击「确定」继续，或点击「取消」退出。

; *** Startup questions
PrivilegesRequiredOverrideTitle=选择安装范围
PrivilegesRequiredOverrideInstruction=请选择安装模式
PrivilegesRequiredOverrideText1=%1 可以为本机所有用户安装（需要管理员权限），或仅为当前用户安装。
PrivilegesRequiredOverrideText2=%1 可以仅为当前用户安装（推荐，免管理员弹窗自动热更新），或为所有用户安装。
PrivilegesRequiredOverrideAllUsers=为所有用户安装(&A)
PrivilegesRequiredOverrideAllUsersRecommended=为所有用户安装（推荐）(&A)
PrivilegesRequiredOverrideCurrentUser=仅为我安装(&M)
PrivilegesRequiredOverrideCurrentUserRecommended=仅为我安装（推荐）(&M)

; *** Misc. errors
ErrorCreatingDir=无法创建目录 "%1"
ErrorTooManyFilesInDir=目录 "%1" 中文件过多，无法继续创建文件

; *** Setup common messages
ExitSetupTitle=退出安装
ExitSetupMessage=安装尚未完成，现在退出将不会安装本程序。%n%n确定要退出安装向导吗？
AboutSetupMenuItem=关于安装程序(&A)...
AboutSetupTitle=关于安装程序
AboutSetupMessage=%1 版本 %2%n%3%n%n%1 主页：%n%4
AboutSetupNote=
TranslatorNote=

; *** Buttons
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=立即安装(&I)
ButtonOK=确定
ButtonCancel=取消
ButtonYes=是(&Y)
ButtonYesToAll=全是(&A)
ButtonNo=否(&N)
ButtonNoToAll=全否(&O)
ButtonFinish=完成(&F)
ButtonBrowse=浏览(&B)...
ButtonWizardBrowse=浏览(&R)...
ButtonNewFolder=新建文件夹(&M)

; *** "Select Language" dialog messages
SelectLanguageTitle=选择安装语言
SelectLanguageLabel=请选择安装过程中使用的语言。

; *** Common wizard text
ClickNext=点击「下一步」继续，或点击「取消」退出安装。
BeveledLabel=永箔科技 · 永箔工作台安装向导
BrowseDialogTitle=选择安装目录
BrowseDialogLabel=请在下方选择一个安装文件夹，然后点击「确定」。
NewFolderName=新建文件夹

; *** "Welcome" wizard page
WelcomeLabel1=欢迎使用 [name] 安装向导
WelcomeLabel2=本向导将在您的计算机上安装 [name/ver]。%n%n接下来您可以自由选择自定义安装目录、桌面与开始菜单快捷方式以及开机启动选项。所有应用配置与登录数据将独立存放，后续热更新与版本大改版均支持一键原地升级，无需重新卸载安装。

; *** "Password" wizard page
WizardPassword=安装密码
PasswordLabel1=此安装包受密码保护。
PasswordLabel3=请输入安装密码，然后点击「下一步」继续。
PasswordEditLabel=密码(&P)：
IncorrectPassword=密码不正确，请重试。

; *** "License Agreement" wizard page
WizardLicense=许可协议
LicenseLabel=继续安装前请阅读以下重要信息。
LicenseLabel3=请仔细阅读以下许可协议，您必须同意协议条款才能继续安装。
LicenseAccepted=我同意此协议(&A)
LicenseNotAccepted=我不同意此协议(&D)

; *** "Information" wizard pages
WizardInfoBefore=安装说明
InfoBeforeLabel=继续之前请阅读以下重要信息。
InfoBeforeClickLabel=准备好继续安装后，请点击「下一步」。
WizardInfoAfter=版本说明
InfoAfterLabel=继续之前请阅读以下重要信息。
InfoAfterClickLabel=准备好后，请点击「下一步」。

; *** "User Information" wizard page
WizardUserInfo=用户信息
UserInfoDesc=请输入您的信息。
UserInfoName=用户名(&U)：
UserInfoOrg=组织(&O)：
UserInfoSerial=序列号(&S)：
UserInfoNameRequired=必须输入用户名。

; *** "Select Destination Location" wizard page
WizardSelectDir=选择安装位置
SelectDirDesc=您希望将 [name] 安装到哪个目录？
SelectDirLabel3=安装程序将把 [name] 安装到以下文件夹中（支持自定义任意磁盘与目录）：
SelectDirBrowseLabel=点击「下一步」继续。如需更改安装路径，请点击「浏览」。
DiskSpaceGBLabel=至少需要 [gb] GB 可用磁盘空间。
DiskSpaceMBLabel=至少需要 [mb] MB 可用磁盘空间。
CannotInstallToNetworkDrive=无法安装到网络驱动器。
CannotInstallToUNCPath=无法安装到 UNC 网络路径。
InvalidPath=请输入包含盘符的完整路径，例如：%n%nD:\Apps\YongboOA
InvalidDrive=所选驱动器不存在或无法访问，请重新选择。
DiskSpaceWarningTitle=磁盘空间不足
DiskSpaceWarning=安装至少需要 %1 KB 可用空间，但目标驱动器仅剩 %2 KB。%n%n仍要继续吗？
DirNameTooLong=文件夹名称或路径过长。
InvalidDirName=文件夹名称无效。
BadDirName32=文件夹名称不能包含以下字符：%n%n%1
DirExistsTitle=目标文件夹已存在
DirExists=文件夹：%n%n%1%n%n已存在。是否仍要安装到此目录？（升级覆盖旧版本请选「是」）
DirDoesntExistTitle=文件夹不存在
DirDoesntExist=文件夹：%n%n%1%n%n不存在，是否立即创建？

; *** "Select Components" wizard page
WizardSelectComponents=选择组件
SelectComponentsDesc=请选择要安装的组件。
SelectComponentsLabel2=勾选需要安装的组件，然后点击「下一步」。
FullInstallation=完整安装
CompactInstallation=精简安装
CustomInstallation=自定义安装
NoUninstallWarningTitle=组件已存在
NoUninstallWarning=检测到以下组件已安装：%n%n%1%n%n取消勾选不会卸载这些组件，是否继续？
ComponentSize1=%1 KB
ComponentSize2=%1 MB
ComponentsDiskSpaceGBLabel=当前选择至少需要 [gb] GB 可用空间。
ComponentsDiskSpaceMBLabel=当前选择至少需要 [mb] MB 可用空间。

; *** "Select Additional Tasks" wizard page
WizardSelectTasks=快捷方式与启动选项
SelectTasksDesc=配置桌面快捷方式、开始菜单及开机自启
SelectTasksLabel2=请勾选您希望安装程序在安装 [name] 时创建的快捷方式与附加选项，然后点击「下一步」：

; *** "Select Start Menu Folder" wizard page
WizardSelectProgramGroup=选择开始菜单文件夹
SelectStartMenuFolderDesc=快捷方式应放置在开始菜单的哪个文件夹？
SelectStartMenuFolderLabel3=安装程序将在以下开始菜单文件夹中创建程序快捷方式。
SelectStartMenuFolderBrowseLabel=点击「下一步」继续，或点击「浏览」选择其他文件夹。
MustEnterGroupName=请输入文件夹名称。
GroupNameTooLong=文件夹名称或路径过长。
InvalidGroupName=文件夹名称无效。
BadGroupName=文件夹名称不能包含以下字符：%n%n%1
NoProgramGroupCheck2=不创建开始菜单文件夹(&D)

; *** "Ready to Install" wizard page
WizardReady=确认安装配置
ReadyLabel1=一切准备就绪，即将开始安装 [name]。
ReadyLabel2a=请核对下方安装目录与快捷方式配置，点击「立即安装」开始部署，或点击「上一步」修改。
ReadyLabel2b=点击「立即安装」开始部署。
ReadyMemoUserInfo=用户信息：
ReadyMemoDir=安装目录：
ReadyMemoType=安装类型：
ReadyMemoComponents=已选组件：
ReadyMemoGroup=开始菜单文件夹：
ReadyMemoTasks=快捷方式与启动选项：

; *** Download / Extract
DownloadingLabel2=正在下载文件...
ButtonStopDownload=停止下载(&S)
StopDownload=确定要停止下载吗？
ErrorDownloadAborted=下载已中止
ErrorDownloadFailed=下载失败：%1 %2
ErrorDownloadSizeFailed=获取文件大小失败：%1 %2
ErrorProgress=进度异常：%1 / %2
ErrorFileSize=文件大小不匹配：预期 %1，实际 %2
ExtractingLabel=正在解压文件...
ButtonStopExtraction=停止解压(&S)
StopExtraction=确定要停止解压吗？
ErrorExtractionAborted=解压已中止
ErrorExtractionFailed=解压失败：%1
ArchiveIncorrectPassword=压缩包密码错误
ArchiveIsCorrupted=压缩包已损坏
ArchiveUnsupportedFormat=不支持的压缩包格式

; *** "Preparing to Install" wizard page
WizardPreparing=正在准备安装
PreparingDesc=安装程序正在检测系统环境并准备部署 [name]...
PreviousInstallNotCompleted=检测到之前有未完成的系统安装或卸载，需要重启计算机后才能继续。%n%n重启后请重新运行安装程序。
CannotContinue=无法继续安装，请点击「取消」退出。
ApplicationsFound=检测到以下程序正在使用待更新文件，建议允许安装程序自动关闭它们。
ApplicationsFound2=检测到以下程序正在使用待更新文件，建议允许安装程序自动关闭，安装完成后将自动重启。
CloseApplications=自动关闭运行中的程序(&A)
DontCloseApplications=不关闭程序(&D)
ErrorCloseApplications=未能自动关闭全部相关进程，请手动退出永箔工作台后重试。
PrepareToInstallNeedsRestart=需要重启计算机才能完成安装。是否立即重启？

; *** "Installing" wizard page
WizardInstalling=正在安装永箔工作台
InstallingLabel=正在为您完成部署，请稍候片刻（通常仅需数秒）...

; *** "Setup Completed" wizard page
FinishedHeadingLabel=[name] 已安装完成
FinishedLabelNoIcons=已在您的计算机上成功安装 [name]。
FinishedLabel=已在您的计算机上成功安装 [name]，您现在可以通过桌面或开始菜单快捷方式随时启动。
ClickFinish=点击「完成」退出安装向导。
FinishedRestartLabel=需要重启计算机以完成 [name] 的安装，是否立即重启？
FinishedRestartMessage=需要重启计算机以完成 [name] 的安装。%n%n是否立即重启？
ShowReadmeCheck=查看说明文档
YesRadio=是，立即重启计算机(&Y)
NoRadio=否，稍后手动重启(&N)
RunEntryExec=立即启动 %1
RunEntryShellExec=查看 %1

; *** Next Disk
ChangeDiskTitle=需要下一张磁盘
SelectDiskLabel2=请插入磁盘 %1 并点击「确定」。
PathLabel=路径(&P)：
FileNotInDir2=在 "%2" 中未找到文件 "%1"。
SelectDirectoryLabel=请指定下一张磁盘的位置。

; *** Installation phase messages
SetupAborted=安装未完成。%n%n请解决问题后重新运行安装程序。
AbortRetryIgnoreSelectAction=选择操作
AbortRetryIgnoreRetry=重试(&T)
AbortRetryIgnoreIgnore=忽略并继续(&I)
AbortRetryIgnoreCancel=取消安装
RetryCancelSelectAction=选择操作
RetryCancelRetry=重试(&T)
RetryCancelCancel=取消

; *** Installation status messages
StatusClosingApplications=正在安全关闭运行中的旧版进程...
StatusCreateDirs=正在创建安装目录...
StatusExtractFiles=正在解压并写入永箔工作台核心组件...
StatusDownloadFiles=正在下载文件...
StatusCreateIcons=正在创建桌面与开始菜单快捷方式...
StatusCreateIniEntries=正在写入配置文件...
StatusCreateRegistryEntries=正在写入 Windows 系统注册表与应用信息...
StatusRegisterFiles=正在注册组件...
StatusSavingUninstall=正在写入系统卸载信息（应用和功能）...
StatusRunProgram=正在完成安装收尾与健康校验...
StatusRestartingApplications=正在重新启动程序...
StatusRollback=正在回滚更改...

; *** Misc. errors
ErrorInternal2=内部错误：%1
ErrorFunctionFailedNoCode=%1 失败
ErrorFunctionFailed=%1 失败；错误码 %2
ErrorFunctionFailedWithMessage=%1 失败；错误码 %2。%n%3
ErrorExecutingProgram=无法执行文件：%n%1

; *** Registry errors
ErrorRegOpenKey=无法打开注册表项：%n%1\%2
ErrorRegCreateKey=无法创建注册表项：%n%1\%2
ErrorRegWriteKey=无法写入注册表项：%n%1\%2

; *** INI errors
ErrorIniEntry=无法在文件 "%1" 中创建配置项。

; *** File copying errors
FileAbortRetryIgnoreSkipNotRecommended=跳过此文件（不推荐）(&S)
FileAbortRetryIgnoreIgnoreNotRecommended=忽略错误并继续（不推荐）(&I)
SourceIsCorrupted=源文件已损坏
SourceDoesntExist=源文件 "%1" 不存在
SourceVerificationFailed=源文件校验失败：%1
VerificationSignatureDoesntExist=签名文件 "%1" 不存在
VerificationSignatureInvalid=签名文件 "%1" 无效
VerificationKeyNotFound=签名文件 "%1" 使用了未知密钥
VerificationFileNameIncorrect=文件名不匹配
VerificationFileTagIncorrect=文件标签不匹配
VerificationFileSizeIncorrect=文件大小不匹配
VerificationFileHashIncorrect=文件哈希不匹配
ExistingFileReadOnly2=目标文件为只读，无法覆盖。
ExistingFileReadOnlyRetry=移除只读属性并重试(&R)
ExistingFileReadOnlyKeepExisting=保留现有文件(&K)
ErrorReadingExistingDest=读取现有文件时出错：
FileExistsSelectAction=选择操作
FileExists2=文件已存在。
FileExistsOverwriteExisting=覆盖现有文件(&O)
FileExistsKeepExisting=保留现有文件(&K)
FileExistsOverwriteOrKeepAll=后续冲突均执行此操作(&D)
ExistingFileNewerSelectAction=选择操作
ExistingFileNewer2=现有文件比安装包中的文件更新。
ExistingFileNewerOverwriteExisting=覆盖现有文件(&O)
ExistingFileNewerKeepExisting=保留现有文件（推荐）(&K)
ExistingFileNewerOverwriteOrKeepAll=后续冲突均执行此操作(&D)
ErrorChangingAttr=更改文件属性时出错：
ErrorCreatingTemp=在目标目录创建临时文件时出错：
ErrorReadingSource=读取源文件时出错：
ErrorCopying=复制文件时出错：
ErrorDownloading=下载文件时出错：
ErrorExtracting=解压文件时出错：
ErrorReplacingExistingFile=替换现有文件时出错：
ErrorRestartReplace=重启替换失败：
ErrorRenamingTemp=重命名临时文件时出错：
ErrorRegisterServer=无法注册 DLL/OCX：%1
ErrorRegSvr32Failed=RegSvr32 失败，退出码 %1
ErrorRegisterTypeLib=无法注册类型库：%1

; *** Uninstall display name markings
UninstallDisplayNameMark=%1 (%2)
UninstallDisplayNameMarks=%1 (%2, %3)
UninstallDisplayNameMark32Bit=32 位
UninstallDisplayNameMark64Bit=64 位
UninstallDisplayNameMarkAllUsers=所有用户
UninstallDisplayNameMarkCurrentUser=当前用户

; *** Post-installation errors
ErrorOpeningReadme=无法打开说明文档。
ErrorRestartingComputer=无法自动重启计算机，请手动重启。

; *** Uninstaller messages
UninstallNotFound=文件 "%1" 不存在，无法卸载。
UninstallOpenError=无法打开文件 "%1"，无法卸载。
UninstallUnsupportedVer=卸载日志文件 "%1" 格式不兼容，无法卸载。
UninstallUnknownEntry=卸载日志中遇到未知条目 (%1)。
ConfirmUninstall=确定要从您的计算机上卸载 %1 吗？（个人工作台配置与本地缓存将保留，不会误删）
UninstallOnlyOnWin64=此程序仅支持在 64 位 Windows 上卸载。
OnlyAdminCanUninstall=此安装需要管理员权限才能卸载。
UninstallStatusLabel=正在卸载 %1，请稍候...
UninstalledAll=已成功卸载 %1。
UninstalledMost=%1 卸载完成。%n%n部分文件或目录未能移除，可按需手动清理。
UninstalledAndNeedsRestart=需要重启计算机以完成 %1 的卸载，是否立即重启？
UninstallDataCorrupted=卸载数据 "%1" 已损坏，无法卸载。

; *** Uninstallation phase messages
ConfirmDeleteSharedFileTitle=移除共享文件？
ConfirmDeleteSharedFile2=系统显示以下共享文件已不再被其他程序使用，是否移除？
SharedFileNameLabel=文件名：
SharedFileLocationLabel=位置：
WizardUninstalling=卸载进度
StatusUninstalling=正在卸载 %1...

; *** Shutdown block reasons
ShutdownBlockReasonInstallingApp=正在安装 %1。
ShutdownBlockReasonUninstallingApp=正在卸载 %1。

[CustomMessages]
NameAndVersion=%1 %2
AdditionalIcons=快捷方式选项：
CreateDesktopIcon=创建桌面快捷方式(&D)
CreateStartMenuIcon=创建开始菜单快捷方式(&S)
CreateQuickLaunchIcon=创建快速启动栏图标(&Q)
ProgramOnTheWeb=%1 官方网站
UninstallProgram=卸载 %1
LaunchProgram=立即启动 %1
AssocFileExtension=将 %1 与 %2 文件关联(&A)
AssocingFileExtension=正在将 %1 与 %2 文件关联...
AutoStartProgramGroupDescription=开机与系统集成：
AutoStartProgram=开机自动启动 %1（静默驻留托盘）(&R)
AddonHostProgramNotFound=在所选目录中未找到 %1，仍要继续吗？

#if VER < EncodeVer(7, 1, 1)
  #error Inno Setup 7.1.1 or newer is required
#endif
#ifdef TrustedBuild
  #define Edition "Preview"
  #define EditionZh "预览版"
#else
  #define Edition "Unsigned preview"
  #define EditionZh "未签名独立安装预览版"
#endif

[Setup]
SetupArchitecture=x64
ArchitecturesAllowed=x64os
MinVersion=10.0.22621
AppId=studio.linelens.windows
AppName=LineLens
AppVersion={#Version}
AppVerName=LineLens {#Version} · {cm:Edition}
AppPublisher=WhatsFish
AppPublisherURL=https://whatsfish.github.io/LineLens/
AppSupportURL=https://github.com/WhatsFish/LineLens/issues
AppUpdatesURL=https://whatsfish.github.io/LineLens/#guide
VersionInfoVersion={#Version}.0
VersionInfoTextVersion={#Version}.0
VersionInfoDescription=LineLens {#Version} · {#Edition}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\LineLens
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
DisableStartupPrompt=yes
ShowLanguageDialog=yes
LanguageDetectionMethod=none
UsePreviousLanguage=no
WizardStyle=modern dynamic
WizardSizePercent=105
WizardSmallImageFile={#Stage}\Icon.png
WizardSmallImageFileDynamicDark={#Stage}\Icon.png
WizardImageFile={#Stage}\Finish.png
WizardImageFileDynamicDark={#Stage}\Finish.png
SetupIconFile={#Stage}\LineLens.ico
UninstallDisplayIcon={app}\LineLens.ico
UninstallDisplayName=LineLens {#Version} · {cm:Edition}
SetupMutex=LineLensWindowsInstaller
CloseApplications=no
RestartApplications=no
Compression=lzma2
SolidCompression=yes
OutputDir={#Stage}\output
OutputBaseFilename={#OutputName}
#ifdef TrustedBuild
SignTool=LineLensTrusted
SignedUninstaller=yes
SignToolRetryCount=0
#endif

[Languages]
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
zh.WizardSelectTasks=安装 LineLens {#Version}
en.WizardSelectTasks=Install LineLens {#Version}
zh.SelectTasksDesc={#EditionZh} · Windows x64
en.SelectTasksDesc={#Edition} · Windows x64
zh.SelectTasksLabel2=仅为当前用户安装，完成后可从开始菜单打开。无需 Microsoft Store 或商店账户。%n%n已包含 .NET 和离线字幕识别模型。若已打开旧版，请先从系统托盘退出。升级将保留设置和单词本。
en.SelectTasksLabel2=Installs for your account only. Open LineLens from Start. No Microsoft Store account is needed.%n%nIncludes .NET and offline OCR. Exit LineLens from the system tray before upgrading. Your settings and notebook will be kept.
zh.FinishedHeadingLabel=LineLens 已安装
en.FinishedHeadingLabel=LineLens is installed
zh.FinishedLabel=在「本地取句」中打开示例，再点「识别字幕」即可试用离线识别。%n%n按 Alt+1 精读，按 Alt+2 跟看。授权后，「AI 提取」可发送字幕文字。只想本地跟看，请先在选窗时关闭提取。
en.FinishedLabel=Try the sample in 本地取句 and choose 识别字幕 for offline OCR.%n%nPress Alt+1 to study or Alt+2 to follow. With your permission, AI extraction can send captions to a model. Turn it off in the window picker to stay local.
zh.ConfirmUninstall=要卸载 %1 吗？设置和本地单词本会保留。
en.ConfirmUninstall=Uninstall %1? Your settings and local notebook will be kept.

[CustomMessages]
zh.Edition={#EditionZh}
en.Edition={#Edition}
zh.Launch=启动 LineLens
en.Launch=Launch LineLens
zh.CloseFirst=请从系统托盘退出 LineLens 后重试。
en.CloseFirst=Exit LineLens from the system tray and try again.
zh.NewerInstalled=已安装更高版本的 LineLens。请使用较新的安装程序。
en.NewerInstalled=A newer version of LineLens is installed. Use a newer installer.
zh.DownloadTitle=正在下载微软运行库
en.DownloadTitle=Downloading the Microsoft runtime
zh.DownloadInfo=Microsoft Visual C++ x64 · 下载后将校验文件
en.DownloadInfo=Microsoft Visual C++ x64 · Setup will verify the download.
zh.RuntimeHelp=请安装 Microsoft Visual C++ x64 14.44 或更高版本后重试。
en.RuntimeHelp=Install Microsoft Visual C++ x64 14.44 or later and try again.
zh.RuntimePrompt=离线字幕识别需要 Microsoft Visual C++ x64 运行库（14.44 或更高版本）。%n%n是否从微软下载约 25 MB 并打开运行库安装程序？可能需要管理员确认。%n选择“否”不会下载或安装任何组件。
en.RuntimePrompt=Offline OCR requires Microsoft Visual C++ x64 14.44 or later.%n%nDownload about 25 MB from Microsoft and open its installer? Administrator approval may be required.%nChoose No to skip the download and installation.
zh.DownloadFailed=运行库下载已取消或文件未通过校验。
en.DownloadFailed=The runtime download was canceled or failed verification.
zh.RestartRequired=运行库需要重启 Windows。请先重启，再安装 LineLens。
en.RestartRequired=Restart Windows to finish installing the runtime, then install LineLens.
zh.RuntimeFailed=运行库安装已取消或未成功（%1）。
en.RuntimeFailed=Runtime installation was canceled or failed (%1).

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Stage}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs
Source: "{#Stage}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs
Source: "{#Stage}\LineLens.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\LineLens"; Filename: "{app}\app\LineLens.exe"; WorkingDir: "{app}\app"; IconFilename: "{app}\LineLens.ico"
Name: "{userdesktop}\LineLens"; Filename: "{app}\app\LineLens.exe"; WorkingDir: "{app}\app"; IconFilename: "{app}\LineLens.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\app\LineLens.exe"; WorkingDir: "{app}\app"; Description: "{cm:Launch}"; Flags: postinstall nowait skipifsilent

[Code]
const
  RuntimeKey = 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
  RuntimeUrl = 'https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe';
  RuntimeHash = 'cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b';

var
  DownloadPage: TDownloadWizardPage;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(CustomMessage('DownloadTitle'), CustomMessage('DownloadInfo'), nil);
  DownloadPage.ShowBaseNameInsteadOfUrl := True;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
end;

function RecentRuntimeFile(const Name: String): Boolean;
var
  V: Int64;
begin
  Result := GetPackedVersion(ExpandConstant('{sys}\') + Name, V) and
    (ComparePackedVersion(V, PackVersionComponents(14, 44, 0, 0)) >= 0);
end;

function RuntimeReady: Boolean;
var
  Installed: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, RuntimeKey, 'Installed', Installed) and (Installed = 1) and
    RecentRuntimeFile('msvcp140.dll') and RecentRuntimeFile('msvcp140_1.dll') and
    RecentRuntimeFile('vcruntime140.dll') and RecentRuntimeFile('vcruntime140_1.dll');
end;

function InstallRuntime: String;
var
  Path, RuntimeHelp: String;
  ExitCode: Integer;
begin
  RuntimeHelp := CustomMessage('RuntimeHelp') + #13#10 + 'https://aka.ms/vs/17/release/vc_redist.x64.exe';
  Result := RuntimeHelp;
  if WizardSilent then Exit;
  if SuppressibleMsgBox(CustomMessage('RuntimePrompt'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then Exit;

  Path := ExpandConstant('{tmp}\VC_redist.x64.exe');
  DownloadPage.Clear;
  DownloadPage.Add(RuntimeUrl, 'VC_redist.x64.exe', RuntimeHash);
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      if CompareText(GetSHA256OfFile(Path), RuntimeHash) <> 0 then Exit;
    except
      Log(GetExceptionMessage);
      Result := CustomMessage('DownloadFailed') + #13#10 + RuntimeHelp;
      Exit;
    end;
  finally
    DownloadPage.Hide;
  end;

  if not ShellExec('open', Path, '/install /norestart', ExpandConstant('{tmp}'), SW_SHOWNORMAL,
      ewWaitUntilTerminated, ExitCode) then Exit;
  if (ExitCode = 3010) or (ExitCode = 1641) then
    Result := CustomMessage('RestartRequired')
  else if (ExitCode = 0) or (ExitCode = 1638) then begin
    if RuntimeReady then Result := '';
  end else
    Result := FmtMessage(CustomMessage('RuntimeFailed'), [IntToStr(ExitCode)]) + #13#10 + RuntimeHelp;
end;

function CanReplaceApp: Boolean;
var
  Path: String;
  Stream: TFileStream;
begin
  Path := ExpandConstant('{app}\app\LineLens.exe');
  Result := True;
  if not FileExists(Path) then Exit;
  try
    Stream := TFileStream.Create(Path, fmOpenReadWrite or fmShareExclusive);
    Stream.Free;
  except
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Previous: Int64;
begin
  Result := '';
  if not CanReplaceApp then
    Result := CustomMessage('CloseFirst')
  else if GetPackedVersion(ExpandConstant('{app}\app\LineLens.exe'), Previous) and
    (ComparePackedVersion(Previous, PackVersionComponents({#StringChange(Version, ".", ", ")}, 0)) > 0) then
    Result := CustomMessage('NewerInstalled')
  else if not RuntimeReady then
    Result := InstallRuntime;
end;

function InitializeUninstall: Boolean;
begin
  Result := CanReplaceApp;
  if not Result then SuppressibleMsgBox(CustomMessage('CloseFirst'), mbError, MB_OK, IDOK);
end;

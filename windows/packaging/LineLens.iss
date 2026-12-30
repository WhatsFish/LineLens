#if VER < EncodeVer(7, 1, 1)
  #error Inno Setup 7.1.1 or newer is required
#endif
#ifdef TrustedBuild
  #define Edition "预览版"
#else
  #define Edition "未签名独立安装预览版"
#endif

[Setup]
SetupArchitecture=x64
ArchitecturesAllowed=x64os
MinVersion=10.0.22621
AppId=studio.linelens.windows
AppName=LineLens
AppVersion={#Version}
AppVerName=LineLens {#Version} · {#Edition}
AppPublisher=WhatsFish
AppPublisherURL=https://whatsfish.github.io/LineLens/
AppSupportURL=https://github.com/WhatsFish/LineLens/issues
AppUpdatesURL=https://whatsfish.github.io/LineLens/#guide
VersionInfoVersion={#Version}.0
VersionInfoDescription=LineLens {#Version} · {#Edition}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\LineLens
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
DisableStartupPrompt=yes
ShowLanguageDialog=no
WizardStyle=modern dynamic
WizardSizePercent=105
WizardSmallImageFile={#Stage}\Icon.png
WizardSmallImageFileDynamicDark={#Stage}\Icon.png
WizardImageFile={#Stage}\Finish.png
WizardImageFileDynamicDark={#Stage}\Finish.png
SetupIconFile={#Stage}\LineLens.ico
UninstallDisplayIcon={app}\LineLens.ico
UninstallDisplayName=LineLens {#Version} · {#Edition}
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

[Messages]
WizardSelectTasks=安装 LineLens {#Version}
SelectTasksDesc={#Edition} · Windows x64
SelectTasksLabel2=仅为当前用户安装，完成后可从开始菜单打开。无需 Microsoft Store 或商店账户。%n%n已包含 .NET 和离线字幕识别模型。若已打开旧版，请先从系统托盘退出。升级将保留设置和单词本。
FinishedHeadingLabel=LineLens 已安装
FinishedLabel=在「本地取句」中打开示例，再点「识别字幕」即可试用离线识别。%n%n看视频时，按 Alt+1 精读，按 Alt+2 跟看。模型就绪时，「AI 提取」默认发送字幕文字。只想本地跟看，请先在「跟看视频」中关闭提取。
ConfirmUninstall=要卸载 %1 吗？设置和本地单词本会保留。

[Tasks]
Name: "desktopicon"; Description: "在桌面创建快捷方式"; Flags: unchecked

[Files]
Source: "{#Stage}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs
Source: "{#Stage}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs
Source: "{#Stage}\LineLens.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\LineLens"; Filename: "{app}\app\LineLens.exe"; WorkingDir: "{app}\app"; IconFilename: "{app}\LineLens.ico"
Name: "{userdesktop}\LineLens"; Filename: "{app}\app\LineLens.exe"; WorkingDir: "{app}\app"; IconFilename: "{app}\LineLens.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\app\LineLens.exe"; WorkingDir: "{app}\app"; Description: "启动 LineLens"; Flags: postinstall nowait skipifsilent

[Code]
const
  RuntimeKey = 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
  RuntimeUrl = 'https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe';
  RuntimeHash = 'cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b';
  RuntimeHelp = '请安装 Microsoft Visual C++ x64 14.44 或更高版本后重试。' + #13#10 +
    'https://aka.ms/vs/17/release/vc_redist.x64.exe';
  CloseFirst = '请从系统托盘退出 LineLens 后重试。';

var
  DownloadPage: TDownloadWizardPage;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage('正在下载微软运行库', 'Microsoft Visual C++ x64 · 下载后将校验文件', nil);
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
  Path: String;
  ExitCode: Integer;
begin
  Result := RuntimeHelp;
  if WizardSilent then Exit;
  if SuppressibleMsgBox('离线字幕识别需要 Microsoft Visual C++ x64 运行库（14.44 或更高版本）。' + #13#10#13#10 +
    '是否从微软下载约 25 MB 并打开运行库安装程序？可能需要管理员确认。' + #13#10 +
    '选择“否”不会下载或安装任何组件。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then Exit;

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
      Result := '运行库下载已取消或文件未通过校验。' + #13#10 + RuntimeHelp;
      Exit;
    end;
  finally
    DownloadPage.Hide;
  end;

  if not ShellExec('open', Path, '/install /norestart', ExpandConstant('{tmp}'), SW_SHOWNORMAL,
      ewWaitUntilTerminated, ExitCode) then Exit;
  if (ExitCode = 3010) or (ExitCode = 1641) then
    Result := '运行库需要重启 Windows。请先重启，再安装 LineLens。'
  else if (ExitCode = 0) or (ExitCode = 1638) then begin
    if RuntimeReady then Result := '';
  end else
    Result := Format('运行库安装已取消或未成功（%d）。', [ExitCode]) + #13#10 + RuntimeHelp;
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
    Result := CloseFirst
  else if GetPackedVersion(ExpandConstant('{app}\app\LineLens.exe'), Previous) and
    (ComparePackedVersion(Previous, PackVersionComponents({#StringChange(Version, ".", ", ")}, 0)) > 0) then
    Result := '已安装更高版本的 LineLens。请使用较新的安装程序。'
  else if not RuntimeReady then
    Result := InstallRuntime;
end;

function InitializeUninstall: Boolean;
begin
  Result := CanReplaceApp;
  if not Result then SuppressibleMsgBox(CloseFirst, mbError, MB_OK, IDOK);
end;

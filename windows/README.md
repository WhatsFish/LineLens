# LineLens for Windows · 字幕捕获原型

在本机双击 **`windows\run.cmd`**，点「打开示例」→「识别字幕」。示例是独立的真实窗口，应读出 **We decided to call it a day.**，可以选中复制。脚本会启动 .NET 构建并等待应用退出，首次还原 Windows SDK 引用需要联网。

要试其他视频，暂停在有英文字幕的位置，点击「视频窗口」下方的下拉框，选择播放器或浏览器窗口，再点「识别字幕」。窗口名后附有窗口句柄，用来区分同名窗口。切换标签、标题改变或窗口最小化后，请还原并重新选择。不会自动跟看。

## 工作范围

- 打开下拉框才列出窗口标题，不抓取缩略图。每次识别仅用 Windows Graphics Capture 截取所选窗口的一帧，不回退到桌面。画面只在内存中处理，不调用模型。
- 只读窗口底部 39%，优先浅色深底、水平居中的一至两行英文。使用系统 `en-US` OCR；装有 `zh-Hans-CN` 时，额外用中文 OCR 排除重叠的汉字行。中文与英文在同一文字行时可能整行被排除。窗口太小、网页视频未居中、低对比度、受保护内容都可能漏读。空结果不等于确认受保护。
- 这是未打包的开发验证，不是发行版。这里实测可以调用系统 OCR，但[微软仅正式支持具有包身份的桌面应用使用 Windows.Media.Ocr](https://learn.microsoft.com/uwp/api/windows.media.ocr)。正式分发前需验证带包身份的安装和运行，或替换 `SystemOcr`；捕获和 `Subtitles` 筛选可独立保留。

## 在另一台开发机上准备

Windows 11 22H2 或更新版本、x64、可用的交互式桌面、英语（美国）OCR，建议同时安装简体中文 OCR。已有 .NET 10 SDK 可直接启动。若没有，在 PowerShell 中按以下步骤将微软原版 SDK 安装到当前用户目录；不修改系统 PATH、执行策略或证书。

```powershell
$sdk = "$env:LOCALAPPDATA\LineLens\dotnet"
$zip = "$env:TEMP\LineLens-dotnet-sdk-10.0.405-win-x64.zip"
if ((Test-Path $sdk) -or (Test-Path $zip)) { throw 'SDK directory or download already exists' }
curl.exe --fail --location https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-win-x64.zip -o $zip
if ($LASTEXITCODE -ne 0) { throw 'Download failed' }
if ((Get-FileHash $zip -Algorithm SHA512).Hash -ne '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282') { throw 'SHA512 mismatch' }
New-Item -ItemType Directory -Path $sdk -ErrorAction Stop | Out-Null
tar.exe -xf $zip -C $sdk
if ($LASTEXITCODE -ne 0) { throw 'Extraction failed' }
Remove-Item -LiteralPath $zip
```

## 复现检查

在仓库根目录的 PowerShell 中运行。首次构建后，三组检查都可以离线运行，不需要账号、用户视频或 API Key。

```powershell
$sdk = "$env:LOCALAPPDATA\LineLens\dotnet"
if (Test-Path "$sdk\dotnet.exe") {
    $env:DOTNET_ROOT = $sdk
    $env:PATH = "$sdk;$env:PATH"
}
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build .\windows\Checks -c Release
dotnet run --project .\windows\Checks -c Release --no-build
dotnet run --project .\windows\Checks -c Release --no-build -- --live
dotnet run --project .\windows\Checks -c Release --no-build -- --video
```

不带参数只测文本清理与行合并。`--live` 只捕获检查程序自己的窗口，覆盖单行、双行、中英上下两种排列、纯中文、空白、播放器控件、主界面示例和窗口改名/关闭；可追加一个不存在的 PNG 路径保存主界面截图。`--video` 用系统媒体组件把两张自制字幕图编码成 8 秒 720p H.264 MP4，在 WPF 播放中两次截帧，结束后清理临时素材。

本机记录：Windows 11 x64（26200）、.NET SDK 10.0.405、英文和简中 OCR。上述检查通过；一次 946 × 573 的播放窗口实测如下。耗时为单次截帧和 OCR（含筛选），不是性能承诺。

| 播放位置 | 识别结果 | 截帧 | OCR |
| --- | --- | ---: | ---: |
| 1.04 s | See you tomorrow. | 175 ms | 49 ms |
| 5.05 s | We decided to call it a day. | 62 ms | 33 ms |

没有验证真实流媒体网站、第三方播放器、受保护视频、多显示器缩放、其他机器或 MSIX 安装。

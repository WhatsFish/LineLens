# 开发与发布

macOS 客户端位于仓库根目录，Windows 客户端位于 `windows/`。提交时请说明涉及的平台、用户会看到的变化、复现步骤和验证结果。

两端共同维护[项目记忆](PROJECT_MEMORY.md)。如果改动改变了产品取舍、跨端行为或可复用的排障经验，请在同一个 PR 更新相应段落。AI 开发会话从根目录的 [AGENTS.md](AGENTS.md) 开始。

## Windows 本地检查

请参阅 [Windows 环境准备](windows/README.md#在另一台开发机上准备)、[复现检查](windows/README.md#复现检查) 和 [Windows 打包说明](windows/packaging/README.md)。

## macOS 本地检查

在 Apple 芯片 Mac 的项目根目录执行下方命令。

| 命令 | 用途 |
| --- | --- |
| `bash scripts/tool.sh test` | 离线回归测试，覆盖字幕清理、历史去重、默认开关、重点与原句匹配、流式词条、服务地址 |
| `bash scripts/verify.sh` | 执行测试，生成 `.build/dist` 中的应用、DMG 和校验文件，并挂载验证签名、版本与快捷方式 |
| `bash scripts/tool.sh screenshots` | 用真实 SwiftUI 界面和固定例句更新 README 和官网共用的图片 |
| `python3 -m http.server 8080 --directory docs` | 预览静态官网 |

涉及系统权限、浮窗或模型调用的变更，请在本机验证一个视频窗口、一次指定查词、停止跟看和取消操作。CI 不需要账号、API Key 或录屏权限。

开发阶段暂不在 PR 或推送到 `main` 时自动运行 macOS CI，以本地检查为主。需要远程验证时，在 Actions → macOS CI → Run workflow 选择分支，或运行 `gh workflow run build.yml --ref main`。手动运行不会发布。恢复自动检查时，在 `.github/workflows/build.yml` 的 `on` 下恢复 `pull_request:`，在 `push` 下恢复 `branches: [main]`，保留现有标签和手动触发器。

## 更新素材

官网首页位于 docs/index.html，交互动效和照片位于 docs/motion/。发布时检查首页、留白版（?layout=studio）及两端下载链接。README 的实拍图为 docs/assets/scene.jpg。该图由用户提供，剧集画面归原权利人所有，独立于 MIT 源码许可。

两端共用[示例数据](design/scene.json)。[截图索引与更新步骤](design/README.md)列出每个场景和版本。`docs/assets/study.png` 是 README 的折叠示例，`docs/assets/icon.png` 是共用图标。替换图标时同步更新 `Icon.swift` 和 `Icon.png`。所有公开图片请使用可分享的数据。

## 发布 macOS 预览版

1. 更新 `Info.plist` 中的版本号及递增的构建号，并在 `CHANGELOG.md` 顶部新增同版本的 `## x.y.z` 小节。公开发布说明直接取该小节，需写清安装包签名状态。
2. 合并到 `main` 后，确认将要发布的提交和更新记录，运行 `python3 scripts/release.py` 预览正文。推送 `v*` 标签仍会自动运行 macOS CI，只有 `verify` 通过后才会发布预览版。
3. 在该提交上运行以下命令。CI 会校验版本、测试、打包、重新核对校验和，并发布标为预览的 GitHub Release。失败时先检查 Actions，已有版本请用新版本号修正。

```bash
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
git tag -a "v$version" -m "LineLens $version"
git push origin "v$version"
```

4. 从 Releases 下载 DMG 和同名 `.sha256`，在下载目录运行 `shasum -a 256 -c *.dmg.sha256`。核验安装、首次授权和已有配置升级。同步更新官网对应平台的安装包与发布说明链接。

`docs/` 合入主分支后由 Website 工作流部署到 GitHub Pages。项目启用 Issues，提供缺陷与建议模板。Dependabot 每月检查工作流依赖。

## macOS 正式分发与更新

正式版由维护者在自己的 Mac 上签发。GitHub 的 `v*` 预览工作流始终独立，预览包不会写入更新清单。应用从 `docs/appcast.xml` 检查新版本。每次递增构建号，更新日志中明确标出该次分发状态。

首次准备：

1. 在 Xcode → Settings → Accounts 中选择有权发布 LineLens 的开发者团队，在 Manage Certificates 中创建或导入有私钥的 Developer ID Application 证书。用 `security find-identity -v -p codesigning` 核对完整名称。
2. 在「终端」运行 `xcrun notarytool store-credentials LineLens`，按提示在本机输入 Apple 账号、对应 Team ID 和 App 专用密码，也可使用 App Store Connect API 密钥。凭据保存在本机钥匙串。
3. `bash scripts/sparkle.sh` 会取得校验过的 SDK。项目的更新签名使用登录钥匙串中 `studio.linelens.mac` 的 Sparkle 密钥，公钥在 Info.plist。用官方工具的备份流程把私钥保存到独立加密备份。勿将私钥放进仓库。换机先恢复同一把密钥。

发布步骤：

```bash
export LINELENS_SIGN_IDENTITY='Developer ID Application: 证书完整名称 (TEAMID)'
bash scripts/distribute.sh
```

脚本测试并签名应用及嵌套组件，分别提交应用和 DMG 公证、装订票据、验证 Gatekeeper，最后签署更新包。在另一台 Mac 上检查 `.build/stable` 里的 DMG。确认首次安装及权限引导后，在已与 origin/main 同步的发布提交上执行：

```bash
bash scripts/publish-stable.sh
```

该命令发布 `stable-版本号`，回下载比对文件后才推送更新清单。确认 Website 工作流成功，在旧版应用菜单点击「检查更新…」实测一次升级。脚本只面向 WhatsFish/LineLens；分叉项目必须更换更新地址、独立密钥、仓库和应用标识。

## 联合发布

以 0.8.0 为首个联合里程碑。大版本和次版本共用一个 stable-X.Y.Z 标签，GitHub Latest 留给联合版。小版本可按平台独立发布。Mac 补丁使用 stable-X.Y.Z 和 --latest=false，通过 Sparkle 更新。Windows 补丁用 windows-vX.Y.Z，创建草稿和公开时都指定 `--prerelease --latest=false`，按下方 Windows 步骤核对同一 SHA 的向导、ZIP 和两份校验，不运行 Mac 发布脚本。先核对远端标签、草稿与主线已占用的两端版本。Mac 的 v* 标签会触发预览发布，不能用于 Windows。商店 MSIX 按[独立送审流程](windows/packaging/README.md)管理版本和进度，商店上线后再展示商店链接。

1. 两端从上次各自发布的标签核对新增功能和行为变化，在[验收表](design/FEATURE_PARITY.md)分别复核功能与界面，注明验证版本、测试证据、已知差异和延期项。共同更新说明只列两个交付包都具备的能力，单端变化、商店送审进度分列。同步 Info.plist 短版本和 Windows VersionPrefix，单独递增 Mac Build。CHANGELOG 最新一节写明共同变化、macOS、Windows、平台要求和预览状态。合入 main 后固定完整 SHA，协调人在集成窗口内暂缓向 main 合入其他提交。任一端修改代码后重定草稿到新 SHA，再核对两端构建来源。
2. 协调人从该提交执行下列命令一次。示例版本需替换成实际版本。草稿由两端共用，先完成的一方可以先上传。已有同名草稿时核对 targetCommitish 与本机 HEAD，再续传缺少的文件。

~~~bash
mkdir -p .build
python3 scripts/release.py > .build/joint-notes.md
gh release create stable-0.8.0 --draft --target "$(git rev-parse HEAD)" --title 'LineLens 0.8.0' --notes-file .build/joint-notes.md
~~~

3. Mac 按上面的正式分发流程运行 distribute.sh，保留本机 .build/stable 及 commit。Windows 从相同 SHA 手动触发 Windows release ZIP 工作流，核对运行提交后下载 windows-x64 产物，或在本机运行 windows/packaging/build.ps1。记录构建日志中的 ZIP 摘要，按[向导打包说明](windows/packaging/README.md#standalone-windows-preview-installer)用同一 ZIP 生成并隔离实测同版本 EXE。新版联合发布必须保留备用 ZIP、一个安装器及两份同名校验，不能仅凭兼容历史纯 ZIP 的预检放行。以下为未签名示例，签名版去掉 `unsigned-`。商店包单独送审。

~~~bash
gh release upload stable-0.8.0 .build/stable/LineLens-0.8.0-arm64.dmg .build/stable/LineLens-0.8.0-arm64.dmg.sha256
~~~

~~~powershell
$base = ".\windows\packaging\out\LineLens-$version-preview-win-x64"
$setup = "$base-unsigned-setup.exe"
gh release upload "stable-$version" "$base.zip" "$base.zip.sha256" $setup "$setup.sha256"
~~~

4. 两端在 PR 回填 SHA、安装包摘要与本机验证结果。协调人在 Mac 运行 `python3 scripts/joint_release.py` 只读预检。核对输出摘要与两端记录，检查下载说明。草稿附件冻结后运行 `bash scripts/publish-stable.sh --joint`。脚本校验版本、草稿目标、附件集合、回下载摘要与本地 Mac 包，公开后再回下载 DMG 并推送 Sparkle 清单。发布中断先检查 Release 与 appcast 状态，同提交已公开但清单尚未更新时可重跑联合命令。
5. 一次更新 README、官网两端链接、Windows 指南及[设计基线](design/README.md)。检查官网、隐私政策、两端下载和旧版 Mac 升级。商店审核状态与 GitHub 安装包分别记录。

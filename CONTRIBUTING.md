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

修改 `scripts/Screenshots.swift` 的示例可重新拍摄。`docs/assets/study.png` 是 README 的折叠示例，`docs/assets/icon.png` 是共用图标。替换图标时同步更新 `Icon.swift` 和 `Icon.png`。所有公开图片请使用可分享的数据。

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

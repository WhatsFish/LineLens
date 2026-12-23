# 开发与发布

## 本地检查

在 Apple 芯片 Mac 的项目根目录执行下方命令。提交前请说明用户会看到什么变化，并提供复现步骤和验证结果。

| 命令 | 用途 |
| --- | --- |
| `bash scripts/tool.sh test` | 离线回归测试，覆盖字幕清理、历史去重、默认开关、重点与原句匹配、流式词条、服务地址 |
| `bash scripts/verify.sh` | 执行测试，生成 `.build/dist` 中的应用、DMG 和校验文件，并挂载验证签名、版本与快捷方式 |
| `bash scripts/tool.sh screenshots` | 用真实 SwiftUI 界面和固定例句更新 README 和官网共用的图片 |
| `python3 -m http.server 8080 --directory docs` | 预览静态官网 |

涉及系统权限、浮窗或模型调用的变更，请在本机验证一个视频窗口、一次指定查词、停止跟看和取消操作。CI 不需要账号、API Key 或录屏权限。

## 更新素材

官网首屏与 README 共用 `docs/assets/scene.jpg`。替换实拍图时同步更新 `docs/index.html` 的宽高、台词和说明，以及 README 中的例句。该图由用户提供，剧集画面归原权利人所有，独立于 MIT 源码许可。

修改 `scripts/Screenshots.swift` 的示例可重新拍摄。`docs/assets/study.png` 是 README 的折叠示例，`docs/assets/icon.png` 是共用图标。替换图标时同步更新 `Icon.swift` 和 `Icon.png`。所有公开图片请使用可分享的数据。

## 发预览版

1. 更新 `Info.plist` 中的版本号及递增的构建号，并在 `CHANGELOG.md` 顶部新增同版本的 `## x.y.z` 小节。公开发布说明直接取该小节，需写清安装包签名状态。
2. 合并到 `main` 后检查 macOS CI。确认将要发布的提交和更新记录，运行 `python3 scripts/release.py` 预览正文。
3. 在该提交上运行以下命令。CI 会校验版本、测试、打包、重新核对校验和，并发布标为预览的 GitHub Release。失败时先检查 Actions，已有版本请用新版本号修正。

```bash
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
git tag -a "v$version" -m "LineLens $version"
git push origin "v$version"
```

4. 从 Releases 下载 DMG 和同名 `.sha256`，在下载目录运行 `shasum -a 256 -c *.dmg.sha256`。核验安装、首次授权和已有配置升级。官网指向 Releases 列表，自动包含预览版。

`docs/` 合入主分支后由 Website 工作流部署到 GitHub Pages。项目启用 Issues，提供缺陷与建议模板。Dependabot 每月检查工作流依赖。

## 公开稳定版准备

当前流水线使用临时签名。首次稳定发布前应在受保护的签名环境配置 Developer ID Application、Apple 公证和装订，并在全新 Mac 上验证下载和首次启动，再更新预览标记及安装说明。请勿把证书或访问密钥提交到仓库。

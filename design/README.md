# LineLens 跨端界面参考

功能、API、异常恢复与渠道差异请先看[跨端验收表](FEATURE_PARITY.md)。

## 0.10.0 联合版 · macOS Build 63 与 Windows x64 预览版

[发布源码](https://github.com/WhatsFish/LineLens/tree/stable-0.10.0) · [两端界面对照](https://github.com/WhatsFish/LineLens/pull/56#issuecomment-8284566447) · [Windows 混排计数修正](https://github.com/WhatsFish/LineLens/issues/55#issuecomment-8285055333)

## macOS 0.9.6 · Build 62 · 图文单词本

[画面与单词本源码](https://github.com/WhatsFish/LineLens/tree/stable-0.9.6) · [墨墨匹配规则](https://github.com/WhatsFish/LineLens/blob/stable-0.9.5/MaiMemo.swift) · [从 0.9.4 起的变化](https://github.com/WhatsFish/LineLens/compare/stable-0.9.4...stable-0.9.6)

Windows 对照本节的单词本布局，其余流程沿用 0.9.4 与 0.9.3 参考。图片来自 SwiftUI 离屏渲染，使用仓库已有示例和临时单词本。0.9.6 发布时保存画面默认关闭，0.10.0 两端统一为未设置时默认开启，保留主动关闭的选择。

| 场景 | 对照要求 |
| --- | --- |
| [深色窄窗 465 × 540](macos/0.9.6/still-list.png) | 有图、无图和长短语混排，表达左对齐，类型与释义在第二行，原句独立，右侧 112 × 63 缩略图。 |
| [浅色标准窗 520 × 680](macos/0.9.6/still-list-light.png) | 已同步使用小勾，未匹配保留文字提示。 |
| [详情 420 × 540](macos/0.9.6/still-detail.png) | 大图、来源、原句和译文。可单独移除画面。 |

## macOS 0.9.4 · Build 60

[发布源码 203620e](https://github.com/WhatsFish/LineLens/tree/stable-0.9.4) · [相对 0.9.3 的改动](https://github.com/WhatsFish/LineLens/compare/stable-0.9.3...stable-0.9.4) · [Windows #50](https://github.com/WhatsFish/LineLens/issues/50)

本节 7 张 SwiftUI 离屏图优先于旧版同名场景，其他场景沿用下方 0.9.3 基线。权限和令牌使用模拟状态。

| 场景 | 截图与验收 |
| --- | --- |
| 视频与偏好 | [未开启](macos/0.9.4/permission-off.png) · [已开启](macos/0.9.4/permission-on.png) · [菜单栏开关](macos/0.9.4/menu-bar.png)。屏幕权限在视频快捷键上方，排障信息默认收起。Windows 按实际取帧能力适配，托盘偏好单独放在下方。 |
| 墨墨引导 | [标准](macos/0.9.4/03-locked.png) · [小窗](macos/0.9.4/03-locked-compact.png)。显示同步暂停，允许稍后处理。 |
| 墨墨凭据 | [设置](macos/0.9.4/memo-settings-locked.png) · [单词本弹窗](macos/0.9.4/memo-sheet-locked.png)。Windows 沿用 DPAPI 及对应文案。自动同步首次静默读取失败 3 秒后重试一次，回到前台或重新开启自动同步时复查。恢复后处理待同步词条，手动模式保留用户触发。 |

## macOS 0.9.3 · Build 59

[发布源码 000c47f](https://github.com/WhatsFish/LineLens/tree/stable-0.9.3) · [从 0.9.0 起的变化](https://github.com/WhatsFish/LineLens/compare/stable-0.9.0...stable-0.9.3) · [本地与精读例句](lesson.json)

Windows 首次设置、单词本、墨墨和本地查词优先对照本节。34 张 SwiftUI 离屏图使用临时单词本及模拟服务、权限和令牌状态。引导标准窗 520 × 680，compact 为深色 465 × 540。按文件名前缀 01–05 查看主流程和分支。Windows 按实际录屏能力和 DPAPI 恢复方式调整操作与措辞。

| 场景 | 参考图 |
| --- | --- |
| 引导 · 起点与选择模型 | [01-welcome](macos/0.9.3/01-welcome.png) · [02-model](macos/0.9.3/02-model.png) · [02-model-compact](macos/0.9.3/02-model-compact.png) · [02-magpie](macos/0.9.3/02-magpie.png) · [02-key](macos/0.9.3/02-key.png) · [02-saved](macos/0.9.3/02-saved.png) · [02-verified](macos/0.9.3/02-verified.png) |
| 引导 · 本地与墨墨分支 | [02-local](macos/0.9.3/02-local.png) · [03-memo](macos/0.9.3/03-memo.png) · [03-connected](macos/0.9.3/03-connected.png) · [03-locked](macos/0.9.3/03-locked.png) · [03-locked-compact](macos/0.9.3/03-locked-compact.png) |
| 引导 · 授权与完成 | [04-screen](macos/0.9.3/04-screen.png) · [04-screen-compact](macos/0.9.3/04-screen-compact.png) · [04-granted](macos/0.9.3/04-granted.png) · [05-ready](macos/0.9.3/05-ready.png) · [05-local](macos/0.9.3/05-local.png) · [05-manual-ai](macos/0.9.3/05-manual-ai.png) · [05-manual](macos/0.9.3/05-manual.png) |
| 单词本与墨墨 | [notebook](macos/0.9.3/notebook.png) · [notebook-retry](macos/0.9.3/notebook-retry.png) · [memo-sheet-connect](macos/0.9.3/memo-sheet-connect.png) · [memo-sheet-ready](macos/0.9.3/memo-sheet-ready.png) · [memo-sheet-locked](macos/0.9.3/memo-sheet-locked.png) · [memo-settings-ready](macos/0.9.3/memo-settings-ready.png) · [memo-settings-locked](macos/0.9.3/memo-settings-locked.png) |
| 本地查词与示例 | [local-home](macos/0.9.3/local-home.png) · [local-first](macos/0.9.3/local-first.png) · [local-word](macos/0.9.3/local-word.png) · [local-sentence-panel](macos/0.9.3/local-sentence-panel.png) · [local-word-panel](macos/0.9.3/local-word-panel.png) · [local-restored-panel](macos/0.9.3/local-restored-panel.png) · [offline](macos/0.9.3/offline.png) · [offline-word](macos/0.9.3/offline-word.png) |

## macOS 0.8.6 · Build 55

[发布源码 7d868d1](https://github.com/WhatsFish/LineLens/tree/stable-0.8.6) · [从 0.8.0 起的变化](https://github.com/WhatsFish/LineLens/compare/stable-0.8.0...stable-0.8.6) · [固定场景](scene.json) · [交互原则](DESIGN_PRINCIPLES.md)

下表包含 26 张 SwiftUI 离屏图和 2 张自制字幕帧。动画、实际窗口高度、毛玻璃和避让在桌面复核。

![跟看历史与精读](macos/0.8.6/follow-study.png)

| 场景 | 对照图 | 检查重点 |
|---|---|---|
| 入门 | [欢迎](macos/0.8.6/welcome.png) · [服务列表](macos/0.8.6/services.png) · [云端](macos/0.8.6/connect.png) · [本机](macos/0.8.6/connect-local.png) | 体验、连接和仅本地跟看三个入口。检测到的服务优先，密钥与高级选项按需展开。 |
| 离线示例 | [等待](macos/0.8.6/offline-loading.png) · [分段展示](macos/0.8.6/offline-stream.png) · [完整结果](macos/0.8.6/offline.png) · [单词](macos/0.8.6/offline-word.png) | 两句分行，点词可跳过等待，能返回短语。示例收藏隔离。 |
| 模型与连接 | [浅色](macos/0.8.6/settings.png) · [深色](macos/0.8.6/connections-dark.png) · [窄窗](macos/0.8.6/connections-narrow.png) · [编辑](macos/0.8.6/connection-editor.png) | 区分当前服务与目录检测结果。切换、编辑、添加可分别操作。 |
| 视频入口 | [主页](macos/0.8.6/home.png) · [就绪条](macos/0.8.6/standby.png) | 精读、跟看、遮中文并列。核对快捷键冲突、展开与返回视频。 |
| 取句 | [未识别](macos/0.8.6/reading-empty.png) · [精读](macos/0.8.6/reading.png) · [点词](macos/0.8.6/word-lookup.png) | 空状态按消息和操作区收缩。成功后展开，保留返回路径。 |
| 整句 | [浅色](macos/0.8.6/study.png) · [深色](macos/0.8.6/study-dark.png) | 原句、译文、重点和讲解的顺序，发音与星标的位置。 |
| 跟看 | [当前句](macos/0.8.6/follow.png) · [遮挡中](macos/0.8.6/follow-mask.png) · [历史](macos/0.8.6/follow-history.png) · [双窗](macos/0.8.6/follow-study.png) | 点当前句或历史打开精读。对照两窗材质、色调和操作层级。 |
| 生成的双语帧 | [遮挡前](macos/0.8.6/web-before.png) · [遮挡后](macos/0.8.6/web-after.png) | 检查中文行边界和英文可读性。两张图由 bash scripts/tool.sh mask 生成。 |
| 收藏与恢复 | [小结](macos/0.8.6/follow-summary.png) · [单词本](macos/0.8.6/notebook.png) · [凭据重试](macos/0.8.6/notebook-retry.png) | 小结能收藏，单词本可直接处理同步失败。 |

## 历史参考

0.8.0（macOS Build 50）沿用下列布局。重复单词的收藏和词位交互见[功能验收表](FEATURE_PARITY.md)。

**截图基线 · macOS 0.7.5 / Build 49 / [69e05a5](https://github.com/WhatsFish/LineLens/tree/stable-0.7.5)**。下表各图均来自该版视图，使用 [固定场景](scene.json) 和截图专用状态离屏渲染。Windows 对照从[功能验收表](FEATURE_PARITY.md)选场景，先看[交互原则](DESIGN_PRINCIPLES.md)，再打开原图。

![跟看历史和精读并排，原句与短语同时可见](macos/0.7.5/follow-study.png)

| 入口或动作 | 参考图 | 验收重点 |
|---|---|---|
| 填入台词 | [主页](macos/0.7.5/home.png) | 首屏能找到输入、精读、跟看和模型入口 |
| 最小化 | [就绪条](macos/0.7.5/standby.png) | 拖动、当前快捷键、展开、隐藏，无多余面板 |
| 提交同一句 | [浅色](macos/0.7.5/study.png) · [深色](macos/0.7.5/study-dark.png) | 原句、译文、表达、讲解顺序一致 |
| 播放器热键 | [精读浮窗](macos/0.7.5/reading.png) | 译文优先，发音、收藏紧邻表达 |
| 点短语中的 call | [单词点查](macos/0.7.5/word-lookup.png) | 定位具体单词，单词与短语独立收藏，能返回原短语 |
| 开始跟看 | [当前句](macos/0.7.5/follow.png) · [历史](macos/0.7.5/follow-history.png) | 当前句可点击，历史倒序，AI 提取状态可见 |
| 跟看中点读 | [双窗布局](macos/0.7.5/follow-study.png) | 只有两个面板，点亮的星标与单词本同步 |
| 停止跟看 | [学习小结](macos/0.7.5/follow-summary.png) | 对照原句、含义和收藏状态 |
| 打开单词本 | [单词本](macos/0.7.5/notebook.png) | 收藏后有一条 call it a day，保留来源 |
| 切换服务 | [设置首屏](macos/0.7.5/settings.png) | 服务、模型、密钥、测试、快捷键分组清晰 |

## 重现和更新

Mac 在仓库根目录运行 `bash scripts/tool.sh screenshots .build/ui`。先核对输出，再把变化的图放进 `design/macos/<版本>/`。默认不传目录时也会刷新 README 示例与共用图标。配置使用示例模型，关闭设置页凭据和网络加载，单词本使用临时库。跟看模拟字幕输入，省略真实播放器名。双窗图为视图组合，浮窗高度固定，底色为离屏占位。毛玻璃、窗口避让、滚动、焦点和动画需分别在真实桌面复测。

Windows 从仓库根目录运行下方 PowerShell。使用交互桌面和独立测试窗口，按 [Checks 指南](../windows/README.md#复现检查)准备环境。

~~~powershell
$dir = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
dotnet run --project .\windows\Checks -c Release -- --cards-ui $dir.FullName
~~~

同一份 JSON 提供输入、译文、短语、含义和三段讲解。检查 `reference-home.png` 和 `study.png`。其余场景可用 `--watch-ui`、`--controls-ui`、`--notebook-ui` 各自传入新的空目录，记录与固定场景不同的输入。测试截图先检查隐私再提交。

每次更新在本页写明平台、版本、构建、提交和场景。开发截图放 PR，稳定版发布后调整本页链接。复核后可沿用旧图并标注复核版本。Windows 回传放 `design/windows/<版本>/` 或 PR 附件，注明系统、缩放、窗口宽度和主题。在[验收表](FEATURE_PARITY.md)填回 PR、差异及复测结果。

# LineLens 跨端界面参考

功能、API、异常恢复与渠道差异请先看[跨端验收表](FEATURE_PARITY.md)。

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

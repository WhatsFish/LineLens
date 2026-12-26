# LineLens 项目记忆

LineLens 帮中文学习者在看英文视频时快速弄懂一句台词，再按兴趣深入。评估改动时，先看用户能否在视频旁尽快得到答案、找到真正想学的表达、顺手回到播放。

## 两端如何共建

macOS 和 Windows 的开发者及 AI 会话都可以维护本文。打开任务时读相关段落，完成时问一句：另一端下次实现同类功能，知道这件事能少走弯路吗？如果能，就在原段落补上决定、原因和可复现的例子。行为改变时替换旧结论，保留必要的历史原因或 PR 链接。

- **共同目标** 描述希望用户获得的体验。平台实测请标明 macOS 或 Windows、验证方法和限制。两端有差异时写明各自行为，等另一端验证后再合并结论。
- **证据入口** 使用相对路径、公开 PR 或自拟例句。版本变化写入 [CHANGELOG.md](CHANGELOG.md)，操作步骤放在 [README.md](README.md) 或 [Windows 指南](windows/README.md)。待验证的想法留在讨论或待办中。
- **轻量写法** 例如「Windows · 快捷键冲突时，精读会尝试备用组合键。测试时以主页显示为准，同时验证两个组合键都被占用时能手动选窗。」

## 看视频时的取舍

| 场景 | 共同目标与原因 |
| --- | --- |
| 暂停精读 | 保持两个全局操作，精读和跟看。观影浮窗优先展示台词、加载状态与释义，模型配置等管理操作留在主窗口。此前的指向识别增加了快捷键和学习成本。 |
| 跟看 | 固定用户选中的视频窗口，切换其他应用时继续跟看。当前句、历史和停止入口要容易发现。点开精读后仍能回到跟看。用户不愿手填前文，因此从同一来源的历史取当前句之前最多八句。 |
| 本地识别 | 截图、窗口预览和 OCR 留在本机。普通跟看默认只采集字幕。用户主动精读、查词或开启 AI 学习提取后，才将相应台词和必要上下文交给所选服务。Windows 将计费说明放在使用指南，不在阅读区重复提醒。 |
| AI 学习提取 | 跟看中的逐句翻译曾落后多句，改为用户自选的重点提取和结束小结。Windows 每轮默认关，点开即从当前句开始，不补发历史；点关即停。用 `--learning-ui` 核对空帧和重开边界。高亮必须能在原句中找到，临时预标与确认结果应能区分。 |
| 交互成本 | 用户关心从暂停到理解的等待、操作次数和影片遮挡。对照真实观看反馈调整默认值。保持原生交互，按任务需要并行开发。 |

## 精读与查词

整句精读先给自然中文译文。指定查词先给目标词的直接义，再单列本句用法。词汇、短语、固定搭配和句式都可以成为可独立切换、复制的知识点。首选最能解除理解障碍的一项，只有一个重点时直接展示。macOS 0.6.0 和 Windows 开发版最多显示四项。Windows 用 `--cards` 和 `--cards-ui` 验证首项详解与原文匹配、按需切换及复制边界，避免把一项的讲解挂到另一项。

| 回归输入 | 应观察的行为 |
| --- | --- |
| They love a good audit. | 优先解释 audit 的审计、查账义。懂词即可理解的修饰成分放入用法。 |
| She got cold feet. | 整体解释习语，避免把 cold 和 feet 各列一项。 |
| He consults on logistics. / I’m not long on logistics. | 区分可复用表达和领域名词。展示 consult on 或 not long on，保留原句词形以便定位，logistics 可单独学习。 |
| I am asking you to take a few ounces of lukewarm coffee. | 兼顾 lukewarm、a few ounces of 和请求句式。切换时保留整句译文，避免无依据地把 take 推断成喝。 |
| My assistant needs to make a copy. | 固定动宾搭配保持完整。模型把详细解释写进重复的搭配行时，仍应能切换到 assistant 并分区阅读。 |
| We started digging into regulations. | 两端 · 模型只返回译文和「短语｜digging into｜深入研究」时，保留译文和短语，提供 regulations 查词。首项缺少讲解时自动补问一次，仍缺失时让用户重试。用离线测试验证补问次数、重试和切回首项的缓存。 |

**响应速度** macOS 0.6.0 首次请求优先返回译文、候选和首项详解。其他重点点开再加载，已完成的结果在当前句内复用。Windows 目前仅在查词后点「返回整句」时复用已完成的整句讲解，不再发请求。切换、重试、取消和编辑后验证迟到的回答不会覆盖新选择。记录首译、首项完成、首次换卡、缓存返回，区分是否包含系统取帧、OCR 和渲染。比较同一批输入和模型，多次测量，明显退化时先评估简化或回退。

**跨端参考** [macOS 结构化精读 PR #11](https://github.com/WhatsFish/LineLens/pull/11) 与 [0.7.0 build 43](https://github.com/WhatsFish/LineLens/pull/15) 提供验收案例。Windows 用 `--study-replay` 分开核对原始候选、可见选项与首项所属，不用严格词界命中代替释义评审。

**Windows · 单词本** 精读、查词和小结复用已有内容，按类型、忽略大小写的表达和原句去重。用 `--notebook` 核对同句不同笔记的旧词形碰撞与 NotebookData v1 合并，用 `--maimemo` 模拟令牌失效及部分写入。跨端交换只用 JSON，不带同步状态，实机双向导入仍需两端验证。

## 反复出现的问题

- **两端 · OCR** 用同一场景的有字幕和无字幕画面对照。覆盖左对齐长短双行、中英双语、网页标题和频道名、舞台标志与车牌。无对白时误收一行也会污染历史与后续 AI 请求。保持短对白及句中数字。
- **两端 · 滚动字幕** 用连续画面 A+B、B+C、C+D 检查重叠去重。按句末标点、换人标记和时间间隔整理历史。点读旧句时只使用当时的前文。来源切换和停止重开也要测试。
- **Windows · 字幕去重** [先对齐相邻整屏](windows/LineLens/CaptionHistory.cs)再拼接滚动字幕，单靠放宽相似度会误合并新句。[回放](windows/Checks/FollowCheck.cs) A+B → A → A+B，或模拟首词、连字符抖动，应原位保留记录；12 → 13、can → can't 和间隔后的重说应另记。
- **Windows · 学习提取** [在空帧确认开启](windows/Checks/LearningUiCheck.cs)后只读到旧句尾，历史可保留整句，但不能补发授权前的内容。请求期间若标点或连字符变化，按修正后的原句[重新匹配重点](windows/Checks/LearningCheck.cs)。同批保留已匹配的结果，只手动重试未匹配句，避免重复计费。
- **macOS · 浮窗** 首次弹出时直接测各区块内容高度，避免上轮滚动区域与下一轮窗口高度相互影响。验收时从加载到结束先不切换标签，再检查长短页互切和极长内容滚动。
- **macOS · 授权** 临时签名构建替换后，系统开关即使打开，当前程序也可能无法取帧。核对实际运行路径、构建号和签名，再在应用内检测。检查首次安装与升级，分别记录签名、公证和自动更新结果。
- **Windows · 托盘** 跟看时点主窗口 × [收进托盘](windows/Checks/TrayCheck.cs)，应停止取帧、取消未完成的精读和提取，已注册的快捷键仍可唤回。
- **Windows · 分发** 从源码运行成功后，还要验证安装环境中的包身份、系统 OCR 语言、捕获和热键。参见 [Windows 打包说明](windows/packaging/README.md)。

## 从哪里继续读代码

| 领域 | macOS | Windows |
| --- | --- | --- |
| 捕获与识别 | [Engine.swift](Engine.swift) | [WindowCapture.cs](windows/LineLens/WindowCapture.cs)、[Subtitles.cs](windows/LineLens/Subtitles.cs)、[SystemOcr.cs](windows/LineLens/SystemOcr.cs) |
| 跟看与学习提取 | [Follow.swift](Follow.swift) | [CaptionStream.cs](windows/LineLens/CaptionStream.cs)、[FollowSession.cs](windows/LineLens/FollowSession.cs)、[LearningSession.cs](windows/LineLens/LearningSession.cs) |
| 精读、请求与展示 | [App.swift](App.swift)、[Study.swift](Study.swift)、[Service.swift](Service.swift) | [Tutor.cs](windows/LineLens/Tutor.cs)、[MainWindow.Reading.cs](windows/LineLens/MainWindow.Reading.cs)、[ReadingWindow.xaml](windows/LineLens/ReadingWindow.xaml) |
| 验证 | [Checks.swift](Tests/Checks.swift) | [Checks](windows/Checks/Program.cs) |

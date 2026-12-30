# 跨端验收表

[Mac 0.7.5 Build 49 参考图](README.md) · [Windows 源码基线 fc4a7b1](https://github.com/WhatsFish/LineLens/tree/fc4a7b1/windows) · [公开 Windows 0.7.1 预览版](https://github.com/WhatsFish/LineLens/releases/tag/windows-v0.7.1)

## 功能同步

以用户完成任务为单位，Mac 和 Windows 都可以先实现。新增功能或修改既有行为时，发起端更新相关行，写出另一端能直接复现的输入、结果和失败路径。接手端在原行回填 PR、验证方式和版本。每次联合发布对照上次各端标签复查范围。

| 能力 | 两端共同验收 | 当前差异或证据入口 |
|---|---|---|
| 多模型 API | 配置后完成精读、查词、跟看；取消和恢复行为可验证 | [分项检查](#多模型-api)，Windows 正在跟进 |
| 字幕识别与上下文 | 同一段 A+B → B+C 只记一次 B，历史点读只发送当时前文 | [跨端样例](../PROJECT_MEMORY.md#反复出现的问题)，分别记录 OCR 后端和测试输入 |
| 学习与收藏 | 原句保留 looked up to、wonders，收藏为 look up to、wonder；重复点击与查词返回可复用 | [Windows 源码 PR #34](https://github.com/WhatsFish/LineLens/pull/34)：`--notebook-ui` 停止后在[小结](https://github.com/user-attachments/assets/0301f3b3-4dfc-44a2-a75e-1e65e2852eaa)收藏两项，核对原句和词形，无额外请求；`--cards` 验证词位缓存。待 Mac 同例复核 |
| 同步和数据兼容 | 升级保留旧收藏，墨墨令牌失效仍可本地收藏，续期后补同步且不重复 | [墨墨与单词本](../windows/README.md#单词本与墨墨)，分别验证本地保存和远端结果 |

## 多模型 API

对照 [Mac 0.7.5](https://github.com/WhatsFish/LineLens/blob/stable-0.7.5/Service.swift) 与 [Windows fc4a7b1](https://github.com/WhatsFish/LineLens/blob/fc4a7b1/windows/LineLens/Tutor.cs)。Windows 主线已有[共享目录](../shared/models.json)，[公开 0.7.1 和送审 1.7.2.0](../windows/README.md#模型与隐私)均早于新增预设。以下是接手时的源码基线；后续提交按对应版本更新。

| 检查项 | 预期和复现方法 | Windows 基线与待验项 |
|---|---|---|
| 配置与迁移 | 按共享目录逐个选 DeepSeek、千问、Kimi、MiMo、OpenAI、Ollama、LM Studio，另测 Magpie 和自定义服务。切换地址、重启、加载旧配置，核对协议和密钥归属 | 主线已读目录。分别记录列表刷新、手填模型、保存重启和授权撤回结果 |
| 三个实际入口 | 用 I like lukewarm coffee. 完成整句精读、点查 lukewarm、跟看提取。检查翻译、词义和重点能否对应原句 | 每个服务分列三项结果。记录首次验证是否发送样例，保留 Windows 发送授权 |
| 流式响应 | 两种协议各模拟 SSE 分段和完整 JSON。正文可提前显示，推理不混入正文，收到整包只请求一次 | 当前仅 Magpie Responses 请求流式。检查 Chat Completions、其他 Responses 和兼容开关 |
| 取消与恢复 | 模拟截断、401、余额不足和临时 429。取消后无迟到覆盖；已输出或明确余额不足时不自动重发 | 当前 429 统一提示。分别测 Retry-After 53 秒倒计时、取消、成功恢复与请求数 |
| Kimi 调度 | 国内预设同时触发跟看与手动精读，检查并发峰值、先后顺序、限流后滚动一分钟预算和前台预留 | 对照[Mac 调度规则](../PROJECT_MEMORY.md#模型接入)，另核 K3.2 Flash 快速模式和关闭后的请求参数 |

记录示例格式：平台及版本 / 渠道 / 服务与模型 / 协议 / 目录、模拟或真机实测 / 精读、查词、跟看各自结果 / 失败与恢复 / PR。未测项写明待测。性能对照记录样本数、发出请求到响应头、首段正文和完整响应的耗时。使用固定示例和脱敏结果。

## 界面与交互

Windows 列依据[使用指南和测试入口](../windows/README.md)。实现记录与桌面验收分别维护。优先处理看电影时影响用户操作的差异。每行复测后填写版本、PR 或截图、通过项和剩余差异。

[Windows PR #34](https://github.com/WhatsFish/LineLens/pull/34) · [改前、改后和缩放原图](https://github.com/WhatsFish/LineLens/pull/34#issuecomment-8213498323)。Windows 11 25H2 x64 26200.10191，.NET 10.0.405；改前 `c5cbdae`，文档基线 `3ccafaf`，截图为[源码构建 ba0a25b](https://github.com/WhatsFish/LineLens/tree/ba0a25b9965cd0b6282abe548c14dfce1c97a2ce/windows)，非公开预览包或商店版本。独立桌面、[固定样例](scene.json)、回环模拟服务、临时库，WPF 客户区离屏渲染。初始 96 DPI，150% 用 WPF 视图树 144 DPI 重新布局和渲染，未改变系统缩放。真实桌面待测项沿用 [#32](https://github.com/WhatsFish/LineLens/issues/32)。

| 优先级 | 场景和 Mac 目标 | Windows 当前证据 | 实机对照 |
|---|---|---|---|
| P0 | 输入、精读、深浅色信息层级 | `--cards-ui` [主页](https://github.com/user-attachments/assets/faafeb1f-9b94-4c98-a413-cfcdfd8cff03) → [精读](https://github.com/user-attachments/assets/66b4905b-ff49-4a67-a074-5b6adaea1047) · [深色](https://github.com/user-attachments/assets/5626861d-3ac0-4d83-a741-8462894feec2)；默认 580×750、窄窗 492×610 DIP，长页与切页通过 | 固定场景 520×680；窄窗使用单层纵向滚动，末行可达。待实屏变更 DPI |
| P0 | 跟看、历史、双窗、Esc | `--watch-ui` 当前句与倒序历史分别点读，旧句不带后文。[双窗](https://github.com/user-attachments/assets/46712775-b18c-48ac-94c1-35c6a46ba823)移动避让，Esc 先关菜单再[仅留跟看](https://github.com/user-attachments/assets/95400cae-9dbc-45f7-8a2f-e3fe1902d1fa) | Windows 跟看按句号拆分最后一帧，暂停精读保留完整输入。浅灰、黑底两档已渲染；样例窗口恢复 WPF 激活，真实前台焦点、WGC 与桌面合成待测 |
| P0 | 原句和短语内直接点词 | `--cards`、`--cards-ui`、`--watch-ui` [标题点 call](https://github.com/user-attachments/assets/20755e96-c480-4292-b3d9-873fc6b1ea66) → [独立星标](https://github.com/user-attachments/assets/5310172f-9e65-4887-909b-bc56148d5a88)，区分两个 cold，等待中切词、返回原卡和分页通过 | 原生选文、键盘与过滤菜单保留；检查使用 WPF 字形命中和路由事件，非物理鼠标 |
| P0 | 跟看小结收藏和词形还原 | `--watch-ui` [小结](https://github.com/user-attachments/assets/5be7b277-ab07-4205-a932-3657bd814ac6)与[单词本](https://github.com/user-attachments/assets/f30bc75a-1df4-4abb-abcd-423d688db34a)共用星标；`--notebook-ui` 另验两种词形和编辑重开 | Windows 保留独立单词本窗口，不发送同步请求 |
| P0 | AI 提取授权和撤回 | `--controls-ui` [设置](https://github.com/user-attachments/assets/a7bc7982-66bb-4894-99c4-09ddcb1c6d5a)：切换接收方重置授权，撤回清空停止后的队列，迟到回复与重启均不恢复 | 保留 Windows 模态设置和独立授权；公开 0.7.1 预览版不含该授权 |
| P1 | 就绪条展开回主页、关闭、改键 | `--watch-ui` [就绪条](https://github.com/user-attachments/assets/90c5b354-8482-45e5-9da5-b9296d9d9608)：就绪恢复单词本，箭头回精读，× 后按键仍可用；改键与冲突回退通过 | 模拟注册，未占用全局热键；设置不参与最小化 |
| P1 | 读音与音标位置 | `--notebook-ui` 核对英美入口、短语与详情；en-US 本地内存合成成功，未安装的 en-GB 禁用 | 未外放，英式合成、听感和中断待实机复核 |
| 平台独立 | Sparkle、托盘和商店分发 | Windows 有独立安装包、ZIP 和商店打包流程 | 各自验证安装、升级和配置保留 |

## 交接格式

在 PR 中写明场景、两个平台的版本与提交、操作路径、预期和实测。功能改动附测试结果，界面改动附参考图链接和同输入截图或短视频，记录系统缩放、是否使用模拟数据及保留差异的原因。未完成项附后续任务链接。另一端复测通过后更新对应行。

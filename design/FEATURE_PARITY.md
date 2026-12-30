# 跨端验收表

[Mac 0.7.5 Build 49 参考图](README.md) · [Windows 源码基线 fc4a7b1](https://github.com/WhatsFish/LineLens/tree/fc4a7b1/windows) · [公开 Windows 0.7.1 预览版](https://github.com/WhatsFish/LineLens/releases/tag/windows-v0.7.1)

## 功能同步

以用户完成任务为单位，Mac 和 Windows 都可以先实现。新增功能或修改既有行为时，发起端更新相关行，写出另一端能直接复现的输入、结果和失败路径。接手端在原行回填 PR、验证方式和版本。每次联合发布对照上次各端标签复查范围。

| 能力 | 两端共同验收 | 当前差异或证据入口 |
|---|---|---|
| 多模型 API | 配置后完成精读、查词、跟看；取消和恢复行为可验证 | [Windows PR #33](https://github.com/WhatsFish/LineLens/pull/33) · [分项检查](#多模型-api)九类服务模拟通过，真实服务待测，未发布 |
| 字幕识别与上下文 | 同一段 A+B → B+C 只记一次 B，历史点读只发送当时前文 | [跨端样例](../PROJECT_MEMORY.md#反复出现的问题)，分别记录 OCR 后端和测试输入 |
| 学习与收藏 | 原句保留 looked up to、wonders，收藏为 look up to、wonder；重复点击与查词返回可复用 | [精读](../PROJECT_MEMORY.md#精读与查词)与[单词本](../PROJECT_MEMORY.md#单词本)，待双端同例复测 |
| 同步和数据兼容 | 升级保留旧收藏，墨墨令牌失效仍可本地收藏，续期后补同步且不重复 | [墨墨与单词本](../windows/README.md#单词本与墨墨)，分别验证本地保存和远端结果 |

## 多模型 API

对照 [macOS 0.7.5 Build 49](https://github.com/WhatsFish/LineLens/blob/stable-0.7.5/Service.swift)（`69e05a5`）。[Windows PR #33](https://github.com/WhatsFish/LineLens/pull/33) 起测于[源码构建 574ead4](https://github.com/WhatsFish/LineLens/tree/574ead4/windows)，[Mac 评审](https://github.com/WhatsFish/LineLens/pull/33#pullrequestreview-6556807165)后在 [3c822c8](https://github.com/WhatsFish/LineLens/tree/3c822c8/windows) 复测以下五项。Windows 11 x64 26200、.NET SDK 10.0.405、`0.7.1-preview` 版本字段，**未发布**。[设置示例截图](https://github.com/WhatsFish/LineLens/pull/33#issuecomment-8213288431)为 96 dpi 浅色离屏渲染，150% 实机待测。[公开 0.7.1 和送审 1.7.2.0](../windows/README.md#模型与隐私)均早于七个共享预设和本次重构；送审版有文字授权，公开版没有。未在 Mac 上复测。

| 检查项 | 预期和复现方法 | Windows 源码验收与待测项 |
|---|---|---|
| 配置与迁移 | 按[共享目录](../shared/models.json)选择七预设，另测 Magpie 和自定义。切换地址、重启、加载旧配置 | `--models-ui` 逐项核对列表过滤、手填、路由、Bearer 归属、DPAPI 保存重载与撤回；旧 ID 0–3 不默认授权。`--controls-ui` 切服务或改地址清空密钥，改协议、模型、密钥撤销勾选，撤回清队列。Windows 仍只保存一组配置。 |
| 三个实际入口 | 用 I like lukewarm coffee. 做整句精读、指定查词 lukewarm、跟看提取 | 见下表。`--models-ui` 先明确勾选，首次「验证并保存」只发一次固定例句，不带前文；缺重点、无讲解、未定位或迟到不保存。测试已通过的同一草稿、已有配置直存、仅本地保存不再发请求。查词用独立会话避免缓存命中。 |
| 流式响应 | 两协议各模拟 SSE 分段和完整 JSON，检查首段、推理隔离与开关 | `--models` 各测请求流式开/关 × 实收 SSE/JSON，每种组合 1 次 POST。首段、完整首行提前可见；推理字段和连续两个前置 `<think>` 块均未进入任何预览或最终正文，覆盖空白、第二个开标签拆包，保留正文中的字面标签。Magpie、自定义可关闭流式。 |
| 取消与恢复 | 模拟截断、401、余额不足和临时 429；取消不得迟到覆盖 | `--models` 截断、部分输出后失败、401、402、额度及日限额 429 各 1 次。临时 429 持续失败前台共 2 次，后台共 4 次；`Retry-After: 53` 回环实等约 53 秒后第 2 次成功，同账号另一等待者取消后 0 次，另一密钥立即成功。`--learning` 手动精读占位时把 We found 延长为 We found discrepancies.，放行仅发完整句 1 次，取消 0 次；429 等待期间延长并新增 Check the audit.，共 2 次 POST，重试索引 0 对应 audit、1 对应 discrepancies，队列清空。`--controls-ui` 停止后撤回，旧回复未入小结。 |
| Kimi 调度 | 国内预设同时触发跟看与手动精读，检查峰值、顺序、滚动预算与前台预留 | `--models` 模拟并发峰值 1，跟看首批 → 精读 → 跟看次批；模拟时钟核对[5 分钟内滚动 60 秒 3 次](../PROJECT_MEMORY.md#模型接入)及到期。`--models-ui` 来源失效、空批、授权撤回不发请求、不占用名额；停止整理遇 429 → 精读 → 查词，已有 2 次时后台让出第 3 次，取消不补发。K3.2 Flash 默认 `reasoning_effort=low`，关闭后不传。 |

**三入口结果**：`python .\scripts\model_catalog.py` 校验 7 个预设；下表均为 Windows `--models-ui` 实际设置与学习会话、注入 HTTP 模拟，不是线上推理。每行分别验证 1 次首连、1 次整句（译文和首项讲解）、1 次查词（词义与用法）、1 次跟看（重点、词义和原句）。所有服务真机、账号权限和真实模型表现待测。

| 服务 / 模型 | 协议 | 整句精读 | 查词 lukewarm | 跟看提取 |
|---|---|---|---|---|
| DeepSeek / `deepseek-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| 通义千问（北京）/ `qwen3.8-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| Kimi（国内）/ `kimi-k3.2-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| 小米 MiMo / `mimo-v2.6-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| OpenAI / `gpt-5.4-mini` | Responses | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| Ollama / `fixture-text` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| LM Studio / `fixture-text` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| Magpie / `copilot/gpt-4.1` | Responses | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| 自定义 / `fixture-text` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |

**固定回放，不是模型跑分**：按[Windows 复现命令](../windows/README.md#复现检查)从根目录执行 `dotnet run --project .\windows\Checks -c Release -- <检查参数>`。`--study-fixture chat` 和 `--study-fixture responses` 分别追加新 JSONL 路径，再 `--study-replay` 同一文件。回环 `fixture` 模拟 SSE（两段之间请求延迟 15 ms），每协议同组 15 句，串行 19 次 POST（含 1 次补问、3 次切换）。中位数如下，前三列从发出请求计时，末两列从提交台词计时，含补问，不含取帧、OCR 和绘制。

| 协议 | 响应头 ms | 首段正文 ms | 完整响应 ms | 首译 ms | 整句完成 ms |
|---|---:|---:|---:|---:|---:|
| Chat | 0.27 | 0.29 | 29.93 | 0.45 | 30.73 |
| Responses | 0.28 | 0.30 | 29.55 | 0.45 | 30.32 |

两组人工回答相同：原始候选首选命中 10/15、严格覆盖 14/23；可见和离线重解析均为 13/15、22/23，23 个可见项均能定位，补问前 14/15 有完整首项讲解。`shelved the proposal` 与 `shelved` 边界不同，`discrepancies` 先于 `looking into`，需人工判断语义与排序。真实多模型对比须另行授权后用 `--study-eval` 采集。

记录示例格式：平台及版本 / 渠道 / 服务与模型 / 协议 / 目录、模拟或真机实测 / 精读、查词、跟看各自结果 / 失败与恢复 / PR。未测项写明待测。性能对照记录样本数、发出请求到响应头、首段正文和完整响应的耗时。使用固定示例和脱敏结果。

## 界面与交互

Windows 列依据[使用指南和测试入口](../windows/README.md)。实现记录与桌面验收分别维护。优先处理看电影时影响用户操作的差异。每行复测后填写版本、PR 或截图、通过项和剩余差异。

| 优先级 | 场景和 Mac 目标 | Windows 当前证据 | 实机对照 |
|---|---|---|---|
| P0 | 输入、精读、深浅色信息层级 | 主窗与浮窗有独立布局检查，新增共享输入和结果截图 | 待跑 --cards-ui，检查窄窗和分页 |
| P0 | 跟看、历史、双窗、Esc | 指南已有隐藏就绪条和 Esc 返回规则 | 待跑 --watch-ui，录双窗返回路径与材质 |
| P0 | 原句和短语内直接点词 | 指南入口为指定查词菜单、返回整句 | 待核直接点击、重复词定位与返回原短语 |
| P0 | 跟看小结收藏和词形还原 | 指南支持星标与原形 | 待跑 --notebook-ui，核对词和短语独立收藏 |
| P0 | AI 提取授权和撤回 | Windows 主线有可撤销授权，公开 0.7.1 预览版尚无 | 保留该差异，跑 --controls-ui |
| P1 | 就绪条展开回主页、关闭、改键 | 指南记录点就绪回主页和关闭隐藏 | 待核展开与恢复上次页面的区别 |
| P1 | 读音与音标位置 | 待核实 | 核对英美音、不可用状态与单词本 |
| 平台独立 | Sparkle、托盘和商店分发 | Windows 有独立安装包、ZIP 和商店打包流程 | 各自验证安装、升级和配置保留 |

## 交接格式

在 PR 中写明场景、两个平台的版本与提交、操作路径、预期和实测。功能改动附测试结果，界面改动附参考图链接和同输入截图或短视频，记录系统缩放、是否使用模拟数据及保留差异的原因。未完成项附后续任务链接。另一端复测通过后更新对应行。

# 跨端验收表

**Windows 播放器收藏 · 0.10.0 后源码，未发布**：`--notebook-scenes` 自制 1280 × 760 播放器含右侧列表、上下黑边、标题和控制栏。识别 “Meet me at sunset.” 后收藏，临时库 JPEG 应为 800 × 450，字幕仍在；另测无列表、无锚点、4:3、宽银幕、暗场和浏览器。仅离屏样本，真实播放器皮肤待验。Mac 仍对非浏览器保存整帧，可用同一布局复测；两端原有图片不变。

**0.10.0 联合版** · [Windows 构建、安装、覆盖安装与卸载验证](https://github.com/WhatsFish/LineLens/actions/runs/53164499088) · [图文单词本与墨墨变体参考](README.md)。Windows 对照 0.9.5 的原词优先匹配、同 ID 去重、核对与断开，以及 0.9.6 的延迟收藏、共享画面与纯文字备份。两端均验证默认开启和保留手动关闭。

Windows [#55](https://github.com/WhatsFish/LineLens/issues/55) · 基线 `6e8bf66`，Windows 11 26200，[复审通过](https://github.com/WhatsFish/LineLens/issues/55#issuecomment-8285215751)。`--maimemo` 模拟原词优先、`defer to you` / `defer to him` 共用 ID、`in cuffs` 不截词、未匹配重试、只读核对、重启与断开。`--notebook` 临时库验证默认开、显式关、120 条缓存、旧库升级、共享 JPEG、移除与删除后迟到写入、纯文字导出。`--notebook-scenes` 用自绘山景[离屏复现三张参考图](https://github.com/WhatsFish/LineLens/pull/56#issuecomment-8284566447)，96/144 DPI 下缩略图为 112 × 63 DIP；按 [Mac 复核意见](https://github.com/WhatsFish/LineLens/issues/55#issuecomment-8284962082)，混排顶部「123 项」、无同步消息时底栏「已收藏 123 项」，只读核对后为「墨墨已确认 2/3」。筛选「短语 / 收工」全选 25 项，滚至末条底栏仍可见。

Windows 真机 96 DPI（100%）：`--video` 播放自制 720p MP4，在第二句出现后保存第一句，SQLite 读回 JPEG 与第一帧一致、与第二帧不同。`--browser chrome` / `edge` 仅采集临时访客窗口，OCR 锚点裁剪分别为 846 × 475、818 × 460，空字幕不留图。`--notebook-ui` 和 `--tour-ui` 用注入帧、临时库及模拟接口验证精读和点词共享、详情来源、单独移除、关开持久化、本地查词、历史和小结。150% 仅为离屏模拟。Mac 离线检查覆盖匹配、画面存储与 Windows 备份样例。真实账号、受保护视频、物理混合 DPI 及两端实机备份往返待验。

[Mac 0.9.4 Build 60 截图](README.md) · [0.9.0 以来的变化](https://github.com/WhatsFish/LineLens/compare/stable-0.9.0...stable-0.9.4)

Windows 0.10.0 已整合分步设置、本地查词和墨墨恢复。[整合验证 692f663](https://github.com/WhatsFish/LineLens/actions/runs/53154705067) 通过 Windows 构建、离线检查和 ZIP 校验。真实设备与账号验收见下方限制。按 [#50](https://github.com/WhatsFish/LineLens/issues/50) 复核权限状态和次要偏好的层级。模拟凭据不可读时显示暂停，静默恢复后继续待同步队列，授权重试不依赖待同步数量，关闭自动同步后仅手动补交。下表保留 0.9.0 验收记录。

[0.9.0 联合发布](https://github.com/WhatsFish/LineLens/releases/tag/stable-0.9.0) · [Mac 0.8.6 Build 55 参考图](README.md) · [Windows 实机验收](https://github.com/WhatsFish/LineLens/issues/42#issuecomment-8247566435) · [安装和升级验证](https://github.com/WhatsFish/LineLens/actions/runs/52921754359)

## 功能同步

**Windows 设置 · 0.10.0 后源码，未发布**：与 Mac 的可操作屏幕录制权限不同，Windows 组件正常时无需操作。设置后台检测，失败时才在视频快捷键前显示原因和重试，恢复后收起；常规排障移入性能诊断。`--tour-ui` 模拟延迟成功、取帧不可用再恢复并比较快捷键位置，`--controls-ui` 核对 Tab 顺序。首次设置的视频准备和下方 0.10.0 发布记录不变。

**Windows · 首次设置（[#50](https://github.com/WhatsFish/LineLens/issues/50)，0.10.0）**：[PR #53 · 22 组对照图](https://github.com/WhatsFish/LineLens/pull/53#issuecomment-8273534042)，`393757e` 对照 Mac Build 60 `203620e` 的步骤和 [01–05 截图](README.md)。`--tour-ui` 以临时 DPAPI 文件重开主窗：欢迎零探测，模型页三路匿名回环；自定义验证中返回取消，Magpie / English 首次 401 后手动重试，双击仅一次生成，SSE 首译先于尾段，验证只用 [turn down](lesson.json)，草稿不变。切本地再切回保留授权；墨墨跳过、同账号续期、手动模式锁定重读无提交。模拟窗口取帧不可用改为粘贴，恢复后冲突回退 Ctrl+1、Ctrl+2，遮挡 Alt+3。视频组件状态在快捷键前，默认收起排障，独立托盘偏好在墨墨后。

Windows 11 Pro 26200 x64，Ryzen 7 7800X3D，私有桌面 WPF 客户区 520×680（96 DPI）及最小窗口 492×610 DIP（模拟 144 DPI）。Release 默认 Checks、`--tour-ui`、`--models-ui`、`--controls-ui`、`--notebook-ui`、`--maimemo`、`--cards-ui`、`--watch-ui` 通过。未测实体托盘、系统缩放切换、真实热键与 WGC、线上账号、安装升级或 Store；独立版仍为 0.9.0。实际本地查词与离线示例需和 [#52](https://github.com/WhatsFish/LineLens/pull/52) 联调，不提供 Mac 翻译包入口。

以用户完成任务为单位，Mac 和 Windows 都可以先实现。新增功能或修改既有行为时，发起端更新相关行，写出另一端能直接复现的输入、结果和失败路径。接手端在原行回填 PR、验证方式和版本。每次联合发布对照上次各端标签复查范围。

| 能力 | 两端共同验收 | 当前差异或证据入口 |
|---|---|---|
| 本地查词与离线演示 | 无模型点「试一句」→ [turn down](lesson.json)，点 turn，分别收藏词和短语。预览 AI 语境释义，切换 turn down、perks、I was about to、won me over，临时星标不写入单词本。跟看历史点词、返回整句，长句可滚动，AI 提取禁用 | Mac 0.9.4 Build 60 沿用 [0.9.3 local、offline](README.md)。Windows 0.10.0（#50）：`--tour-ui` 隔离桌面浅深色、窄窗、模拟 150%，检查词形、未收录、真实收藏重启后模拟墨墨核对与补交。`--notebook-ui` 美音内存合成，英音未安装。独立 ZIP 和商店 MSIX 核对 94,527 条 ECDICT 与许可。普通台词无系统整句翻译或下载入口；实机混合 DPI、扬声器、商店安装待测 |
| 首次启动与离线体验 | 无密钥时体验 [固定例句](scene.json)，点 call、返回短语、试听和分别收藏。退出示例后单词本干净。跳过模型连接后不发送字幕 | Mac 0.8.6 对照 welcome、offline、offline-word、services、connect 和 connect-local。Windows [新版引导](https://github.com/WhatsFish/LineLens/pull/46#issuecomment-8244613276) 只突出体验和连接；「暂不连接，直接跟看字幕」说明不调用 AI，重启有效。已有模型重入时隐藏跳过链接，配置文件不变。[示例](https://github.com/WhatsFish/LineLens/pull/46#issuecomment-8233711096) · `--tour-ui` 隔离桌面验证深浅窄窗、所有词位、减少动画、零模型请求、真实收藏及待同步词形零增量。`--models-ui` 首验复用，`--controls-ui` 检查授权，`--notebook-ui` 英语美音内存合成。独立版已随 0.9.0 发布，商店待验，混合 DPI 与扬声器待测 |
| 已保存的模型连接 | Kimi 和 Magpie 分行显示当前模型。点行切换，编辑另开，添加不同地址的自定义接口后仍可切回。切换时停止旧服务的提取 | Mac 0.8.6 对照 connections-dark、connections-narrow、connection-editor。Windows 按用户反馈仅保留选中勾，不再显示目录绿点和图例；匿名本机服务自动入列。`--models-ui` 验证四项同存、独立授权、首验复用，详见[本批证据](#windows-多连接复测)。独立版已随 0.9.0 发布，商店待验 |
| 多模型 API | 配置后完成精读、查词、跟看；取消和恢复行为可验证 | [Windows PR #33](https://github.com/WhatsFish/LineLens/pull/33) 随 [0.8.0](https://github.com/WhatsFish/LineLens/releases/tag/stable-0.8.0) 发布；[分项检查](#多模型-api)九类服务模拟通过，真实服务待测。DeepSeek 首译优化已在两端源码对齐 |
| 中文字幕遮罩（实验） | 单独按 ⌥3 / Alt+3 开关，检查与同窗跟看共用、停止跟看后继续遮挡、再次按键清除。在跟看中点「遮中文」，检查中英上下两种排列、长短句、纯英文、手动框选、窗口移动、停止后清除 | macOS 0.8.6 自动追踪，最后确认后保留至多 300 ms，窗口移动或仅有英文时清除。用 bash scripts/tool.sh mask 检查生成帧和测试窗口。Windows 源码用 `--mask`，独立版已随 0.9.0 发布，商店待验；[实测和待测](#windows-遮中文) |
| 网页双语与取句失败 | 对照深底白字、红底黄字、长句拆段、双语合框和去字幕的网页。检查标题、播放量误收及失败后恢复 | Mac 0.8.6 [空状态](macos/0.8.6/reading-empty.png) · [双语样例](macos/0.8.6/web-before.png)。Windows 内置与系统 OCR 分别复核 |
| 同步失败恢复 | 单词本、设置共用开关、去重数与单一主操作。无待同步也能恢复凭据，手动不自动补交；只核对不写远端，断开保留收藏 | Mac 0.9.4 [设置](macos/0.9.4/memo-settings-locked.png) · [弹窗](macos/0.9.4/memo-sheet-locked.png)。Windows [PR #51 对照图](https://github.com/WhatsFish/LineLens/pull/51#issuecomment-8273245891) · `93f9896`：`--maimemo` 独占锁释放后 3013 ms 完成一次重试（audit/Audit 待同步 1 → 0，两次查询、零添加），持续锁定、空队列前台复查、关闭取消、手动重启、重开开关、网络中断、部分成功再核对通过。`--tour-ui` 旧格式锁定零请求、解锁连点只查一次、401 更新后只加一次；私有桌面 WPF 浅色 96 / 深色窄窗模拟 144 DPI。引导待下一批，真实账号与系统切换待验。独立版仍是 [0.9.0 行为](https://github.com/WhatsFish/LineLens/pull/46#issuecomment-8233711096)，本批未发版、商店未测 |
| 字幕识别与上下文 | 同一段 A+B → B+C 只记一次 B，历史点读只发送当时前文 | [跨端样例](../PROJECT_MEMORY.md#反复出现的问题)，分别记录 OCR 后端和测试输入 |
| 学习与收藏 | 原句保留 looked up to、wonders，收藏为 look up to、wonder；重复点击与查词返回可复用 | [Windows 源码 PR #34](https://github.com/WhatsFish/LineLens/pull/34)：`--notebook-ui` 停止后在[小结](https://github.com/user-attachments/assets/0301f3b3-4dfc-44a2-a75e-1e65e2852eaa)收藏两项，核对原句和词形，无额外请求；`--cards` 验证词位缓存。待 Mac 同例复核 |
| 同句同词的独立收藏 | It was cold, and she got cold feet. [流式中收藏第一个 cold](https://github.com/user-attachments/assets/64b7af2f-b0c2-4c54-8ec9-87a845c82b78)，点[第二个 cold](https://github.com/user-attachments/assets/225bd734-eaf9-4295-8381-eb2a4059471a)，两个星标和补全互不影响 | [Windows 源码 db20285](https://github.com/WhatsFish/LineLens/tree/db202851f10b375d46afebf7e5e8cbcbe374ae6e/windows) 的 `--notebook-ui`、`--notebook`：重开 SQLite 和 v1 合并均保留[两个义项](https://github.com/user-attachments/assets/ccd71e23-9803-42e7-a4e1-b2122c9e38f9)，同步仍为一个词。旧条目对应首个词位；Mac 0.8.0 Build 50 已按词位区分收藏，离线检查覆盖重开、重复导入、独立删除和墨墨去重，双机互导待验 |
| 同步和数据兼容 | 升级保留旧收藏，墨墨令牌失效仍可本地收藏，续期后补同步且不重复 | [墨墨与单词本](../windows/README.md#单词本与墨墨)，分别验证本地保存和远端结果 |

### Windows 视频回归 · [#42](https://github.com/WhatsFish/LineLens/issues/42)

394e848 → [Windows PR #43](https://github.com/WhatsFish/LineLens/pull/43)，未发安装版或 Store。Ryzen 7 7800X3D，`--ocr-eval create` 的 development 30 个 1280×720 场景，PNG 与视频解码 BGRA 各 3 轮。预热后从传入位图到返回英文（不含解码、WGC），每后端 180 帧。内置 PP-OCRv6 Tiny/Small 整句严格相等 126/126 → 126/126，系统 60/126 → 60/126，均误收 0/54 → 0/54；中位数/P95 分别 30.46/68.59 → 32.46/72.31 ms、29.95/62.84 → 31.91/65.61 ms。进程 CPU 每帧 87.50 → 93.49、40.10 → 43.66 ms，托管分配 67508 → 67728、1159450 → 1159789 B（不含常驻模型）。单轮对照，未见提速，系统仍有长句和滚屏误读。

另用 `--ocr` 与 `--ocr-eval system` 跑同帧网页（左侧红底黑边黄字、右侧推荐、下方标题/频道/播放量）。720p 和 360p 上下换位及 360p 紧邻双语共 6 帧，内置 6/6；系统在加入局部复读前 4/6（英文在上时 you 误读为 yau、au），之后 6/6，均保留 last train.，两种分辨率去字幕各 0/2 误收。中/英候选中心 y（原窗像素，720p 目标 448/494）内置 451/495.5、系统 450.5/498.5。系统合框缩窄用模拟行框验证，只有同一帧第二次识别同时定位中英才采用；无中文语言包不要求系统定位，不猜测未分行的混合文本。

`--watch-ui`、`--cards-ui` 私有桌面 WPF 客户区渲染，[空帧及双窗截图](https://github.com/WhatsFish/LineLens/pull/43#issuecomment-8232868921)：216 → 81 DIP，再取成功同窗 317 DIP，失败和恢复均 WPF Active；固定场景 100/150% 模拟双窗不相交。两后端分别回放去字幕网页 → 热键精读并跟看 → 去字幕 → 历史点读，各新增历史 1、模拟提取 1、精读 1，空白和复用均不增加请求。`FollowCheck` 验证 A+B → B+C 保留同一个 B 及其前文。`--live`、`--video` 因非交互桌面 WGC 返回窗口过小，真实浏览器、系统前台焦点与剪贴板待交互桌面验证。

### Windows 遮中文

**署名与对白重叠** · [#45 自制双排列对照](https://github.com/WhatsFish/LineLens/pull/45#issuecomment-8245468325)，`6d5be48` → `cacd949`，Windows 11 26200 / Ryzen 7 7800X3D，源码未发布。`--mask` 生成 1280×540 黑边场景，轮换侧边校对、居中演员名、同时出现、消失、无对白和空白。两种排列各跑无提示和连续提示；内置和系统在播放器模式各由覆盖 16/20、无对白误收文字 8/16，改善至完整英文且覆盖中文 20/20，误收和误遮均 0/16；网页模式修后同样通过。各 36 次位图到返回（中位/P95 ms），内置播放器 50.2/106.7 → 52.2/74.3，系统 32.3/49.8 → 30.5/51.0；网页修后分别 64.3/90.0、30.9/43.1。不含取帧和桌面显示。署名与中文共用的像素会同时被遮，孤立人名与短对白仍可能混淆。

[Windows PR #45](https://github.com/WhatsFish/LineLens/pull/45) · [原始对照、双行字幕与冲突恢复](https://github.com/WhatsFish/LineLens/pull/45#issuecomment-8233448690) · [就绪条与跟看按下、开关、固定换句](https://github.com/WhatsFish/LineLens/pull/45#issuecomment-8244775431)。仅源码，生成帧合成与 WPF 客户区离屏渲染，不是实机播放器截图。

基于 [#43](https://github.com/WhatsFish/LineLens/pull/43) `44ffccb`。`--controls-ui`、`--watch-ui`、默认 Checks：旧双键、第三键单独回退及均冲突后手动选窗；独立模式回放网页双语帧，两套后端各新增历史、模拟提取和精读请求均为 0。`--mask`：两后端分别通过上述 6 个舞台场景的英文保护与中文定位；另测短、长、换位、换行、舞台、纯英文、空白和仅网页，均定位 5/5、误收 0/2，整句内置 6/6、系统 5/6（Let's → Letts）。隔离桌面验证非激活、穿透样式、失权模拟、迟到与比例映射。

对照 [Mac #47](https://github.com/WhatsFish/LineLens/pull/47) 与[补充验收](https://github.com/WhatsFish/LineLens/issues/42#issuecomment-8244381495)。Windows 私有桌面 `70814c6`：设置固定框至不透明 HWND 0.59 ms（单次，不含鼠标事件）。模拟帧提供器共调用 1 次；换句、空白、缩放、隐藏和恢复后均未增加。Esc 保留，快捷键恢复，同窗跟看读英文、停止后独立遮挡保留。模拟前台身份，实际前置自制窗口后请求等待 10 ms 采样，普通层遮罩落后 12/12，固定浮置 0/12；覆盖对话框与移除后重新浮置通过。

Windows 11 26200 / Ryzen 7 7800X3D，`d5cece7` → `70814c6`，内置 PP-OCRv6 Tiny/Small。1280×720 短、长、换位循环，各 24 次，中位数/P95（ms）。同一合成换句到 HWND 更新观测 102.1/206.5 → 45.8/78.2，采样开始到更新 80.9/159.6 → 33.7/45.5。热开关至首次可见 132.7 → 51.2（单次）；新版本冷加载 201.8，加载后首张纹理 96.7。内存 BGRA 复制至完整纹理 51.8/59.4 → 42.1/49.1，追踪 48.6/55.7 → 28.2/36.7；系统完整纹理 30.7/34.3 → 31.1/35.2。新版本另测复制至原生窗口提交 32.7/47.4。空白后阻塞可见至隐藏 252.1 ms、纯英文入队至隐藏 0.2 ms（单次注入，不含 OCR）。`--live`、`--video` 在非交互桌面 WGC 返回窗口过小；真实取帧到显示、露字与残留、托盘、鼠标穿透、全屏浏览器与播放器、混合 DPI 多屏留给 [#42](https://github.com/WhatsFish/LineLens/issues/42) 交互桌面复测。

### Windows 0.9.0 实机补验

[#48](https://github.com/WhatsFish/LineLens/issues/48) · 独立版 [2727e56](https://github.com/WhatsFish/LineLens/commit/2727e56f1320d92ff769e7a326a565c9128dc3ec)，Windows 11 Pro x64 26200、Ryzen 7 7800X3D、RTX 3070，单屏 1920×1080 / 360 Hz。Checks 用该提交的 Release 构建；实机测量用已升级的官方安装版 `LineLens.dll` 副本，核对模型和原生 OCR 库摘要相同。仅自制画面、临时配置和回环模拟，不是商店版。

**遮挡与恢复**：先让一个普通窗口处于前台，覆盖测试播放器下方的字幕区，再运行 `dotnet run --project .\windows\Checks -c Release -- --mask`；将它移到播放器右侧再运行。原检查隐藏激活过的对话框后，两次都回到原窗口，层级是原窗口在样例上方、遮罩仍高于样例。重叠时正确退出浮置，却触发 `Did not re-pin after dialog`；移开时通过。让样例回到前台，两者都恢复。修订后的检查只调整自制窗口顺序，不激活对话框；重叠、缩小避开、重新覆盖、隐藏分别断言。真实 100% / 150% × 背景重叠 / 移开四次通过，模拟前置时普通层落后 12/12、固定浮置 0/12。

| 场景 | 已测结果及边界 |
|---|---|
| 真实缩放 | 通过 Windows 设置从 100% 改为 150%，新窗口报告 96 → 144 DPI。自制动态双语窗口与 Chrome 159 访客本地页均检查自动、固定、移动、最小化、焦点、穿透、对话框避让及全屏。固定随恢复重现，自动最小化后清除。播放器固定框移动前后左上角分别为 (339,523) → (394,553) 和 (510,785) → (593,830) 物理像素。`--watch-ui` 在 144 DPI 通过。已还原并核对 100%。单屏未验真实混合 DPI；`--mask` 仅模拟负坐标、跨越原点及 100% → 150% → 100% 映射。 |
| 全屏 | 自制 D3D11 交换链同帧，无边框 → DXGI 独占 → 无边框，`GetFullscreenState` 为 0 → 1 → 0。每阶段每种遮罩各采 40 次，HWND 均可见且高于目标，但中央 180×32 中文笔画区亮像素数为 0 → 1488 → 0，未遮时也是 1488。**独占不能保证遮挡**，请用窗口或无边框全屏。读回是系统像素采样，不是物理面板录像。 |
| 发音、恢复和授权 | `--notebook-ui` 检查按钮及内存合成；另用系统 en-US 合成 `lukewarm`、`look up to` 并经 SoundPlayer 播放完成，不代表人工听感，未安装 en-GB。`--tour-ui`、`--maimemo`、`--models-ui`、`--controls-ui` 复测本地 DPAPI 读锁与重试、模拟 401 续期一次补交、断开、仅本地重启、双击授权只取一次且仅一次 POST、撤回无重放。未调用真实模型或同步账号。 |

**自动模式时延** · [48 轮原始样本](windows/0.9.0/mask-samples.csv)。100% 下两个独立进程预热，各循环 8 次以下三组：`We decided to call it a day.`（我们决定今天就到这里。）、`See you tomorrow.`（明天见。）、`We should take the bridge.`（我们应该走桥上。）。自制 1280×720 深蓝底动态窗口，英文在上，40 DIP 白字、行高 52、下边距 60；每轮转为纯英或空白，最后留空。内置 PP-OCRv6 Tiny/Small 与系统 OCR 各整句 24/24、定位 24/24，稳定空白 24 次均无误收或误遮。此小样本不代替上方开发集。

| 中位数 / 最近秩 P95 | 内置 | 系统 |
|---|---:|---:|
| 命中帧开始读取 WGC → 首次采到马赛克（ms，24） | 49.74 / 60.78 | 33.41 / 47.30 |
| 首次采到亮字 → 马赛克（ms，24） | 66.55 / 111.10 | 55.315 / 104.85 |
| 请求切为纯英 → 中文区清空（ms，12） | 91.635 / 122.19 | 61.37 / 83.39 |
| 请求切为空白 → 中文区清空（ms，12） | 296.82 / 322.63 | 294.63 / 300.71 |
| 空白路径最后有效纹理返回 → 清空（ms，12） | 288.845 / 299.89 | 294.57 / 300.66 |
| 进程 CPU 核数 / 轮（24） | 0.983 / 1.231 | 0.268 / 0.746 |
| 轮末进程工作集（MiB，24） | 321.45 / 329.5 | 179.70 / 188.5 |

测量用 `FollowSession` 的 `readFrame` 接口计时，调用真实 `WindowCapture.ReadFrameAsync`（独立自动、沿用提示框）；开始读取并非视频源生成时间。`DwmFlush` 后读取测试窗内中文区 (550,620) 的 180×31 像素：红通道 >228 超过 50 像素判亮字，否则 >38 超过 55 像素判遮挡，其余判空。观察到首个遮罩后再采约 120 ms，未采到重新露字；并非每次扫描输出都有采样，不能排除漏帧或保证物理显示无闪烁。切空后仍可能收到在途确认，计时起点不同；系统末次纹理到观测清空最大 300.66 ms，含调度与采样，不能保证屏上严格 ≤300 ms。CPU 为每轮进程 CPU 时间除以墙钟时间，含生成、观察及空白等待，不含其他系统进程；工作集非增量。

## 多模型 API

对照 [macOS 0.7.5 Build 49](https://github.com/WhatsFish/LineLens/blob/stable-0.7.5/Service.swift)（`69e05a5`）。[Windows PR #33](https://github.com/WhatsFish/LineLens/pull/33) 起测于[源码构建 574ead4](https://github.com/WhatsFish/LineLens/tree/574ead4/windows)，[Mac 评审](https://github.com/WhatsFish/LineLens/pull/33#pullrequestreview-6556807165)后在 [3c822c8](https://github.com/WhatsFish/LineLens/tree/3c822c8/windows) 复测以下五项。Windows 11 x64 26200、.NET SDK 10.0.405、`0.7.1-preview` 版本字段，**未发布**。[设置示例截图](https://github.com/WhatsFish/LineLens/pull/33#issuecomment-8213288431)为 96 dpi 浅色离屏渲染，150% 实机待测。[公开 0.7.1 和送审 1.7.2.0](../windows/README.md#模型与隐私)均早于七个共享预设和本次重构；送审版有文字授权，公开版没有。未在 Mac 上复测。

| 检查项 | 预期和复现方法 | Windows 源码验收与待测项 |
|---|---|---|
| 配置与迁移 | 按[共享目录](../shared/models.json)选择七预设，另测 Magpie 和自定义。切换地址、重启、加载旧配置 | `--models-ui` 逐项核对列表过滤、手填、路由、Bearer 归属、DPAPI 保存重载与撤回；旧 ID 0–3 不默认授权。`--controls-ui` 切服务或改地址清空密钥，改协议、模型、密钥撤销勾选，撤回清队列。Windows 0.8.5 单配置；后续源码兼容读取，多配置格式不支持降级读取。 |
| 三个实际入口 | 用 I like lukewarm coffee. 做整句精读、指定查词 lukewarm、跟看提取 | 见下表。`--models-ui` 先明确勾选，首次「验证并保存」只发一次固定例句，不带前文；缺重点、无讲解、未定位或迟到不保存。测试已通过的同一草稿、已有配置直存、仅本地保存不再发请求。查词用独立会话避免缓存命中。 |
| 流式响应 | 两协议各模拟 SSE 分段和完整 JSON，检查首段、推理隔离与开关 | `--models` 各测请求流式开/关 × 实收 SSE/JSON，每种组合 1 次 POST。首段、完整首行提前可见；推理字段和连续两个前置 `<think>` 块均未进入任何预览或最终正文，覆盖空白、第二个开标签拆包，保留正文中的字面标签。Magpie、自定义可关闭流式。 |
| 取消与恢复 | 模拟截断、401、余额不足和临时 429；取消不得迟到覆盖 | `--models` 截断、部分输出后失败、401、402、额度及日限额 429 各 1 次。临时 429 持续失败前台共 2 次，后台共 4 次；`Retry-After: 53` 回环实等约 53 秒后第 2 次成功，同账号另一等待者取消后 0 次，另一密钥立即成功。`--learning` 手动精读占位时把 We found 延长为 We found discrepancies.，放行仅发完整句 1 次，取消 0 次；429 等待期间延长并新增 Check the audit.，共 2 次 POST，重试索引 0 对应 audit、1 对应 discrepancies，队列清空。`--controls-ui` 停止后撤回，旧回复未入小结。 |
| Kimi 调度 | 国内预设同时触发跟看与手动精读，检查峰值、顺序、滚动预算与前台预留 | `--models` 模拟并发峰值 1，跟看首批 → 精读 → 跟看次批；模拟时钟核对[5 分钟内滚动 60 秒 3 次](../PROJECT_MEMORY.md#模型接入)及到期。`--models-ui` 来源失效、空批、授权撤回不发请求、不占用名额；停止整理遇 429 → 精读 → 查词，已有 2 次时后台让出第 3 次，取消不补发。K3.2 Flash 默认 `reasoning_effort=low`，关闭后不传。 |

**三入口结果**：`python .\scripts\model_catalog.py` 校验 7 个预设；下表均为 Windows `--models-ui` 实际设置与学习会话、注入 HTTP 模拟，不是线上推理。每行分别验证 1 次首连、1 次整句（译文和首项讲解）、1 次查词（词义与用法）、1 次跟看（重点、词义和原句）。所有服务真机、账号权限和真实模型表现待测。

| 服务 / 模型 | 协议 | 整句精读 | 查词 lukewarm | 跟看提取 |
|---|---|---|---|---|
| DeepSeek / `deepseek-flash` | Chat | 我喜欢温咖啡。✓ 首译先于结束 | 微温的 ✓ 前台关闭思考 | lukewarm ✓ 不改后台思考参数 |
| 通义千问（北京）/ `qwen3.8-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| Kimi（国内）/ `kimi-k3.2-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| 小米 MiMo / `mimo-v2.6-flash` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| OpenAI / `gpt-5.4-mini` | Responses | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| Ollama / `fixture-text` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| LM Studio / `fixture-text` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| Magpie / `copilot/gpt-4.1` | Responses | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |
| 自定义 / `fixture-text` | Chat | 我喜欢温咖啡。✓ | 微温的 ✓ | lukewarm ✓ |

**DeepSeek 首译 · [Windows 源码 0e8e9a2](https://github.com/WhatsFish/LineLens/commit/0e8e9a267218046ccdc6c1e66205a0762bd09bfe)，已随 Windows 0.8.5 发布**：0.8.0 两端未关闭[默认高强度思考](https://api-docs.deepseek.com/zh-cn/guides/thinking_mode/)。`--models` 检查官方 Chat 的 Flash、V4 Pro 和两个 Flash 旧名，前台带 `thinking.type=disabled`，明确推理模型、未知 ID 和 Responses 不带。Mac 源码用同一句 I like lukewarm coffee. 检查 4 个模型 ID 的请求体与首个模拟 SSE 文本事件，各 1 次。未测服务商线上耗时。

`--models-ui` 用 `I like lukewarm coffee.` 回环模拟 SSE：未指定关闭时插入 300 ms 推理，首行到达后等 WPF 译文控件可见才放行尾段。各 3 次，从发出请求到响应头 / 首段正文 / 首译控件 / 首轮完成的中位数（ms，不含绘屏）：官方 Flash 0.56 / 0.67 / 0.87 / 1.13；V4 Pro 0.40 / 0.43 / 0.64 / 0.95；同名 Flash 自定义对照 4.23 / 321.52 / 323.44 / 325.32。完整回答 1 次 POST；Pro 夹具刻意缺讲解，仅针对 lukewarm 补问 1 次。只验证请求参数与显示顺序，不代表真实供应商延迟或教学质量。

**固定回放，不是模型跑分**：按[Windows 复现命令](../windows/README.md#复现检查)从根目录执行 `dotnet run --project .\windows\Checks -c Release -- <检查参数>`。`--study-fixture chat` 和 `--study-fixture responses` 分别追加新 JSONL 路径，再 `--study-replay` 同一文件。回环 `fixture` 模拟 SSE（两段之间请求延迟 15 ms），每协议同组 15 句，串行 19 次 POST（含 1 次补问、3 次切换）。中位数如下，前三列从发出请求计时，末两列从提交台词计时，含补问，不含取帧、OCR 和绘制。

| 协议 | 响应头 ms | 首段正文 ms | 完整响应 ms | 首译 ms | 整句完成 ms |
|---|---:|---:|---:|---:|---:|
| Chat | 0.27 | 0.29 | 29.93 | 0.45 | 30.73 |
| Responses | 0.28 | 0.30 | 29.55 | 0.45 | 30.32 |

两组人工回答相同：原始候选首选命中 10/15、严格覆盖 14/23；可见和离线重解析均为 13/15、22/23，23 个可见项均能定位，补问前 14/15 有完整首项讲解。`shelved the proposal` 与 `shelved` 边界不同，`discrepancies` 先于 `looking into`，需人工判断语义与排序。真实多模型对比须另行授权后用 `--study-eval` 采集。

记录示例格式：平台及版本 / 渠道 / 服务与模型 / 协议 / 目录、模拟或真机实测 / 精读、查词、跟看各自结果 / 失败与恢复 / PR。未测项写明待测。性能对照记录样本数、发出请求到响应头、首段正文和完整响应的耗时。使用固定示例和脱敏结果。

### Windows 多连接复测

**用户反馈修订** · [1a427d6 → 36e62ce，深浅窄窗前后图与匿名服务选择](https://github.com/WhatsFish/LineLens/pull/44#issuecomment-8244673396)。`--models-ui` 在独立桌面渲染真实 WPF 控件（492×610 DIP，96/144 DPI）。[入门联调](https://github.com/WhatsFish/LineLens/pull/46#issuecomment-8244757476)：首次欢迎及跳过后重启不查目录，已有配置启动和打开列表各查三条预设回环路径；测试核对原始 URL 后转到临时 HTTP 服务，模拟认证拒绝 → 开放匿名目录，不点添加或刷新，列表下一轮自动显示三项。点 Magpie 无需输入密钥，返回入门不保存。勾选并验证前生成请求 0，之后固定例句 1 次。重开无重复，停服仅移除临时项；已有云端、非默认地址和自定义连接不自动查询。另测未启动、空列表、超时与手动密钥入口。未运行真实供应商软件或修改用户安装。

**原地授权** · [c509e56 → 197947e，精读浮窗、主页、跟看和设置前后图](https://github.com/WhatsFish/LineLens/pull/44#issuecomment-8245591368)。`--models-ui` 在独立桌面用模拟取句、回环 HTTP 和临时 DPAPI 文件复现未授权 Magpie `copilot/gpt-4.1`。`We decided to call it a day.`：拒绝、Esc、编辑、锁文件写入失败和接收方变化均未发送；允许连点两次仍只取句一次、原请求一次、验证例句零次。另验唯一匿名本机服务首次授权、重读授权、查词 reluctant、历史点读不带后来字幕。设置首行直接授权或撤回都不触发生成。精读授权不启动提取；跟看明确允许后只从确认时当前句开始。96 DPI 离屏渲染，不代表联合安装版、物理热键或真实前台焦点。

**入门与授权** · 首次欢迎及跳过后的重启不探测。进入连接列表仅发现一个匿名候选、未保存返回主页时，精读可核对接收方并授权继续原句；跳过连接时不启用候选。跟看页头有候选才可请求授权，未同意前不提取。

[任务 #42](https://github.com/WhatsFish/LineLens/issues/42) · [Windows PR #44](https://github.com/WhatsFish/LineLens/pull/44) · [同输入前后图、连接列表、编辑和首验卡](https://github.com/WhatsFish/LineLens/pull/44#issuecomment-8233339377)。Windows 11 x64 26200，Ryzen 7 7800X3D，.NET SDK 10.0.405，Release，`394e848` → `1bd491b`。源码使用独立桌面、临时 DPAPI 文件和模拟服务；非安装包或 Store。`--models-ui` 按 492×610、580×750 DIP 在 96/144 DPI 离屏渲染列表，首连另测 120 DPI。未改变系统缩放，未复测 Mac、物理输入、真实账号或服务商耗时。

- `--models-ui`：已授权和未授权旧单配置各锁定目标文件阻止替换，重开旧字节、密钥、协议与授权不变，解锁后再写成功。Kimi、Magpie 加两个同名不同地址的自定义服务共存，勾选 1 项。空主页复用首验，非空输入原样保留。A 正在精读并排队 2 条提取时切 B，旧队列发送 0、迟到结果未覆盖，切回 A 用原密钥再次成功。`--controls-ui` 撤回、重启、跳过 Mac 单发包及商店隔离通过。
- 上表九类三入口重新通过。`--models` 两协议 SSE/整包、推理隔离、Kimi 串行与预留、取消通过；53 秒限流回环实等 53016 ms。`--learning` 重试与撤销、`--magpie` 例句复用及流式回退、`--cards-ui` 和 `--watch-ui` 设置返回与历史上下文通过。

`--models-ui` 同一 `I like lukewarm coffee.` 回环 SSE，每种模型每版独立进程各 5 次。表内为中位数 / 最近秩 P95（ms，5 次下即最大值），从发送到各事件，首译为 WPF 控件有可见译文，完成为首轮结束，不计绘屏、取帧、OCR 或 Pro 补问。自定义同名模型模拟 300 ms 思考，官方前台关闭思考；首译均早于尾段，不据此推断线上提速。

| 路由与构建 | 响应头 | 首段正文 | 首译 | 完成 |
|---|---:|---:|---:|---:|
| Flash 改前 | 0.52/0.56 | 0.62/0.69 | 0.87/1.02 | 1.15/1.44 |
| Flash 改后 | 0.57/0.63 | 0.69/0.75 | 0.98/1.07 | 1.24/1.32 |
| V4 Pro 改前 | 0.35/0.38 | 0.38/0.41 | 0.58/0.62 | 0.81/0.86 |
| V4 Pro 改后 | 0.40/0.72 | 0.43/0.75 | 0.74/0.97 | 1.01/1.28 |
| 自定义 Flash 改前 | 3.89/4.43 | 314.98/318.08 | 316.97/320.15 | 318.79/321.93 |
| 自定义 Flash 改后 | 3.89/4.31 | 310.99/316.73 | 312.67/318.75 | 314.40/320.56 |

## 界面与交互

Windows 列依据[使用指南和测试入口](../windows/README.md)。实现记录与桌面验收分别维护。优先处理看电影时影响用户操作的差异。每行复测后填写版本、PR 或截图、通过项和剩余差异。

[Windows PR #34](https://github.com/WhatsFish/LineLens/pull/34) · [改前、改后和缩放原图](https://github.com/WhatsFish/LineLens/pull/34#issuecomment-8213498323)。Windows 11 25H2 x64 26200.10191，.NET 10.0.405；改前 `c5cbdae`，文档基线 `3ccafaf`，截图为[源码构建 ba0a25b](https://github.com/WhatsFish/LineLens/tree/ba0a25b9965cd0b6282abe548c14dfce1c97a2ce/windows)，非公开预览包或商店版本。独立桌面、[固定样例](scene.json)、回环模拟服务、临时库，WPF 客户区离屏渲染。初始 96 DPI，150% 用 WPF 视图树 144 DPI 重新布局和渲染，未改变系统缩放。真实桌面待测项沿用 [#32](https://github.com/WhatsFish/LineLens/issues/32)。

| 优先级 | 场景和 Mac 目标 | Windows 当前证据 | 实机对照 |
|---|---|---|---|
| P0 | 精读浮窗标题操作 | Windows 源码 `--watch-ui`：call it a day → 点 call → 收藏原短语 → 返回，核对发音与星标等宽等高、对齐首行。另用 Be that as it may 和折行释义在 388 DIP 宽、96/120/144 DPI 离屏渲染 | 对照 Mac，短语发音和收藏在标题右侧，单词英美发音仍在音标旁。未改系统缩放，Windows 0.8.5 已发布 |
| P0 | 快捷键精读等待 | Windows 源码 `--cards-ui`：示例字幕 I am asking you to take a few ounces of lukewarm coffee.，模拟延迟和分段回复；原句保留，首译替换占位，生成中可停止，隐藏、取消、失败、Esc 和完成均停止动画 | 对照 Mac `StudyProgress`，识别时不显示占位，关闭动画保留静态波形。Windows 独立桌面渲染，未验证物理热键和播放器前台焦点；Windows 0.8.5 已发布 |
| P0 | 输入、精读、深浅色信息层级 | `--cards-ui` [主页](https://github.com/user-attachments/assets/faafeb1f-9b94-4c98-a413-cfcdfd8cff03) → [精读](https://github.com/user-attachments/assets/66b4905b-ff49-4a67-a074-5b6adaea1047) · [深色](https://github.com/user-attachments/assets/5626861d-3ac0-4d83-a741-8462894feec2)；默认 580×750、窄窗 492×610 DIP，长页与切页通过 | 固定场景 520×680；窄窗使用单层纵向滚动，末行可达。待实屏变更 DPI |
| P0 | 跟看、历史、双窗、Esc | `--watch-ui` 当前句与倒序历史分别点读，旧句不带后文。[双窗](https://github.com/user-attachments/assets/46712775-b18c-48ac-94c1-35c6a46ba823)移动避让，Esc 先关菜单再[仅留跟看](https://github.com/user-attachments/assets/95400cae-9dbc-45f7-8a2f-e3fe1902d1fa) | Windows 跟看按句号拆分最后一帧，暂停精读保留完整输入。浅灰、黑底两档已渲染；样例窗口恢复 WPF 激活，真实前台焦点、WGC 与桌面合成待测 |
| P0 | 原句和短语内直接点词 | `--cards`、`--cards-ui`、`--watch-ui` [标题点 call](https://github.com/user-attachments/assets/20755e96-c480-4292-b3d9-873fc6b1ea66) → [独立星标](https://github.com/user-attachments/assets/5310172f-9e65-4887-909b-bc56148d5a88)，等待中切词、返回原卡和分页通过。复审 `db20285`：3D and D 仅独立 D 可选且序号为 1；Chat 和 Responses 均不提交 3D 内的 D | 原生选文、键盘与过滤菜单保留；检查使用 WPF 字形命中和路由事件，非物理鼠标。Mac Build 50 同步词界，离线检查覆盖 3D and D |
| P0 | 跟看小结收藏和词形还原 | `--watch-ui` [小结](https://github.com/user-attachments/assets/5be7b277-ab07-4205-a932-3657bd814ac6)与[单词本](https://github.com/user-attachments/assets/f30bc75a-1df4-4abb-abcd-423d688db34a)共用星标；`--notebook-ui` 另验两种词形和编辑重开 | Windows 保留独立单词本窗口，不发送同步请求 |
| P0 | AI 提取授权和撤回 | `--models-ui` [精读原地继续、设置首行撤回、跟看单独开启](https://github.com/WhatsFish/LineLens/pull/44#issuecomment-8245591368)；`--controls-ui` 切换接收方重置授权，撤回清空停止后的队列，迟到回复与重启均不恢复 | 保留 Windows 明确授权，不默认向中转发送文字；新入口仅源码 |
| P1 | [设置分区与返回精读](macos/0.8.6/settings.png) | Windows 源码 `--models-ui`：492 × 610 主窗 Magpie / English 首连，WPF 96、120、144 DPI；`--controls-ui`：深浅主题、模型入口、改键、Tab、Esc、未保存提示、取消测试与下载、模拟升级；`--cards-ui`：诊断末项及返回保留精读位置 | 对齐 Mac 同窗导航与主题，Windows 已应用的改键等不回滚。0.8.5 仍为模态，0.9.0 起使用新导航；独立桌面验证，未改系统缩放或复测 Mac |
| P1 | 就绪条展开回主页、关闭、改键 | `--watch-ui` [就绪条](https://github.com/user-attachments/assets/90c5b354-8482-45e5-9da5-b9296d9d9608)：就绪恢复单词本，箭头回精读，× 后按键仍可用；改键与冲突回退通过 | 模拟注册，未占用全局热键；源码版可恢复最小化的设置或展开返回精读 |
| P1 | [就绪条](macos/0.8.6/standby.png)精读、跟看与遮中文 | Windows `--watch-ui` 检查三项非激活样式、无目标重试与不复用旧窗口。交互桌面以独立 `--source` 播放自制字幕，系统鼠标输入分别点击原两项，对照 Ctrl+Shift+Alt+7/8 | Mac 三项为平面快捷操作。Windows 0.8.5 已发布前两项，四次均取到样例 WGC 字幕，未弹主页；跟看保持视频前台，精读卡获焦。鼠标精读 Esc 一次返回，组合键精读后首次 Esc 未收起，原因待核。第三项仅源码，待实机验证 |
| P1 | 读音与音标位置 | `--notebook-ui` 核对英美入口、短语与详情；en-US 本地内存合成成功，未安装的 en-GB 禁用 | 未外放，英式合成、听感和中断待实机复核 |
| 平台独立 | macOS 0.8.0 用 Sparkle；设置中可手动检查、关闭自动检查 | Windows 0.8.5 预览版从联合正式版与 Windows 预发布中按数字选最高可安装版本，跳过 Mac 单发、草稿及其他预览；离线模拟 0.9.10、0.10.2、0.11.0 与分页。仅 ZIP 时不执行，损坏包不退出，验证通过才交给安装向导；跟看中拒绝升级。商店版只打开 Store | 公开 Windows 0.8.0 ZIP 无此入口。待下一次补丁用已发布客户端核对系统提示、退出、设置与单词本保留，另测商店包 |
| 独立安装 | macOS 沿用 DMG 和 Sparkle | [Windows 0.8.5 预发布](https://github.com/WhatsFish/LineLens/releases/tag/windows-v0.8.5) · 原版向导默认简中、切换英文后取消；重定向身份、路径及快捷方式实测双语新装、0.7.1 升级、占用与降级拦截、卸载。发行 DLL 在私有桌面显示 abf3765f44，重读测试设置和 SQLite 收藏；升级、卸载后摘要不变 | 发行 DLL 注入 0.8.0 版本号，实连 GitHub 下载验包，在系统启动前截停；0.8.5 不自更新。待下一补丁实测完整系统交接，另测缺 VC++ 的干净环境 |

## 交接格式

在 PR 中写明场景、两个平台的版本与提交、操作路径、预期和实测。功能改动附测试结果，界面改动附参考图链接和同输入截图或短视频，记录系统缩放、是否使用模拟数据及保留差异的原因。未完成项附后续任务链接。另一端复测通过后更新对应行。

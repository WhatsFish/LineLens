# LineLens 项目记忆

LineLens 帮中文学习者在看英文视频时快速弄懂一句台词，再按兴趣深入。评估改动时，先看用户能否在视频旁尽快得到答案、找到真正想学的表达、顺手回到播放。

## 两端如何共建

macOS 和 Windows 的开发者及 AI 会话都可以维护本文。打开任务时读相关段落，完成时问一句：另一端下次实现同类功能，知道这件事能少走弯路吗？如果能，就在原段落补上决定、原因和可复现的例子。行为改变时替换旧结论，保留必要的历史原因或 PR 链接。

- **共同目标** 描述希望用户获得的体验。平台实测请标明 macOS 或 Windows、验证方法和限制。两端有差异时写明各自行为，等另一端验证后再合并结论。
- **证据入口** 使用相对路径、公开 PR 或自拟例句。版本变化写入 [CHANGELOG.md](CHANGELOG.md)，操作步骤放在 [README.md](README.md) 或 [Windows 指南](windows/README.md)。待验证的想法留在讨论或待办中。
- **轻量写法** 例如「Windows · 精读和跟看默认用 Alt+1、Alt+2，冲突时整组尝试 Ctrl+1、Ctrl+2。两组都被占用时仍能手动选窗。」
- **功能同步** 任何一端先实现的产品能力都要评估另一端。用[验收表](design/FEATURE_PARITY.md)追踪入口、实际行为、异常恢复和版本覆盖。模型服务按[多模型 API](design/FEATURE_PARITY.md#多模型-api)逐项复核，区分目录可选、实际可用和已发布。
- **界面基线** [设计参考](design/README.md)按场景标注 Mac 稳定版本、Build 和源提交。两端用同一份台词和回复截图，[验收表](design/FEATURE_PARITY.md)分别记录功能、实机证据和下一步。Windows 的可撤销授权单独验收。
- **发布协作** [联合发布](CONTRIBUTING.md#联合发布)按同一提交准备两端安装包，先完成的一端上传 GitHub 草稿。大版本和次版本联合发布，单端功能或修复可独立发补丁。Mac 通过 Sparkle 推送，Windows 补丁用 `windows-vX.Y.Z` 预发布，GitHub Latest 留给联合版，商店进度单列。

## 看视频时的取舍

| 场景 | 共同目标与原因 |
| --- | --- |
| 暂停精读 | 精读和跟看是独立全局操作，macOS 0.8.4 增加独立遮中文。观影浮窗优先展示台词、加载状态与释义，模型配置等管理操作留在主窗口。此前的指向识别增加了快捷键和学习成本。 |
| 跟看 | 固定用户选中的视频窗口，切换其他应用时继续跟看。当前句、历史和停止入口要容易发现。点开精读后仍能回到跟看。用户不愿手填前文，因此从同一来源的历史取当前句之前最多八句。 |
| 本地识别 | 截图、窗口预览和 OCR 留在本机。macOS 和 Windows 跟看没有已存偏好时默认开启「AI 提取」，选窗和跟看页头共享手动选择，快捷键和就绪条也沿用。只有主动开始跟看且模型就绪时才按偏好提取。Windows 主分支和商店送审版还须单独授权向所选模型发送文字；旧配置、自动发现和偏好不能代替授权。用 `--controls-ui` 验证更换接收方须重新授权、撤回后清空待发队列。GitHub 0.7.1 预览版没有这项授权。计费说明放在使用指南。 |
| AI 学习提取 | 学习小结中的已确认知识点可直接收藏，和精读共用原句、标准词形、去重和同步规则。Windows 中途开启只从当前句开始，不补发历史。无模型、换服务、取消或停止不会改写偏好。用 `--controls-ui` 验证重启和各入口。未匹配到原句的重点清预标、跳过，不阻塞新字幕；真正的服务或格式错误保留手动重试。用 `--learning` 连续回放 11 次失配后再发正常句。 |
| 交互成本 | 用户关心从暂停到理解的等待、操作次数和影片遮挡。对照真实观看反馈调整默认值。保持原生交互，按任务需要并行开发。 |

**macOS 0.8.4 · 中文字幕遮罩** ⌥3 锁定前台窗口（跟看时沿用跟看目标），再按关闭。单独使用只在本机取帧，不记历史、不调用模型。与同窗口跟看共用取帧，停止跟看后快捷键开启的遮挡仍继续，改跟其他窗口时清除。跟看底栏也能临时开启，箭头可手动框选。自动模式先用英文定位中文，随后最多记住搜索位置两秒，局部 Vision OCR 每帧核对两种语言和宽度，失败时用完整流程重新定位。自动遮罩在最后一次确认中文后最多保留 300 毫秒，空白帧不续期。只识别到英文或检测到窗口位置、尺寸变化时清除旧遮罩。自动模式将取帧和识别计入 120 毫秒目标周期，至少休息 20 毫秒。用 mask 检查的配对计时只比较识别阶段，实际露字时间还受取帧和窗口绘制影响。后续源码中，待用条下拉、菜单栏和跟看底栏能直接在原窗口拖框，松开应用，Esc 取消。固定模式先盖不透明底，再取一帧生成静态马赛克，按窗口比例跟随。独立使用只轮询窗口信息，同窗跟看继续读取英文。同一目标可用 ⌥3 恢复选区，切换目标恢复自动。播放器在前台且未被覆盖时，固定遮罩使用浮动层以避免点击播放器时短暂露字。用 mask 连续前置窗口 12 次，再核对对话框避让和恢复。用 bash scripts/tool.sh mask 生成双语帧、检查英文保护和 AppKit 窗口移动。真实播放器、全屏和多屏待实测。

**Windows 源码 · 遮中文** 默认 Alt+3 单独回退 Ctrl+3，先注册已有精读、跟看双键。独立与跟看临时遮挡分开，只有跟看写历史和提取。固定区域松手同步提交不透明底，共用一次取帧生成静态纹理，之后独立模式只检查窗口。前台无遮挡才浮置，缩放、隐藏和恢复沿用同一纹理。同窗快捷键可恢复比例框，换来源清除。自动模式以最新 WGC 帧替换待处理帧，目标周期从 120 调至 60 ms（含取帧和识别，休息至少 20 ms）。内置 OCR 在就绪条预加载，用两秒内位置缩窄检测，失败全带重读；跟看可先贴遮罩再同帧读完整英文，只有与 300 ms 内完整结果完全一致时才省去复读。系统 OCR 局部纠错后同步行文字，保护 360p 的 you/yau 英文框。窗口约 75 ms 独立检查，自动过期设 280 ms 给调度留余量，空白和重复帧不续期。用 `--mask`、`--controls-ui` 和 `--watch-ui` 复测，真实桌面差异见[验收表](design/FEATURE_PARITY.md#windows-遮中文)。

**Windows · 署名干扰** 中文行没被遮挡时，先对照同帧候选框和选中的英文，不要只放宽中文行高。上方演员名可能被当成对白，导致中文保护区被裁掉；左侧署名也可能因左边缘接近而误拼成换行。分别检查中英邻接、横向重叠和姓名与中文合框，使用 `--mask` 的自制双排列序列复测，不依赖固定色值或台词。

## 模型接入

macOS 0.8.3 · 设置中的「模型与连接」按服务显示已保存的模型，勾选表示当前使用，绿点表示模型列表包含所选 ID。打开设置或刷新时，内置服务用已授权的钥匙串密钥读取各自的模型列表，不触发生成。Kimi 列表只显示品牌名，接入地址在配置页说明。自定义接口按地址保存，手动测试。切换立即生效并停止旧服务的提取。保留旧版 Magpie 和自定义地址，测试用独立 defaults 覆盖切换与重开。截图使用模拟状态。

macOS 0.8.1 · 首次启动提供离线体验、连接模型和仅本地跟看。已配置用户从应用菜单「入门体验…」重看。离线示例使用 design/scene.json，逐词复用精读组件，收藏只写内存。示例按句换行并撑开原文，模拟等待约 1.2 秒后分段展示。点词立即跳过演示，返回短语可看到完整讲解，系统开启减少动态效果时直接展示。仅本地跟看重启后沿用，连接前禁用字幕提取，验证后空白主页直接显示本次验证结果，已输入的台词由用户主动提交。进入服务列表（已有配置可点设置里的「检测本机服务」）时只向 Magpie、Ollama、LM Studio 的预设回环地址查询模型列表，不带密钥、不写缓存。用 bash scripts/tool.sh test 验证旧配置、离线查词和收藏隔离，model --discover 核对本机模型数量，screenshots 检查首次页面。

macOS 0.7.2 Build 46 起和 Windows 源码 · 首次启用用 I like lukewarm coffee. 验证译文、重点和对应讲解后保存。已配置用户可直接保存设置。Windows 必须先勾选发送文字，点「验证并保存」；只保存未授权草稿不发请求，下次首次启用仍需验证。「测试精读」通过后，同一草稿可直接保存。更换接收方清除授权，撤回后不自动重放待发字幕。内置预设标为 Beta，区分目录校验、模拟接口和真实账号验证。Windows 0.7.1 预览包和送审 1.7.2.0 均早于共享预设和这次改动。

Mac 和 Windows 的 [共享预设](shared/models.json) 随包交付。新增 Bearer 鉴权的 Chat Completions 或 Responses 服务时，在目录中增加稳定 ID、显示名、基础地址、协议和按优先级排列的文本模型。macOS 0.7.3 起和 Windows 源码两种协议默认请求流式输出，Magpie 和自定义网关可关闭。服务端返回完整 JSON 时直接解析，避免重复计费。Kimi K3.2 Flash 默认使用低推理强度，可关闭「快速精读与查词」。性能诊断区分响应头、推理、首段正文和完整响应，推理内容不进入学习卡。已保存配置沿用旧标识，Windows 的枚举值 0–3 保留，新增服务持久化目录 ID。模型候选参考 Models.dev，公开目录只用于开发时核对，禁止用在线数据直接改写密钥接收地址。

**Windows 与 macOS · DeepSeek 首译**：流式响应头和推理已到、首段正文却很晚时，先核对[服务默认思考模式](https://api-docs.deepseek.com/zh-cn/guides/thinking_mode/)。0.8.0 后的源码仅为官方 Chat 的 Flash、V4 Pro 及[两个 Flash 旧名](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)前台请求发送 `thinking.type=disabled`，不按模型名改写自定义网关。`--models-ui` 阻塞回答尾段核对首译先显示。首轮完整响应后再次发出请求可能是首项缺讲解的单次补问，不能仅凭耗时认定流式重发或失败原因。Mac 0.8.3 已同步，离线测试覆盖请求体和模拟 SSE 首段正文；真实 API 延迟待测。

macOS 0.7.5 和 Windows 源码 · HTTP 429 可能来自并发、频率或用量控制。只显示归类后的原因，避免暴露原始错误。精读优先，跟看下一批等待前台完成。同一服务沿用 Retry-After，短期限流精读最多补试一次、跟看最多三次，明确额度不足或已开始输出时跳过自动补试。65 秒内的冷却显示可取消倒计时。Kimi 国内预设串行发送学习请求，遇到临时限流后 5 分钟内按滚动一分钟 3 次调度，已有 2 次请求时暂停后台提取，为精读留一次机会。停止跟看后整理剩余字幕也受此约束。Windows 用 `--models` 验证 53 秒回环等待、恢复与取消，用 `--models-ui` 核对九类服务、三入口以及 Kimi 整理中给手动请求留位；[验收表](design/FEATURE_PARITY.md#多模型-api)分列模拟和待测项。

运行 `python3 scripts/model_catalog.py` 校验配置，可追加 Models.dev 的 api.json 快照路径检查地址、文本能力与弃用状态。Mac 使用 `bash scripts/tool.sh model <服务 ID> [模型 ID]` 逐项验证精读、指定查词和跟看，按需从环境变量 LINELENS_TEST_KEY 读取该服务凭据。每次最多三次调用，可能计费。用固定咖啡例句，仅记录本次结果，精读耗时从调用 Tutor 到首段正文或完整回复。通过格式检查仍需人工判断学习质量。Windows 运行 Checks 验证目录和地址，再实测新旧设置切换。

## 精读与查词

**两端 · 精读点词** 浮窗和主窗口的英文原句、短语、搭配和句式标题都可点词。指定查词菜单仍过滤常见虚词，直接点词允许 of 等虚词，按原句中的位置缓存，保留原来的译文、讲解和收藏。用 They took Ben for granted. 验证标题 take 查原文 took，生成的 someone 不可点，原句中的 Ben 可点。用 It was cold, and she got cold feet. 区分两个 cold，切换到 feet 后单独收藏 foot，返回短语复用原讲解。加载中换词、返回及按 Esc 时检查迟到回复。Windows 源码用 `--cards` 核对请求中的词序和所属表达，`--cards-ui` 核对键盘、原分页、双星标与等待中返回。

**macOS 0.7.2 与 Windows 源码 · 发音** 精读、指定查词和单词本详情复用系统英语语音，朗读当前显示的表达。用 lukewarm 检查英美音标旁的按钮，旧收藏缺音标时显示英、美两个入口。用 look up to 检查整段美式朗读。切换词条、收起窗口时停止。系统按拼写合成，多音词可能与音标不同。Windows 用 `--notebook-ui` 检查缺失语音禁用及可用语音的内存合成；实际听感需另测。

整句精读先给自然中文译文。指定查词先给目标词的直接义，再单列本句用法。词汇、短语、固定搭配和句式都可以成为可独立切换、复制的知识点。首选最能解除理解障碍的一项，只有一个重点时直接展示。macOS 和 Windows 0.7.0最多显示四项。Windows 用 `--cards` 和 `--cards-ui` 验证首项详解与原文匹配、按需切换及复制边界，避免把一项的讲解挂到另一项。

| 回归输入 | 应观察的行为 |
| --- | --- |
| They love a good audit. | 优先解释 audit 的审计、查账义。懂词即可理解的修饰成分放入用法。 |
| Like climbing Everest without supplies. | macOS · 地名是理解动作或比喻的关键时，单列为词汇。离线回放模型只列 supplies 的响应，确认仍可点开 Everest，切回时保留 supplies 的详解。普通角色名和仅交代背景的地点不自动补入。 |
| She has the best interests of the team in mind. | macOS · 分列 best interests 和 have … in mind，保留原句定位及「为团队着想」的整体含义。 |
| She got cold feet. | 整体解释习语，避免把 cold 和 feet 各列一项。 |
| We need to get ABC back on its feet. / They took Ben for granted. | macOS · 精读、跟看小结和收藏用 get something back on its feet、take someone for granted。可替换的中间宾语用 something 或 someone，原文定位、译文和本句用法保留具体对象。用离线测试核对流式输出、补问和墨墨待同步词形。 |
| He consults on logistics. / I’m not long on logistics. | 区分可复用表达和领域名词。展示 consult on 或 not long on，保留原句词形以便定位，logistics 可单独学习。 |
| I am asking you to take a few ounces of lukewarm coffee. | 兼顾 lukewarm、a few ounces of 和请求句式。切换时保留整句译文，避免无依据地把 take 推断成喝。 |
| My assistant needs to make a copy. | 固定动宾搭配保持完整。模型把详细解释写进重复的搭配行时，仍应能切换到 assistant 并分区阅读。 |
| deferred to you. | macOS · 收藏 defer to。短语和搭配应包含本句用法、关键结构、例句。仅有本句用法时自动补一次。区分尊重对方判断和 defer a decision 的推迟义。 |
| We started digging into regulations. | 两端 · 模型只返回译文和「短语｜digging into｜深入研究」时，保留译文和短语，提供 regulations 查词。首项缺少讲解时自动补问一次，仍缺失时让用户重试。用离线测试验证补问次数、重试和切回首项的缓存。 |

**响应速度** 首次请求优先返回译文、候选和首项详解。其他重点点开再加载，已完成的结果在当前句内复用。切换、重试、取消和编辑后验证迟到的回答不会覆盖新选择。记录首译、首项完成、首次换卡、缓存返回，区分是否包含系统取帧、OCR 和渲染。比较同一批输入和模型，多次测量，明显退化时先评估简化或回退。

**跨端参考** [macOS 结构化精读 PR #11](https://github.com/WhatsFish/LineLens/pull/11) 与 [0.7.0 build 43](https://github.com/WhatsFish/LineLens/pull/15) 提供验收案例。Windows 用 `--study-replay` 分开核对原始候选、可见选项与首项所属，不用严格词界命中代替释义评审。

## 单词本

macOS 0.7.0（Build 43）优先支持看剧时收藏、在本地整理和通过官方 API 自动同步到墨墨，方便用户在原有词库统一复习。本地背诵排在后面。收藏当前知识点时复用已生成的讲解，保存与导出无需模型请求。

- macOS · 单词收藏结合原句还原名词单数和动词原形。验证 personal vendettas → vendetta，He lives here → live，saved many lives → life。不同原句保留各自的笔记，墨墨按原形去重。旧记录优先保留已确认的拼写，备份中的可选 originalWord 保存原词形。
- macOS · 精读保留原句词形，收藏可识别的动词短语时用原形。用 looked up to 和 looks up to 验证单词本与墨墨都用 look up to，原句各自保留。固定表达 used to 保持完整。
- macOS · 打开或恢复单词本时，旧版 get ABC back on its feet 这类短语在原句和简释都能核对到同一名称时归为通用表达，originalWord 留存原写法。跳过已有改写标记、墨墨已确认的拼写和同句键冲突，保留笔记和详解。
- 本地按「类型、忽略大小写的表达、英文原句」去重。用 lukewarm coffee 和 lukewarm response 验证同词不同语境能各自保存。流式中收藏后应只补全对应卡片，取消收藏后迟到的结果不能重新添加。
- macOS 的墨墨同步为 Beta，0.7.1（Build 44）起同一账号可直接更新令牌，401 后暂停请求并保留自动同步偏好。更换账号先断开，再连接以重建同步记录。Windows 对齐时验证失效后仍可本地收藏，重新连接后可补同步。OAuth 自动续期需另行验证。墨墨使用[官方开放 API](https://open.maimemo.com/) 的个人令牌，设置和单词本共用连接。开启自动同步后，只发送词汇、短语、搭配的表达。跨原句去重，查询词库和学习记录后直接加入学习计划，advance 为 false。部分写入时复查实际记录。取消收藏仅影响本机，句式与语境可随 Anki 导出。测试覆盖失效授权、重复词、部分写入和断开连接。
- 跨端备份参考 [Notebook.swift](Notebook.swift) 的 NotebookData v1。UTF-8 JSON 包含 version、entries、imported。每项用 UUID、ISO 8601 时间、类型、表达、释义、原句、译文、分区详解、笔记及待补全状态。恢复按 ID 和原句去重键跳过已有项，imported 字段导出为空，恢复时忽略。墨墨同步状态随本机连接维护。Windows 实现后需互测往返。

**Windows · 单词本** 精读、查词和小结复用已有内容。相同原句中的重复单词可分开收藏：首次出现沿用类型、忽略大小写的表达和原句，后续出现另存 `wordIndex`（原句 UTF-16 起始偏移，从 0 开始）。SQLite 和 NotebookData v1 共用这个可选字段；按 `originalWord` 补全时也必须匹配词位。用 `--notebook-ui` 在第一个 cold 流式返回时收藏，再查第二个 cold，确认重开后两个义项独立，墨墨仍只同步一个词形。`--notebook` 核对旧词形碰撞、位置和 v1 合并，`--maimemo` 模拟令牌失效及部分写入。macOS 0.8.0 沿用相同的 UTF-16 位置与首词兼容规则，点查按实际词位还原词形。用 bash scripts/tool.sh test 验证独立补全、SQLite 重开、备份重复合并和同步去重。交换多义项备份前两端应先升级至 0.8.0。

## 反复出现的问题

- **Windows · 应用内更新** 0.8.5 起独立预览版默认启动静默查官方 GitHub 发布列表，手动检查和开关在设置；有包身份时只用 Store。按数字版本选择联合正式版 `stable-X.Y.Z` 或 Windows 预发布 `windows-vX.Y.Z` 的最高可安装版本，跳过仅 Mac 的发布，Latest 留给联合版。必须配套同版本 x64 向导及同名 `.sha256`，核对 GitHub 资产摘要、校验行、文件版本并保留 Internet 区域标记。仅有 ZIP 时只给手动下载入口。用户主动升级且学习空闲才交给系统启动，成功后走托盘退出路径。离线检查和 `--controls-ui` 使用模拟发布与启动器。公开 0.8.0 ZIP 需手动更新。

- **macOS · 网页双语字幕** 识别白字和深色描边黄字，合并同一行拆开的英文，二次识别避免截短句尾。小窗口中英合框时按颜色重读，遮罩用双语识别复核英文边界。精读未取到台词时按提示和操作区实测高度收缩。用 `bash scripts/tool.sh mask` 核对红色背景黄字双语和仅有标题的对照画面。
- **两端 · OCR** 用同一场景的有字幕和无字幕画面对照。覆盖左对齐长短双行、中英双语、网页标题和频道名、舞台标志与车牌。无对白时误收一行也会污染历史与后续 AI 请求。保持短对白及句中数字。
- **两端 · 滚动字幕** 用连续画面 A+B、B+C、C+D 检查重叠去重。按句末标点、换人标记和时间间隔整理历史。点读旧句时只使用当时的前文。来源切换和停止重开也要测试。
- **macOS · 快捷键** 默认 ⌥1 精读、⌥2 开关跟看，方便单手操作。0.8.4 增加 ⌥3 遮中文，已有改键优先。改键后检查主页、菜单栏、重启持久化和冲突时保留旧键。
- **macOS · 最小化** 主窗口缩为可拖动的就绪条。为方便发现返回主页的入口，在 × 左侧常显双向斜箭头。从设置或单词本最小化后，点箭头应直接回到精读主页，点「就绪」则恢复原页面。点击精读或使用热键从原位展开，Esc 收起精读并交还播放器焦点，就绪条回到原位。直接用热键精读后按 Esc 也应出现就绪条。观影时最多同时显示跟看和精读两个面板。跟看、历史或小结面板可见时隐藏就绪条，从跟看进入精读后按 Esc 只留跟看面板。收起最后一个面板后恢复就绪条。用户主动点 × 隐藏后，快捷键仍可用，直到再次最小化才恢复就绪条。
- **macOS · 浮窗** 首次弹出时直接测各区块内容高度，避免上轮滚动区域与下一轮窗口高度相互影响。验收时从加载到结束先不切换标签，再检查长短页互切和极长内容滚动。
- **macOS · 更新窗口** 主窗是浮动面板，Sparkle 检查进度和安装提示分别用普通窗口。验证时让旧构建点「检查更新」，确认提示盖在主窗上，最小化主窗后仍可操作，重新打开主窗也不会遮挡。更新窗口关闭后再次最小化应交还播放器焦点。
- **macOS · 正式分发** 0.7.2 Build 46 首次通过 stable-0.7.2 公开分发，应用和 DMG 分别公证。等待进程中断时先用 notarytool history 核对文件和提交编号，用 wait 续接已有请求。钥匙串暂时不可用时先复查配置和提交记录。发布后比对回下载文件、线上 appcast 的构建号和签名，再用旧版检查更新。
- **macOS · 钥匙串** 启动时跳过模型列表预取，模型设置按需刷新。墨墨自动同步仅读取已授权的令牌，钥匙串需要交互时保留待同步项，在单词本底部点「立即同步」直接重试授权，墨墨设置仍可从右侧打开。离线模拟锁定和手动重试，区分系统授权失败与墨墨 401。
- **macOS · 授权** 临时签名构建替换后，系统开关即使打开，当前程序也可能无法取帧。曾因从构建目录启动、系统设置却选中 Applications 的旧副本而回退。用 [本机安装脚本](scripts/install-local.sh) 备份旧版并更新固定路径，核对实际运行路径、构建号和签名，再在应用内检测。检查首次安装与升级，分别记录签名、公证和自动更新结果。
- **Windows · 字幕去重** [先对齐相邻整屏](windows/LineLens/CaptionHistory.cs)再拼接滚动字幕，单靠放宽相似度会误合并新句。[回放](windows/Checks/FollowCheck.cs) A+B → A → A+B，或模拟首词、连字符抖动，应原位保留记录；12 → 13、can → can't 和间隔后的重说应另记。只读到句尾或连字符变化会使逐词重叠失效；整句恢复并带下一句或行末换人标记时，先核对首句与历史末句。`--learning` 回放 and could use someone like you. → someone like you. → 原句加行末 `-`，应只提取一次；换人标记在句首或已跳过重叠部分时保留重说。
- **Windows · 双语定位** `CaptionOcr.ReadAsync` 可传入每帧新建的 `frameRows`，候选已加回裁切偏移，单位是完整取窗位图像素，不是 DIP 或屏幕坐标。候选含网页干扰，不能把每个汉字框都当字幕。`--ocr` 和 `--ocr-eval system` 对照两种排列、360p 紧邻双语和同页空白。系统 OCR 缺简中包仍可读英文；识别合框时必须同时找到内部独立的中英行才缩窄英文保护区。
- **Windows · 学习提取** [在空帧开启](windows/Checks/LearningUiCheck.cs)后只读到旧句尾，历史可保留整句，但不能补发开启前的内容。请求期间若标点或连字符变化，按修正后的原句[重新匹配重点](windows/Checks/LearningCheck.cs)。同批保留已匹配的结果，未匹配的重点清除预标并跳过。服务或响应格式错误暂停并允许手动重试；来源暂时不可用时暂停，已中断的请求可在恢复后重试，来源关闭则取消剩余队列。
- **Windows · 托盘** 跟看时点主窗口 × [收进托盘](windows/Checks/TrayCheck.cs)，应停止取帧、取消未完成的精读和提取，已注册的快捷键仍可唤回。
- **Windows · 观影窗口** `--watch-ui` 区分就绪条恢复单词本、设置与箭头回主页。0.8.5 之后的源码与 Mac 一样在主窗内切换设置，避免独立浅色弹窗打断阅读。`--controls-ui` 核对深浅主题、未保存提示与取消，`--cards-ui` 验证返回保留讲解及滚动，主动保存模型仍清除旧上下文。隔离桌面没有 WGC 帧时按[复现检查](windows/README.md#复现检查)直接渲染 WPF 客户区。共享场景在暂停精读时保留整行，跟看时第一句进入历史、第二句为当前句；不要为截图跳过分句或把 WPF 激活当作系统前台焦点。
- **Windows · 就绪条点击** 仅拦截 `WM_MOUSEACTIVATE` 和 WPF 键盘焦点请求仍可能在 `PreviewMouseDown` 前丢失视频前台。就绪条 HWND 还需 `WS_EX_NOACTIVATE`；点击时和热键一样重新查前台，不缓存历史窗口。`--watch-ui` 检查首次显示与重显后的窗口样式，但路由点击不经过鼠标按下阶段。交互桌面用独立 `--source` 样例窗口，分别点击精读、跟看并与热键对照，核对按下、抬起、解析目标时的前台句柄与 WGC 字幕。
- **Windows · 分发** 0.7.1 起默认用 PP-OCRv6 Tiny 检测、Small 识别，保留手动切回系统 OCR。用 `--ocr` 和 `--ocr-eval` 对照完整帧及滚动历史，`--learning` 检查缩写误读的历史身份、重点归属与实际提取次数。解压后还要核对包内推理库、VC++ 依赖、取帧和热键。缺少包内 ONNX Runtime 时不能搜索系统同名 DLL，版本不匹配曾使进程退出。参见 [Windows 打包说明](windows/packaging/README.md)。

- **Windows · 独立安装向导** 每次交互安装默认简体中文，可选 English。用当前版本 ZIP、同名校验和构建时记录的独立摘要生成向导；旧版固定摘要仅用于商店归档。升级保留原 AppId 和安装位置，卸载不删除独立数据目录。隔离检查应同时重定向新旧 AppId、安装路径和快捷方式，比较升级及卸载前后的测试数据摘要，不启动日用客户端。

## 墨墨账户授权

macOS 和 Windows 共用[官网回调页](docs/oauth/maimemo/index.html)，注册路径为 https://whatsfish.github.io/LineLens/oauth/maimemo/ （含末尾斜杠）。页面清理地址栏后，由用户点击返回 studio.linelens:/oauth/maimemo，传递 state 和 code 或错误。客户端须校验待处理的一次性 state、用 PKCE S256 兑换授权码。申请 offline_access 时按墨墨后台提示加 prompt=consent。分别验证取消、重复回调、重启和跨有效期刷新。macOS 0.7.1 和 Windows 0.7.0 仍走个人令牌，网页登录需客户端另行接入。

## 从哪里继续读代码

| 领域 | macOS | Windows |
| --- | --- | --- |
| 捕获与识别 | [Engine.swift](Engine.swift) | [WindowCapture.cs](windows/LineLens/WindowCapture.cs)、[Subtitles.cs](windows/LineLens/Subtitles.cs)、[SystemOcr.cs](windows/LineLens/SystemOcr.cs) |
| 跟看与学习提取 | [Follow.swift](Follow.swift) | [CaptionStream.cs](windows/LineLens/CaptionStream.cs)、[FollowSession.cs](windows/LineLens/FollowSession.cs)、[LearningSession.cs](windows/LineLens/LearningSession.cs) |
| 精读、请求与展示 | [App.swift](App.swift)、[Study.swift](Study.swift)、[Service.swift](Service.swift) | [Tutor.cs](windows/LineLens/Tutor.cs)、[MainWindow.Reading.cs](windows/LineLens/MainWindow.Reading.cs)、[ReadingWindow.xaml](windows/LineLens/ReadingWindow.xaml) |
| 验证 | [Checks.swift](Tests/Checks.swift) | [Checks](windows/Checks/Program.cs) |

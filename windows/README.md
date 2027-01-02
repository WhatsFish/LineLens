# LineLens for Windows · 台词精读与本地跟看

**Windows 11 22H2 或更高版本 · x64** · [下载 0.10.0 安装向导](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64-unsigned-setup.exe) · [安装包 SHA-256](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64-unsigned-setup.exe.sha256) · [备用 ZIP](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64.zip) · [ZIP SHA-256](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64.zip.sha256) · [发布说明](https://github.com/WhatsFish/LineLens/releases/tag/stable-0.10.0)

从系统托盘退出旧版，运行安装向导（默认简体中文，可选 English），完成后从开始菜单打开。使用备用 ZIP 时选择「全部解压」，保留整个文件夹，双击 app 目录下的 LineLens.exe。预览版未签名，系统或组织策略可能阻止运行。设置和单词本保存在用户目录。

**应用内更新（0.8.5 起）**：独立预览版启动时向 GitHub 检查联合正式版和 Windows 预发布补丁，只在主页「设置」处提示「有更新」。可在设置中关闭自动检查，或点「检查更新」查看版本说明。先保存设置、结束学习并关闭单词本，再点「下载并退出升级」。校验通过并启动安装向导后才会退出；请按 Windows 安全提示操作。设置和单词本留在用户目录。原 ZIP 目录不会被替换，安装后请从新快捷方式启动。若尚无配套安装程序和校验文件，可查看官方发布页，退出旧版后将新版 ZIP 解压至新目录。0.8.0 ZIP 需手动更新。商店版仅通过 Microsoft Store 更新。

ZIP 自带 .NET 10 和 OCR 模型。内置识别需要 Microsoft Visual C++ x64 14.44 或更高版本。缺少时请[从微软下载并安装运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。停止跟看后，也可在「本地取句」勾选「使用系统 OCR（本次运行）」，精读和跟看一起切换。取消勾选或重启恢复内置识别。

**入门体验（0.10.0）**：点「开始设置」依次选择 AI 或本地、可选连接墨墨、检查视频取句，最后查看已注册的快捷键或粘贴方法。也可「稍后设置」。退出后重开会回到上次的步骤，不恢复未保存的输入。已配置或选择本地的用户升级不必重走，可从主页底部或托盘菜单重看。切换到「学习方式 → 本地查词」保留已保存的模型和授权。

引导内的「验证并连接」只发送 [固定台词](../design/lesson.json) `I was about to turn down the job, but the perks won me over.`，不附加前文，不发送主页草稿。服务流式返回时先显示首译，成功后展示本次讲解。每次手动重试都可能消耗额度。普通设置里的测试例句不变。

**本地查词（0.10.0）**：没有模型时粘贴英文后点「查看台词」，或从视频快捷键、跟看历史打开台词。点词查[随包词典](../shared/ECDICT-LICENSE.txt)，可听本机发音，单词和匹配的短语分别收藏到真实单词本，沿用墨墨同步偏好。点「试一句」查 *turn* 和 *turn down*，再点「看 AI 语境释义」对比离线讲解；只有演示里的收藏是临时的。例句译文为预置内容，普通台词不在本机整句翻译。自动提取仍需授权模型。

1. **只试本机识别**：点「本地取句」→「打开示例」，再点「本地取句」→「识别字幕」，应读出 **We decided to call it a day.**。也可用「本地取句」→「选择视频窗口」选定播放器或浏览器。即使已配置模型，「识别字幕」也不会发送文字。
2. **启用精读**：点模型名、「连接模型」或页头「设置」即可配置服务。选择或手填模型后，核对接收方并[授权发送文字](#模型与隐私)。首次点「验证并保存」会发送固定英文例句。粘贴或修正英文台词，也可点「试一句」填入示例；点「精读整句」才会提交。
3. **从视频取句**：让视频窗口位于前台，暂停在英文字幕处，按主页「看视频时」显示的精读键（默认 **Alt+1**）。模型就绪后，热键会自动发送本次识别出的原句；**正在跟看同一窗口时，会使用拼合后的当前句和最多 8 句前文**。没有模型时可在本机查词。热键不会捕获 LineLens 自己的窗口，内置示例请用第 1 步。
4. **切换重点**：先看译文，再选词汇、短语、搭配或句式。最多四项，只有一项时直接显示讲解。首次只详解第一项，其他重点点开再加载。例如「试一句」里的 *lukewarm* 是温度，*a few ounces of* 是数量，*I am asking you to* 是请求。实际重点随模型和上下文而变化。
5. **点词与指定查词**：精读后，在原句或短语、搭配、句式标题中点单词，或用 Tab 聚焦该行、左右键选词、Enter 确认。按原句位置区分重复的词，也能查 *of* 等虚词。拖选文字只用于复制。主页「指定查词」和浮窗「…」→「指定查词」仍按首次出现去重、略过常见虚词。打开菜单不发送。使用已授权模型时，首次查词会发送原句、词位、相关表达和已有前文。点「返回短语」等恢复原卡和分页，不重复发送；点原句右侧的笔可重新编辑。
6. **复制笔记**：讲解完成后，点「复制笔记」复制原句、可用的译文和所选卡片的全部分区，不混入其他重点。也可选中译文、词头或正文后用 **Ctrl+C** 单独复制。
7. **取消或重试**：点主页「取消」或精读浮窗的圆形停止按钮停止等待。点「重试」或「重试精读」重新提交刚才失败或取消的操作。按 **Esc** 先收起打开的菜单；菜单关闭时，Esc 会取消等待、关闭精读浮窗并尝试返回视频。

视频热键和跟看点读都会打开独立的随看精读卡。拖动边缘或空白处可移动，翻译或词义出现时按内容展开。点「…」→「查看原句与完整精读」回到主页，不会重复提交。词汇按实际内容显示「释义与用法」「词形与词源」「辨析与例句」；其他表达侧重结构、变体和例句。用 Tab 和 Enter 选重点或分页，长内容可用滚轮或 Page Up / Page Down。主页整页滚动，浮窗优先固定原句、译文和选项，空间很小时整张卡片在操作栏之间滚动。

精读和单词本详情中的扬声器使用 Windows 本机英语语音。单词分别提供英、美入口，短语和搭配用美式语音朗读。未安装相应语音时该按钮不可用。词条和所属表达的星标可分别收藏或取消。

同句中切换分页、回到已完成的重点、重复查同一个词都直接复用内存结果。首项缺少详解，或短语、搭配缺少本句用法、关键结构或例句时，会保留译文和选项，针对首项补问一次。仍不完整时由你决定是否重试。编辑台词、重新取句、换来源、开始新一轮跟看或保存模型设置会清除讲解缓存。从浮窗「前文」或主页「回看前文」选定另一句，或点「上一句」，会发起新的精读请求。切换重点和查词沿用点读时的前文快照，之后的字幕不会加入。

**设置**：在「模型与连接」中测试精读、保存模型设置或清除配置。授权旁可展开「发送详情与撤回」。主页显示「有更新」时，点击可直接查看「关于与更新」。

**0.9.0 起**：设置在主窗口内打开，跟随系统深浅色。右上角提示验证、检查更新或下载状态。点「返回精读」或按 Esc 可回到原来的阅读位置；模型更改尚未保存时可继续编辑或放弃，不会自动保存。离开设置会取消进行中的模型测试和升级下载，不撤销已应用的快捷键、墨墨同步或自动更新偏好。0.8.5 仍在单独窗口中点「取消」返回。

「关于与更新」显示当前构建标识。展开底部「性能诊断」可查看仅在内存保留的最近十次操作的类型、接口、结果状态和阶段耗时，不记录原句、选词、回答、地址或密钥。诊断区分发出请求、响应头（流式或整包）、首段推理、首段正文和完整响应，不展示推理内容。首译、首个重点、首段详解按解析出可用内容的时间记录；一次性返回时可能同时出现。截图精读包含取帧和 OCR，文本精读、切换和查词从发起该操作算起，均不等待屏幕绘制。缓存复用单独标注。

## 单词本与墨墨

在精读、指定查词或跟看小结中点 ☆ 收藏。流式讲解尚未结束时先保存已有内容，完成后只补齐同一词位的收藏，不另调模型。单词本尽量保留词典形式，如 *looked up to* 收为 *look up to*，英文原句不改动。同一句里的两个 *cold* 可以分别收藏、记笔记和取消；旧收藏对应首次出现。墨墨仍按词形去重。点 ★ 可取消收藏；已有个人笔记时会先询问。

Windows 的 JSON 备份会保留重复单词的位置。Mac 0.7.5 及未区分词位的旧版按同一句中的同一表达去重，导入时可能只保留其中一项，请保留原备份。

主页点「单词本」可离线搜索、按类型筛选、点行查看和编辑。点「选择」后逐项勾选或全选，再批量删除。右上角「…」可将筛选结果（选择模式下为所选条目）导出为 Anki 制表符文本或 CSV。JSON 始终备份整个单词本，合并时保留已有条目。单词本保存在 `%LOCALAPPDATA%\LineLens\Notebook.sqlite`，备份含台词和个人笔记，请妥善保管。不要把数据库文件本身当作跨端备份。

**图文收藏（0.10.0）**：「设置 → 收藏时保存台词画面」默认开启。收藏时复用识别该句的画面，不重新截取当前窗口。跟看只暂存最近 120 条；浏览器按字幕位置估算视频范围，可能包含网页内容。手输、无可用画面或缓存过期时仍可收藏文字。关闭立即清空暂存，不删除已有画面。单词本详情可单独「移除画面」。图片与来源仅留在本机，不发送给模型或墨墨，不进入 Anki、CSV 或 JSON 文字备份。

**播放器画面（0.10.0 后源码）**：新收藏在保存图片前，尽量裁去标题、播放列表、控制栏和黑边，保留原比例与画内字幕。自定义皮肤、浮动控件或暗场可能影响边界判断，无法可靠分离侧栏时可能只保留文字。不会重新处理旧收藏。浏览器仍按原规则估算。

**墨墨背单词 · Beta（0.10.0）**：在单词本底部或设置中按「获取个人令牌」前往官方页面，粘贴后点「验证并连接」。请在墨墨 App 开启自动同步。LineLens 新连接默认勾选自动同步，可在验证前关闭；0.9.0 已连接用户沿用原选择。「立即同步」先核对再补交，「…」中的「仅核对全部收藏的同步记录」只查询。自动模式处理已有及新收藏，网络中断时稍后重试。只按表达去重同步词汇、短语和搭配，不传原句、译文、讲解、笔记、句式或语境。取消本地收藏不动远端。

个人令牌用当前 Windows 用户的 DPAPI 加密，存放在 `%LOCALAPPDATA%\LineLens\maimemo.dat`，自动偏好单独加密保存在同目录的 `maimemo.dat.auto`，均不写入备份。点「…」可更新同一账号的令牌，或确认断开后换账号。断开清除本机令牌、偏好与同步标记，不删除收藏和远端计划。

墨墨先查询原表达，未命中才尝试有限的等义写法，例如 `defer to them` → `defer to`。同一远端 ID 只添加一次。本地保留原表达、原句和笔记，变体命中时显示实际写法。「立即同步」可重试未匹配项。顶部和底栏「已收藏」均统计全部收藏；「墨墨已确认」按全库可同步表达去重。

**恢复同步**：Windows 无法读取凭据时，自动模式启动后 3 秒静默重试一次，回到前台或重新打开自动同步时复查。打开设置或墨墨弹窗也会复查；仍暂停时，可在原处或单词本底部点「重试读取」，没有待同步词条也能恢复。手动模式恢复后仍需点「立即同步」。授权失效时改为更新令牌，保留自动同步偏好和已确认记录。

## 就绪条与系统托盘

**视频取句（0.10.0 后源码）**：打开设置会在后台检查 Windows 窗口取帧支持和所选 OCR 的加载状态。只有检测失败时，快捷键上方才显示原因和「重新检测」，恢复后自动收起。组件可用不代表每个视频都能取帧；常规排障提示在「性能诊断」末尾。已发布的 0.10.0 仍显示「视频取句」和「取句排查」。

**系统托盘（0.10.0）**：「在系统托盘显示 LineLens 图标」在墨墨下方独立设置。关闭常驻后，隐藏主窗口、最小化、跟看或遮挡字幕时仍会临时显示。

**Alt+1** 精读、**Alt+2** 开始或停止跟看。这两个默认键任一被占用时，整组尝试 **Ctrl+1**、**Ctrl+2**。另有 **Alt+3** 遮中文，冲突时单独尝试 **Ctrl+3**，不改变原有双键。以主页和就绪条实际显示为准。无法注册时点「不可用 · 改键」，也可手动选窗。已有自定义键继续沿用。在「设置 → 视频快捷键」选修饰键和字母或数字，点「应用」立即保存；改键冲突时保留旧键。

**遮中文（实验功能，0.9.0 起）**：在前台视频按遮挡键或点就绪条「遮中文」，再按关闭。也可从主页或托盘选窗。浮窗按钮悬停时显示边框，按下文字变青，开关开启时保持薄荷绿。单独开启只在本机处理，不记历史、不调用模型。跟看中按键会锁定跟看窗口，共用取帧；停止跟看后独立遮挡继续。仅在跟看底栏开启的临时遮挡随跟看结束。切换来源、关闭视频、捕获被拒或关闭主窗口都会清除遮挡。

默认自动识别同帧中英文行，识别到纯英文时清除遮罩。进入就绪条可提前加载内置 OCR，不会因此取帧。自动模式仍需等待识别；要避免换句时短暂露字，点就绪条「遮中文」旁的箭头、主页、托盘或跟看底栏，选「框选固定区域…」。在原视频上拖动，留出最长中文行的宽度，避开英文。松开立即盖上不透明底，取一次画面生成静态马赛克。独立固定后不再持续取帧或识别；跟看仍正常读英文。选区按窗口比例移动、缩放，隐藏或最小化后随原窗恢复；字幕换位时请重新框选。Esc 或右键取消重选，保留原状态。同窗再次用遮挡键可恢复选区。系统 OCR 缺少简中包时也可用固定区域；停止跟看和遮挡后可切换 OCR。

**独占全屏可能看不到遮罩**。自动和固定模式都使用独立窗口，播放器独占输出时，即使按钮已高亮，也不能保证盖住中文字幕。请切换到窗口或无边框全屏，并让视频回到前台。固定遮罩会避开盖住选区的其他窗口。[实机对照与限制](../design/FEATURE_PARITY.md#windows-090-实机补验)

最小化后拖动就绪条左侧圆点可移动，点「就绪」恢复原窗口（包括最小化的单词本），点 × 左侧的展开箭头直接回精读主页。最小化设置页时，点「设置」可恢复草稿，展开箭头按「返回精读」处理。视频在前台时可直接点「精读」或「跟看」，与快捷键一样只取当前前台窗口。就绪条可见但没有可用目标时，在条旁提示，不弹出主页，也不沿用上次的视频。精读、跟看、历史或小结打开时隐藏就绪条；从历史点读后按 Esc 只留下跟看面板。就绪条上的 × 仅隐藏它，快捷键仍可用，下次手动最小化时再显示。

启动后，LineLens 图标位于 Windows 通知区域（可能在「显示隐藏的图标」中）。点主窗口的 **×** 会把界面收进托盘，保留编辑中的台词和已完成的讲解，取消等待中的精读并停止跟看，不会在后台继续截取画面。已注册的快捷键仍可用。

单击或双击图标，或右键选择「打开 LineLens」即可恢复。要彻底退出，请右键选择「退出 LineLens」。如果未能注册托盘图标，主窗口的 × 会正常退出，以免程序隐藏后无法找回。跟看窗口的 × 只关闭跟看界面。不会设置开机启动。

## 跟看视频

每次点「跟看视频」都会列出当前可选窗口，包括已打开的内置示例。上次选择仍有效时会有标记。可先在菜单顶部切换「AI 提取」。选定窗口后才开始新一轮，取消选窗不会更换来源或清空历史。也可以在前台视频窗口按 **Alt+2**（默认）直接跟看。主窗口会最小化，浮窗在本地持续识别同一窗口。快捷键选中的窗口也会用于后续手动识别，已手动编辑的台词会保留。切换应用不会切换来源。原窗口隐藏、最小化或标题改变时暂停，恢复后继续；窗口关闭时停止。

跟看浮窗置顶，拖动顶部可移动。历史默认展开，按「历史」收起或展开。当前句单独显示，换句后才加入历史，新句在上。向下翻看旧句时列表保持原位，滚回顶部即可看到新句。悬停字幕会高亮，点当前句或任意历史行即可精读。**从跟看浮窗点读时会附带该句之前最多 8 句台词**，对这句继续查词也使用同一段前文，绝不包含后来的句子。修改原句、重新取句或更换来源后不再带前文。

滚动长句在浮窗中优先显示最新的三行，悬停可看完整原句，点读也使用完整原句。换句才会滑动，续句和高亮更新不会重播动画。关闭 Windows 的动画效果后，字幕和精读卡会直接切换。

点主页「跟看中」可回到浮窗。再按跟看快捷键或点浮窗「停止」结束。关闭跟看浮窗也会停止跟看，不影响独立开启的遮挡。停止后，主页有字幕时显示「历史」，用过 AI 学习提取时改为「学习小结」。字幕历史和小结只保存在内存，开始新一轮或退出应用时清空，已收藏的条目仍保留。

## AI 学习提取与学习小结

**未保存过选择时，AI 提取偏好默认开启。** 在授权前禁用选窗菜单的提取开关。跟看页头在没有模型或候选时不可用；有未授权的接收方时点击只显示授权提示，明确允许后才从当前句开始提取。两处共用一个偏好，手动开关后，下一轮、重启、快捷键和就绪条都会沿用。只想本地识别时，在选窗菜单中取消勾选，再选择视频窗口。

主动开始跟看时模型已就绪（含发送文字授权），才会按偏好把本轮的当前句、新句和修正交给所选服务。中途开启从当前句开始，不补发历史。关闭开关立即停止提取，本地跟看继续。没有模型时本轮只做本地识别。后台发现模型或保存设置不会中途开始或恢复提取，需要手动开启或重新开始跟看。

开启时如果没有字幕，之后只读到旧句的片段，历史仍可能显示较完整的旧句，但不会因此发送旧句。只有再次读到整句或识别出修正后的新内容，才会将这条记录加入提取队列。

连续滚动的字幕会根据相邻画面的重叠、标点、说话人标记和时间间隔拼合。相邻长句只有常见缩写的撇号在空格和竖笔之间误读时，保留较清晰的原句，不重复加入历史或提取。真实重复对白、换人和数字变化仍会保留。授权前的旧句若只在新画面中露出结尾，即使接上了新内容也不会自动发送拼合结果。手动点读和精读热键是独立操作，会按上面的规则发送所选句及前文。

空闲时立即发送。有提取正在进行时，新字幕排队；下一次先发最新一句，再带最多三条最早等待的字幕，不并发提取。下划线是本地或流式预标，并非最终结论。确认后的词汇、短语和句式分别用薄荷绿、青蓝和橙色粗体标出。空结果、出错和取消都会清除对应的预标。点「重点」查看结果；正常点「停止」或再按快捷键会整理剩余字幕。原窗口暂时不可用时暂停提取。

**临时限流恢复**：同一服务及密钥下，下一批提取等精读和查词完成。HTTP 429 优先遵守 `Retry-After`，65 秒内倒计时可取消。无明确等待时间时精读或查词等 2 秒补试一次，跟看依次等 3、9、27 秒，最多补试三次。明确余额或当日额度不足、已输出后中断、其他错误不会自动重发。Kimi 国内预设串行请求；临时限流后 5 分钟内按滚动 60 秒最多 3 次调度，已有 2 次时后台等待，为手动操作留一次。停止后整理也遵守此规则。

模型返回的表达如果无法在原句中定位，会清除预标并跳过，不重复请求。原句仍在历史中，其他有效重点和后续字幕照常处理。网络、授权、限流或响应格式错误才会暂停提取并显示待处理句数，悬停可看原因。点「重试」先重新提交仍有效的失败批次，再处理排队的字幕。只有标点、连字符等变化时不会自动重复提交，仍能匹配原句的重点会保留。

停止跟看后，整理中或等待重试时不显示「收起」。点「取消提取」会丢弃未完成的批次并保留已有重点。浮窗会区分主动取消和来源中断；正常完成不显示取消提示。提取完成或取消后，可以点「收起」关闭浮窗。

点「学习小结」可查看按词汇、短语和句式分类的重点、释义和原句。每批最多 4 项，每句最多 2 项；只保留能在对应字幕中找到的表达，跨批次去重。点任意卡片可以精读原句（这会另发精读请求和最多 8 句前文），点「历史」返回字幕列表。停止后点「复制小结」复制分组笔记，开始下一次跟看前请保存想保留的内容。

关闭开关或浮窗、将主窗口收进托盘、保存模型设置或退出时会取消尚未完成的提取，不会自动发送剩余队列。切换服务后需手动重新开启，已提取的小结仍可在本次历史中查看。

## 模型与隐私

**Windows 0.8.0 和商店送审版 1.7.2.0**：本地识别无需授权。旧配置、自动发现 Magpie 和「AI 提取」偏好都不代表同意发送文字。在「设置」核对服务、地址和模型，勾选「允许向上方服务和所选模型发送文字」并保存后，才能使用 AI。更换服务、地址、协议、模型或密钥需重新勾选。本机服务也可能转发内容。取消勾选并保存即可撤回，待发提取会取消，已发内容无法收回。设置中可查看[隐私政策](https://whatsfish.github.io/LineLens/privacy/)或[反馈生成式 AI 的不当内容](https://github.com/WhatsFish/LineLens/issues)。讨论区公开，请勿附上私人内容、截图或密钥。

**GitHub 0.7.1 安装包和 ZIP** 不含上述授权开关。只想本地跟看时，请在选窗前关闭「AI 提取」。0.8.0 新增的共享模型预设也不在这两个包或已送审的 1.7.2.0 中。

**原地授权**：不用提前进入设置。已选择模型或未配置且只发现一个本机服务时，在精读浮窗或主页核对模型、地址及发送范围，点「允许并继续」记住授权，直接精读已取到的原句或继续刚才的查词。不重新截图，不另发验证句。点「暂不允许」或 Esc 不发送。设置中当前连接置顶，可直接「允许发送文字」或「撤回授权」，不提交台词。精读和设置授权都不会中途开启跟看提取；在跟看中点「AI 提取」并明确「允许并开启提取」，才从确认时的当前句开始。

**连接编辑器**：勾选后点「验证并保存」，只用固定例句 `I like lukewarm coffee.` 检查译文、对应原句的重点和讲解。点「测试精读」只测试不保存，通过后同一草稿直接保存。未授权时可保存配置但不发例句。测试、精读、补问、切换、查词、学习提取及重试可能按服务商规则计费。取消操作不能撤回已经发出的请求。

**Magpie**：0.8.5 未保存配置时，启动仅匿名请求 `http://127.0.0.1:3425/v1/models`。优先推荐 `copilot/gpt-4.1`，若未列出则从返回列表中排除常见非文本模型，优先其他 `copilot/gpt-` 模型。离线时仍可识别。Magpie 只允许回环地址，默认使用流式 Responses，兼容 JSON 回答，也可选 Chat Completions。

[共享预设](../shared/models.json)（Beta）：OpenAI 用 Responses；DeepSeek、通义千问（百炼北京）、Kimi（国内）、小米 MiMo、Ollama 和 LM Studio 用 Chat Completions。Magpie 和自定义服务可切换协议；填基础地址（例如 `http://127.0.0.1:8080/v1`），不要附带 `/responses` 或 `/chat/completions`。仅本机地址允许 HTTP；远程地址须用 HTTPS。兼容服务若不需要鉴权，密钥可留空。手动刷新列表使用当前地址和输入的密钥，不发送台词。服务没有列表接口时直接手填模型 ID。请求不跟随重定向。

两种协议默认请求流式输出，整包 JSON 直接读取，不为切换格式重发。Magpie 或自定义网关不接受流式请求时可关闭「流式输出」。Kimi 国内 `kimi-k3.2-flash` 和 Magpie Responses `copilot/gpt-6.1-terra` 提供「快速精读与查词」，默认低推理强度，关闭后不指定强度。

**DeepSeek（0.8.5 起）**：官方预设的 `deepseek-flash`、`deepseek-v4-pro` 和两个 Flash 旧名在精读、切换重点、查词和首项补问时关闭默认思考，继续流式接收正文。跟看后台提取、自定义网关和明确的推理模型不变。诊断中「首段推理」不是译文；判断等待时间请看「首段正文」和「首译」。

**0.9.0 起**：「模型与连接」可分别保存预设和多个不同基础地址的自定义接口。点行切换，当前项的图标带勾。点右侧调节图标可测试、撤回或移除该连接；要保留原地址，请用「添加服务」。更换服务或编辑地址会清空密钥输入框。编辑器首次验证后，空主页复用验证例句，已有输入不会被替换或自动提交。切换会取消旧精读、清空待提取队列和前文快照；需要时手动重新开启提取。移除当前连接不会改用另一项。

**本机自动发现**：首次欢迎和跳过连接后的启动不探测，点「连接 AI 模型」直接打开服务列表。已有配置启动和打开列表时，只匿名并行查询 Magpie、Ollama、LM Studio 的 `127.0.0.1` 预设端口 3425、11434、1234 的 `/v1/models`，每项限时 2 秒，不使用代理、重定向、密钥、台词或磁盘缓存。停在列表时每轮结束 5 秒后重检，也可点刷新。能匿名列出文本模型的服务直接出现，点行核对模型、授权并验证，无需手动添加。检测不会切换当前服务、代你授权或发起推理。服务需要认证时用「添加服务」输入密钥；已出现在列表的可展开「高级设置」。云端及自定义地址只在主动操作时访问。可通过「创建密钥」进入服务商网站，Kimi 使用 `api.moonshot.cn`。

配置和密钥由 Windows DPAPI 按当前用户加密，写入 `%LOCALAPPDATA%\LineLens\model.dat`。0.8.5 仍只保存一组；新版读取旧配置时不改写，首次保存或切换时整体替换，旧版不能读取新格式。模型就绪后，主动精读或查词会把原句、选词、提示和模型 ID 发给所选服务；从跟看点读或在同一跟看窗口按精读热键时还会附带前文。不会发送窗口标题、时间或截图。若想先确认 OCR 文字，请先用「识别字幕」。

## 工作范围

- 打开下拉框才列出窗口标题和句柄，不抓取缩略图。每次用 Windows Graphics Capture 截取所选窗口或按热键时的前台窗口的一帧，不回退到桌面。画面只在内存中处理。切换标签、标题改变或窗口最小化后，请还原并重新选择。
- 普通播放器读取窗口底部 39%，寻找居中的一至两行英文。浏览器（Chrome、Edge、Firefox、Brave、Opera、Vivaldi）改读下方 80%，同时考虑居中播放和左侧播放、右侧推荐的布局；根据窗口标题、文字位置和常见控件名排除页面干扰，不读取网页 DOM。
- 内置识别用 PP-OCRv6 Tiny 找到文字位置，合并同一行的碎片、为标点留边，再用 PP-OCRv6 Small 识别并筛选英文。两步都在本机 CPU 上运行，只在首次取帧时载入，后续复用。识别不到字幕时不会自动换引擎。内置 OCR 不改变精读和 AI 提取的发送规则。
- 手动切换的系统识别需要英语（美国）`en-US` OCR。普通播放器遇到描边字或首轮没有字幕时会提取亮字重读，并用原始像素验证暗色描边。装有 `zh-Hans-CN` 时，额外用中文 OCR 排除主要由汉字构成的重叠行。两种方案都可能忽略中英文混排的一行，窗口太小、非典型页面布局、低对比度、受保护内容都可能漏读或误读。空结果不等于确认受保护。
- GitHub 独立安装版和 ZIP 均未签名、没有 Windows 包身份。[微软仅正式支持具有包身份的桌面应用使用 Windows.Media.Ocr](https://learn.microsoft.com/uwp/api/windows.media.ocr)，因此**系统回退**不保证可用。这一限制不影响默认内置识别。

## 在另一台开发机上准备

Windows 开发会话请先读仓库根目录的 [AGENTS.md](../AGENTS.md) 和[项目记忆](../PROJECT_MEMORY.md)。Windows 端也可以直接在自己的 PR 中维护共享记忆，补充平台差异、实测案例和对另一端有帮助的经验。

**仅从源码运行时**需要 .NET 10 SDK。双击仓库中的 `windows\run.cmd` 启动，首次构建需要联网获取 NuGet 依赖及[锁定版本的模型](ocr/Models.props)。开发环境需 Windows 11 22H2 或更新版本、x64 和 VC++ x64 运行库，取窗测试还需要交互式桌面。只有系统方案需要英语（美国）OCR，建议同时安装简体中文 OCR。若没有 SDK，在 PowerShell 中按以下步骤将微软原版 SDK 安装到当前用户目录；不修改系统 PATH、执行策略或证书。

```powershell
$sdk = "$env:LOCALAPPDATA\LineLens\dotnet"
$zip = "$env:TEMP\LineLens-dotnet-sdk-10.0.405-win-x64.zip"
if ((Test-Path $sdk) -or (Test-Path $zip)) { throw 'SDK directory or download already exists' }
curl.exe --fail --location https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-win-x64.zip -o $zip
if ($LASTEXITCODE -ne 0) { throw 'Download failed' }
if ((Get-FileHash $zip -Algorithm SHA512).Hash -ne '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282') { throw 'SHA512 mismatch' }
New-Item -ItemType Directory -Path $sdk -ErrorAction Stop | Out-Null
tar.exe -xf $zip -C $sdk
if ($LASTEXITCODE -ne 0) { throw 'Extraction failed' }
Remove-Item -LiteralPath $zip
```

## 复现检查

跨端 UI 改动先打开[按版本索引的 Mac 参考图](../design/README.md)。给 --cards-ui 传空目录后，reference-home.png 和 study.png 使用共享样例。在[对齐表](../design/FEATURE_PARITY.md)记录实际构建、缩放、截图和保留差异。

`--cards-ui`、`--watch-ui`、`--notebook-ui` 默认用 Windows Graphics Capture 截取测试窗口。独立桌面无可捕获帧时，可以只在检查进程设置 `LINELENS_WPF_CAPTURE=1`，直接渲染 WPF 客户区，仍对自制字幕运行本地 OCR。此模式需要可创建窗口的桌面，不会自动隔离桌面；不验证 WGC、系统焦点或原生窗口装饰。`--controls-ui` 始终渲染测试控件。每项传不同的空目录。

`--watch-ui` 还用自制网页帧回放空白、快捷键精读、跟看提取和历史点读，系统双语回放需要英语和简中 OCR。`--ocr` 用内置识别检查 720p/360p 红底黄字、紧邻双语行及去字幕网页；`--ocr-eval system` 在同一组生成帧上输出系统识别与坐标结果。取句失败时点「粘贴台词」回主页检查文字，不会直接发给模型；也可返回视频，等字幕出现后再次按精读快捷键。

`--mask` 在可创建窗口的桌面使用自制双语帧和测试窗口；可追加空目录保存遮挡前后图。检查换行、长短、上下换位、纯英文与空帧、比例映射、固定快照计数、模拟前置、对话框避让、隐藏恢复、停机及迟到结果。`Credits` 用侧边校对和居中演员名的出现、重叠与消失检查对白配对，播放器和网页模式各 36 次（位图到返回）。常规性能路径预热后各 24 帧，从内存 BGRA 复制到文字或马赛克返回；另计换句到 HWND 更新和复制到原生遮罩提交，均不含 WGC 或显示器合成。`cores` 为进程 CPU 时间除以墙钟时间，`workingMiB` 为该轮结束时整个检查进程工作集。实机另用前台本地播放器和浏览器检查 Alt+3、拖选、点击穿透、全屏、多屏和缩放，不能将模拟帧耗时当作真实露字时间。

`--cards-ui` 的 `study-default-*`、`study-narrow-*` 和 `--watch-ui` 的 `pair-*` 在 WPF 视图树设置 96/144 DPI，重新布局并按目标 DPI 渲染，不修改系统缩放。双窗图使用窗口实际相对位置与浅灰、黑色模拟背景。`reference-reading` 和 `reference-lookup` 使用完整固定台词，跟看保留 Windows 按句号分句的行为。`--notebook-ui` 还检查停止后收藏和本机可用语音的内存合成，不播放声音。

在仓库根目录的 PowerShell 中依次运行。首次构建后，各项检查都可以离线运行，不需要账号、用户视频或 API Key。最后两项需要相应浏览器和可见的交互式桌面。

```powershell
$sdk = "$env:LOCALAPPDATA\LineLens\dotnet"
if (Test-Path "$sdk\dotnet.exe") {
    $env:DOTNET_ROOT = $sdk
    $env:PATH = "$sdk;$env:PATH"
}
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build .\windows\Checks -c Release
dotnet run --project .\windows\Checks -c Release --no-build
dotnet run --project .\windows\Checks -c Release --no-build -- --models
dotnet run --project .\windows\Checks -c Release --no-build -- --models-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --tour-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --ocr
dotnet run --project .\windows\Checks -c Release --no-build -- --live
dotnet run --project .\windows\Checks -c Release --no-build -- --video
dotnet run --project .\windows\Checks -c Release --no-build -- --magpie
dotnet run --project .\windows\Checks -c Release --no-build -- --words
dotnet run --project .\windows\Checks -c Release --no-build -- --cards
dotnet run --project .\windows\Checks -c Release --no-build -- --cards-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --notebook
dotnet run --project .\windows\Checks -c Release --no-build -- --notebook-scenes
dotnet run --project .\windows\Checks -c Release --no-build -- --notebook-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --maimemo
dotnet run --project .\windows\Checks -c Release --no-build -- --watch-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --controls-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --home-ready
dotnet run --project .\windows\Checks -c Release --no-build -- --follow
dotnet run --project .\windows\Checks -c Release --no-build -- --learning
dotnet run --project .\windows\Checks -c Release --no-build -- --learning-ui
dotnet run --project .\windows\Checks -c Release --no-build -- --learning-ui-local
dotnet run --project .\windows\Checks -c Release --no-build -- --density
dotnet run --project .\windows\Checks -c Release --no-build -- --tray
dotnet run --project .\windows\Checks -c Release --no-build -- --tray-local
dotnet run --project .\windows\Checks -c Release --no-build -- --study
dotnet run --project .\windows\Checks -c Release --no-build -- --browser chrome
dotnet run --project .\windows\Checks -c Release --no-build -- --browser edge
```

不带参数检查文本、精读解析与选题、布局、模拟快捷键注册与服务地址规则。`--live` 只捕获检查程序自己的窗口，覆盖单行、双行、中英上下两种排列、纯中文、空白、播放器控件、主界面示例和窗口改名/关闭；可追加一个不存在的 PNG 路径保存主界面截图。`--video` 用系统媒体组件把两张自制字幕图编码成 8 秒 720p H.264 MP4，在 WPF 播放中两次截帧，结束后清理临时素材。

`--controls-ui` exercises the WPF picker, header, standby bar, keyboard labels, manual buttons and preference persistence across restarts using synthetic captions, temporary stores and loopback services. No global keys are registered. `--learning-ui-local` runs the controlled WPF learning cases without the interactive capture/tray phase. `--learning` also tests eleven ungrounded replies followed by a valid caption: no stalled queue, replay or fabricated highlights. Authentication, throttling, server and malformed-response failures must remain retryable.

`--cards` sends nine synthetic requests per loopback protocol (Chat and streaming Responses) for the basic workflow, then checks bounded repair, cancellation and complete first answers separately. `StudyCard` parses complete lines; `StudyTopic` keeps original spans even when displaying a reusable label. `StudySession` holds one sentence snapshot, independent of live `LearningSession` extraction.

`--tour-ui` checks setup navigation and restart, anonymous discovery, canceled and streamed validation, local mode round-trips, locked/expired DPAPI credentials, video fallback and tray preference persistence.

`--tour-ui` checks the four embedded highlights, interrupted and reduced-motion playback, all words, isolated bookmarks, ECDICT lookups, local history and panel resizing/scrolling. It reopens the real test notebook and syncs both saved terms through simulated locked storage, 401 and replacement. Pass an existing empty directory to save WPF client renders (including simulated 150% DPI).

`--notebook` uses temporary Windows SQLite databases and a v1 interchange fixture. `--notebook-scenes` renders the illustrated list and detail in a hidden WPF source at 96/144 DPI and exercises 123 mixed entries; pass an empty output directory to save the synthetic scenes. `--notebook-ui` checks streamed stars, local editing, Markdown and cached card layout. `--maimemo` injects an HTTP handler; no account, real token or plan is used. `--watch-ui` injects a shortcut registrar and an owned video window to check conflicts, restart, standby, follow and Escape without global registration. Both UI modes accept an empty screenshot directory. `--home-ready` times a fresh test process through its first sample action after rendering, without model discovery or global shortcuts.

**模型接口离线验收**：`python .\scripts\model_catalog.py` 只检查随包目录。`--models` 使用回环 HTTP 服务，含一次完整 53 秒等待，检查双协议、取消、重试次数和 Kimi 调度。`--models-ui [已有空目录]` 使用临时 DPAPI 配置和模拟 HTTP，不注册热键；覆盖迁移写入失败、三路本机探测、同名自定义模型在途切换、首验复用及九类三入口。提供目录时按 96、120、144 DPI 渲染首次设置，并保存连接列表、编辑器和首验卡。「--magpie」也支持 `LINELENS_WPF_CAPTURE=1` 的自制样例离屏识别。详见[多模型验收表](../design/FEATURE_PARITY.md#多模型-api)。

用同一组[15 句固定输入](Checks/StudyEvaluation.cs)与人工编写的分段回答做回环测量，记录放在仓库外：

```powershell
$dir = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
foreach ($protocol in 'chat','responses') {
    $file = Join-Path $dir.FullName "$protocol.jsonl"
    dotnet run --project .\windows\Checks -c Release --no-build -- --study-fixture $protocol $file
    if ($LASTEXITCODE) { throw 'Fixture failed' }
    dotnet run --project .\windows\Checks -c Release --no-build -- --study-replay $file
}
```

**真实请求另行选择，可能计费**：`--study-eval <新文件.jsonl> <服务ID> <模型ID>` 只接受共享目录 ID 或 `magpie`，例如 `--study-eval "$env:TEMP\ollama-run.jsonl" ollama <已安装模型ID>`。仅云预设使用进程环境变量 `LINELENS_TEST_KEY`，每次确认所选服务与测试密钥对应，结束后清除。不要将密钥写入参数、仓库或聊天。省略两个 ID 延续原行为，检查本机 Magpie 列表并请求 `copilot/gpt-4.1`。每次串行 15 句，每句最多补问一次，另有最多 3 次切换；临时 429 每个前台请求最多再试一次。记录含回答，请留在本机。对不同模型使用不同新文件，分别 `--study-replay <已有文件.jsonl>` 离线对照。

回放分列原始候选、当时显示与当前解析的首选命中、严格词界覆盖、额外候选、原句定位、首次回答详解完整性。`shelved the proposal` 不严格匹配 `shelved`，不代表词义错误；仍须人工复核释义、首项归属和遗漏。`headers/firstText/completeResponse` 从首次成功生成的那次发出请求计时，整包没有独立首段。`translation/done` 从提交台词到首译及整句完成，含排队、补问，不含启动、取帧、OCR 或绘制。切换与缓存单列。模拟耗时不能代表真实模型。

`--cards-ui` needs an interactive desktop. It uses an owned WPF caption source, a temporary settings store, an in-memory copy sink and a loopback mock. Pass an existing empty directory for app-only screenshots. It checks the single home scroll region, selectable text, keyboard paging, invalidation, diagnostics and 24 fresh panel openings (eight per 0/35/125 ms chunk interval). The check observes the bottom edge for 300 ms after final layout and exercises long/short pages and a simulated small work area. The height budget is 78% of the inset work area or 760 DIP, whichever is smaller. Measure the header, overview, detail content and footer at the panel width, not the last scroll viewport. Mock timings are not model benchmarks.

The offline checks replay adjacent OCR readings in both orders, including damaged starts, split words, a missed frame, and distinct names, numbers and negations. The rolling fixtures cover repeated multi-sentence screens, temporary row loss, overlap, delayed punctuation, speaker markers, abbreviations and gaps. Corrections retain each row's identity and first timestamp. Without overlap, a lowercase start alone is not sufficient to join two adjacent readings. Two blank samples or a gap over two seconds allow an identical line to appear again. Severe OCR errors can still produce extra rows.

`--ocr` uses off-screen drawings, the bundled engine, a hidden menu and the real follow polling loop with synthetic input. No window capture, model service or system OCR is needed. `--live` also checks outlined bilingual captions on a bright background, a playlist, and an empty frame. For a local fixture, use `--image <path> "<expected text>"` for an exact match or `--image-prefix <path> "<expected opening>"` for a split-line regression. These checks compare text in memory and print only the outcome and lengths. Never commit private fixtures.

**Full-frame CPU comparison.** Opt in to the two alternate recognizers at build time. Create each synthetic set once in a fresh temporary directory and reuse the same PNG and decoded H.264 frames across engines. The evaluation command logs its synthetic text; do not point it at private material. The Windows media encoder and decoder are required. `system` uses the original optimized `SystemOcr` path; the other three share the v6 Tiny detector, line grouping, enhancement and selection. Only `small` is shipped.

```powershell
dotnet build .\windows\Checks -c Release -p:OcrEvaluation=true
$set = Join-Path $env:TEMP ([IO.Path]::GetRandomFileName())
foreach ($part in 'development','holdout') {
    foreach ($mode in 'create','system','tiny','en','small') {
        dotnet run --project .\windows\Checks -c Release --no-build -- --ocr-eval $mode $set $part
        if ($LASTEXITCODE) { throw "OCR evaluation failed: $mode" }
    }
}
```

Each mode measures the first decoded frame including initialization, then three warm passes from decoded pixels to selected text. Count each scene once per encoding, not once per pass. For character error rate divide total edit distance by total positive reference characters, keeping spaces, punctuation and case. Count nonempty negatives separately. An ID outside the OCR band checks decoded frame alignment. The 430 ms inter-poll delay, capture, rendering and model requests are not in these times.

`--magpie` uses a loopback mock to exercise discovery, model selection, credential isolation, cancellation, SSE, truncation and JSON fallback. Pass an existing empty directory for WPF captures of the empty home, input, streaming, result, error and minimum-width long-model states. Shortcut labels are simulated; no global keys are registered. `--discover` is separate: it fetches the real local Magpie catalog without generating content.

`--words` exercises the WPF sample, editing, contextual lookup menu, streamed and non-streamed mock responses, invalid entries, cancellation, copying, scrolling, and returning to the sample with Esc. It uses an in-memory copy target, not the system clipboard. Pass an existing empty directory to save app-only screenshots at the default and minimum window sizes. Run this check separately on an interactive desktop.

`--tray` registers a temporary notification icon and checks its presence through the Windows shell. It routes click and registered hotkey notifications directly to the test window, using Ctrl+Alt+Shift+F24 to avoid the user's shortcuts. `--tray-local` instead invokes the handler directly without registering any global shortcut. Both use a synthetic source and loopback mock, check cancellation and cleanup, and do not send keyboard input or edit user settings.

`--learning` covers grounded quotes, provisional and streaming hints, malformed versus empty replies, Chat and Responses, immediate dispatch, backlog ordering, retries, corrections and cancellation using loopback mocks. `--learning-ui` requires an interactive desktop. It exercises the actual follow UI and an owned sample window, including single-click activation on the current caption, immediate cancellation, blank frames, no replay on re-enable, live and historical highlights, history navigation, an in-memory copy target, isolated settings and tray shutdown. Pass an empty directory to save synthetic WPF client-area previews. Neither check calls an external model or changes the system clipboard.

`--density` renders the WPF panel using synthetic history and a loopback service. It measures the actual tab text at 376 and 356 DIP, including a stopped session with 17 points / 114 rows, an unmatched reply, a separate format failure, cancellation and a completed 125-point / 1,234-row session. Pass an existing empty directory for app-only PNGs.

`--follow` checks picker cancellation, stale sources, explicit switching, the built-in sample, minimum-size shortcut labels, edits, and scrolled history. It plays a generated muted MP4 with 16 segments at 1.2 seconds each: 13 intended lines, one partial, one blank and one control label. It pauses for five seconds, resumes at a different size, compares ordered captions, measures dispatcher and stop latency, and checks bounded context, cancellation and shutdown. It uses only its own windows and a loopback model mock. Run it by itself; an optional empty directory receives app-only screenshots. It invokes the shortcut handler directly and simulates registration results without global input. The no-argument checks also cover deduplication, changed numbers, delayed captures and rapid restarts without a desktop.

`--study` 请先退出运行中的 LineLens，单独运行检查，期间不要切换窗口或按键。检查使用独立测试窗口、临时 DPAPI 文件、随机测试值和只监听回环地址的本地模拟服务，不读取实际配置。它在确认测试窗口获得前台后模拟取句按键和 Esc；可追加一个不存在的 PNG 路径保存模拟精读结果。

`--study` covers foreground capture, OCR, study, Escape, conflict handling, settings encryption, cancellation, stale results, 401/429, redirects and malformed JSON. It requires at least one available shortcut pair. The normal offline checks use a simulated registrar for conflict and rollback coverage.

以下为旧版系统 OCR 的本机记录：Windows 11 x64（26200）、.NET SDK 10.0.405、英文和简中 OCR。一次 946 × 573 的播放窗口实测如下。耗时为单次截帧和 OCR（含筛选），不是内置 OCR 的成绩或性能承诺。

| 播放位置 | 识别结果 | 截帧 | OCR |
| --- | --- | ---: | ---: |
| 1.04 s | See you tomorrow. | 175 ms | 49 ms |
| 5.05 s | We decided to call it a day. | 62 ms | 33 ms |

### 浏览器左侧播放器

`--browser` 在新建的临时访客配置中打开本地 HTML，使用回环代理和阻止域名解析的启动参数。页面左侧播放器占视口宽度的 62%，下方是标题和订阅按钮，右侧是推荐栏。自制 MP4 前 4 秒有两行英文，后 4 秒没有字幕。测试根据已呈现的视频帧更新页面标题，只捕获进程 ID 和随机标题标记均匹配的测试窗口。结束后关闭该实例并清理临时目录。

本机 Chrome 159.0.8154.113 和 Edge 159.0.4402.78 均捕获到 1246 × 983 的窗口。改动前两者都漏掉双行，空白段均返回空；改动后都读出 `We decided to call it a day.`，空白段仍为空，未混入页面标题、订阅按钮或推荐文字。

只验证了上述本地页面和 WPF 播放器，未验证真实流媒体网站、其他浏览器、受保护视频、多显示器缩放、其他机器或 MSIX 安装。

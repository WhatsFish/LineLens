<p align="center"><img src="docs/assets/icon.png" width="96" alt="LineLens"></p>
<h1 align="center">LineLens · 台词精读</h1>
<p align="center">看英文视频时，暂停一下，弄懂刚才那句话。</p>
<p align="center">LineLens 在本机识别视频窗口里的英文字幕，结合台词讲解生词和习语。错过一句？从跟看历史里点回来。</p>
<p align="center"><a href="https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-arm64.dmg">下载 macOS 版</a> · <a href="https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64-unsigned-setup.exe">下载 Windows 安装向导</a> · <a href="https://whatsfish.github.io/LineLens/">官网</a> · <a href="https://github.com/WhatsFish/LineLens/issues/new/choose">反馈问题</a></p>

| 平台 | 当前进展 | 运行环境 |
| --- | --- | --- |
| **macOS** | [0.10.0 正式版](https://github.com/WhatsFish/LineLens/releases/tag/stable-0.10.0)，应用和 DMG 均已通过 Apple 公证 | Apple 芯片 · macOS 14+ |
| **Windows** | [0.10.0 未签名预览版、备用 ZIP 与校验文件](https://github.com/WhatsFish/LineLens/releases/tag/stable-0.10.0)，支持精读、跟看和[本地单词本](windows/README.md#单词本与墨墨) | Windows 11 22H2+ · x64 · 自带 .NET 10 和离线 OCR |

## 每个词都认识，整句却没看懂？

《风骚律师》里有句台词，明明在说字母，中文字幕却是“我会保证他们不漏掉一丝细节”。

> I’m gonna make sure they **dot their i’s and cross their t’s** —

暂停视频，按 `⌥1`（Mac）或 `Alt+1`（Windows），就能在视频旁看到这句习语的解释。下图为 macOS 版。

[![《风骚律师》播放画面和 LineLens 精读浮窗，左边是视频，右边是习语解释及例句](docs/assets/scene.jpg)](docs/assets/scene.jpg)

给 *i* 补上点、给 *t* 补上横，连最后一笔都要检查。这里的意思就是**逐项检查，把每个细节都处理妥当**。下次提醒朋友交申请前再核对一遍，就可以说 *Make sure you dot your i’s and cross your t’s.*

<details>
<summary>再看一个例子 · Let’s call it a day.</summary>

<img src="docs/assets/study.png" width="480" alt="精读示例：call it a day 的语境、含义和例句">

</details>

## 开始使用

### macOS 正式版

1. [下载 0.10.0 DMG](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-arm64.dmg)，打开后把 LineLens 拖到「应用程序」。也可以[从源码构建](#从源码构建)。
2. 点「开始设置」连接 AI、配置墨墨和开启屏幕录制，各项均可跳过。选择本地查词后，可在主页点「试一句」，再点 turn 听发音、收藏单词或短语。已有用户在「设置 → 学习方式」切换。内置 [ECDICT](shared/ECDICT-LICENSE.txt) 常用词与短语，macOS 15 起可按需下载系统语言包翻译整句。
3. 要从视频取句，请在「系统设置 → 隐私与安全性 → 屏幕与系统音频录制」中允许 LineLens 访问屏幕，按系统提示重新打开应用。

### Windows 预览版

1. 从托盘退出旧版，运行 [Windows x64 安装向导](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64-unsigned-setup.exe)（默认简体中文，可选 English）。也可将[备用 ZIP](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64.zip) 全部解压到新目录，双击 app 目录中的 LineLens.exe。预览版未签名，可能被系统或组织策略阻止。
2. 内置识别需要 VC++ x64 14.44 或更高版本。缺少时请[安装运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。详见 [Windows 指南](windows/README.md)。
3. 从「本地取句」打开示例，再从同一菜单点「识别字幕」，可在本地试读 *We decided to call it a day.*。这一步无需 API Key。想看讲解时，再打开「设置」配置服务。

### 连接模型

Mac 首次设置会展示模型对测试台词的解读。本地查词模式可从主页查看离线 AI 示例。Windows 首次设置也可跳过 AI，使用内置词典查词、听发音和收藏。已有用户可从 Mac 的「LineLens → 入门体验…」或 Windows 主页底部的「入门体验」进入。打开设置中的「学习方式」（Mac）或「模型与连接」（Windows），点服务行切换，点右侧图标编辑或测试。勾选表示正在使用。Mac 上的绿点表示模型列表中有当前模型。

macOS 和 Windows 从 0.8.0 起均提供模型预设（Beta），包括 DeepSeek、通义千问（百炼北京）、Kimi（国内）、小米 MiMo 和 OpenAI。选择服务并粘贴自己的 API Key，使用预填模型或手动选择账号可用的模型。Mac 首次设置时点「验证并连接」。Windows 可在精读时核对接收方并点「允许并继续」，也可在设置中授权或撤回。测试和使用可能消耗服务商额度。具体模型的可用性以账号权限和实际测试为准。

本机服务可选 Magpie、Ollama 或 LM Studio。先启动对应服务，后两者需要加载模型。自建网关、不同端口或套餐专属接口请选择「自定义」，填写 API 基础地址和协议。

Mac 默认请求流式输出，服务支持时会先显示译文或词义。若 Magpie 或自定义网关拒绝流式请求，在设置里关闭「流式输出」再试。Kimi K3.2 Flash 默认使用低推理强度，关闭「快速精读与查词」可恢复模型默认值。可在「性能诊断」查看实际响应方式和首段正文耗时。

## 看视频时怎么用

在播放器或浏览器里打开英文字幕，让视频窗口位于前台。以下为各平台默认操作。

| 想做什么 | macOS | Windows |
| --- | --- | --- |
| 暂停并精读当前台词 | `⌥1` | `Alt+1` |
| 只查一个生词，了解本句用法 | 点英文原句、短语、搭配或句式标题里的词，也可用「指定查词」 | 浮窗点「…」→「指定查词」，主页直接点「指定查词」 |
| 开始或停止跟看 | `⌥2` | `Alt+2` |
| 开关遮中文（实验） | `⌥3` 默认自动识别。从待用浮窗下拉菜单、菜单栏或跟看底栏框选固定区域 | `Alt+3` 默认自动识别。从就绪条下拉菜单、主页、托盘或跟看底栏框选固定区域 |
| 回看错过的台词 | 点跟看历史中的一句 | 展开「历史」，点选一句 |
| 返回视频 | `Esc` 收起精读，跟看时只留跟看面板，单独精读时恢复就绪浮窗 | `Esc`，选词菜单打开时先收起菜单 |

macOS 在「设置 → 视频快捷键」中点当前组合，选择修饰键和字母或数字后点「应用」。⌥ 是 Option。主窗口最小化后，点就绪浮窗右侧的双向斜箭头回到精读主页，点「就绪」恢复上次打开的页面。拖动左侧的圆点可调整位置。点 × 隐藏浮窗，快捷键仍然可用。

Windows 默认键有冲突时，整组改用 `Ctrl+1` 和 `Ctrl+2`，以主页或就绪条显示为准。也可在「设置 → 视频快捷键」改键。

两端都能在本地持续识别字幕，点历史中的一句可结合前文精读。选用模型时跟看默认开启「AI 提取」，可在选窗时或跟看中关闭，应用会记住选择。可在精读、查词或小结中点 ☆ 收藏，离线整理、导出，也可主动连接墨墨。参见 [Windows 指南](windows/README.md#单词本与墨墨)。

### macOS 单词本

在精读、指定查词或跟看小结中点星标，保存当前知识点。单词本保留英文原句，尽量将词汇和短语还原为词典形式，例如 *looked up to* 收藏为 *look up to*。同一表达在不同原句中可以分别记笔记。打开「单词本」可搜索、筛选、编辑和批量删除，也可导出 Anki 文本、CSV 或 JSON 备份。

**台词画面** 「收藏时保存台词画面」默认开启，可在设置中关闭。单词本可查看画面和窗口标题，详情页可单独移除画面。跟看暂存最近 120 条字幕的画面，过早的历史、手动输入或黑屏时保存文字。浏览器按字幕位置估算裁切，可能包含页面内容。图片和来源仅保存在本机，文字备份、导出和墨墨同步均不包含图片及来源。

**墨墨同步（Beta）** 在「单词本 → 连接墨墨」或设置中验证墨墨开放 API 个人令牌。请在墨墨 App 打开自动同步。启用 LineLens 的自动同步后，已有及新收藏的词汇、短语和搭配会按表达去重后加入学习计划。Mac 版先查询收藏的原表达，未命中时尝试常见词形和短语变体。单词本保留原表达，并显示墨墨实际匹配的写法。取消本地收藏不会删除墨墨学习记录。令牌存入 macOS 钥匙串，过期后仍可本地收藏。在 Mac 的「墨墨背单词 → …」中点「更新令牌」，粘贴同一账号的新令牌并选择「验证并更新」。已开启自动同步时会补同步待处理的词条。切换账号请先断开连接。

**听发音** 在精读、指定查词或单词本详情里，点英、美音标旁的喇叭听单词，点短语或搭配标题旁的喇叭听整段美式发音。再次点击可重播。读音由 Mac 本地语音合成，多音词可能与当前语境有差异。

### 在短语里点查单词（macOS）

在 *got cold feet* 里点 *feet*，可以同时看到原句、短语和单词用法。点 *cold* 换词，点「返回短语」回到原讲解。拖动选中文字可复制。标题中的占位词（如 *take someone for granted* 里的 *someone*）不可查，想查具体人名时可点英文原句。

### 切换精读重点

在主窗口点「试一句」→「精读整句」。以咖啡这句为例，先看译文，再点 *lukewarm* 学习词义，点 *a few ounces of* 看数量表达，或点 *I am asking you to* 看请求句式。实际重点随模型和上下文而变化。

词汇详情按内容分为「释义与用法」「词形与词源」「辨析与例句」。首次打开其他重点时按需加载，切回当前句已加载的重点可直接复用结果。「复制笔记」复制原句、可用的译文和当前卡片的全部分区，不包含其他重点。

## 常见问题

**支持哪些播放器？** LineLens 读取窗口中可见的英文字幕。本地播放器和网页视频都可以尝试。建议给视频单独开一个浏览器窗口。切换应用时仍会跟看原窗口，网页标题改变、窗口最小化或画面受保护时可能暂停或漏句。遇到识别错误，可以修正原句再分析。

**什么会发送给模型？** 截图和 OCR 在本机处理。两端本地查词使用随应用提供的词典。使用 AI 精读和查词时会把原句、所选单词及可用的前文（最多八句）发给所选模型。开启 AI 提取并开始跟看后，会将当前及后续字幕文字交给已连接的模型，停止时处理剩余内容。跟看历史只保存在内存里，开始下一次跟看或退出前请保存想保留的内容。

**密钥放在哪里？** macOS 使用钥匙串，可在「设置 → 性能诊断」查看最近十次精读或查词的耗时。Windows 使用当前用户的 DPAPI 加密保存含密钥的配置，详见 [Windows 模型与隐私](windows/README.md#模型与隐私)。

**如何更新？** macOS 可在应用菜单中点「检查更新…」，也可从 [Releases](https://github.com/WhatsFish/LineLens/releases) 下载。从 0.5.2 起，Mac 版支持通过 [Sparkle](https://sparkle-project.org/) 检查正式更新，安装前会请求确认。0.5.1 需手动升级。Windows 0.8.0 ZIP 需手动更新；0.8.5 起独立预览版可在「设置」检查联合版和 Windows 预发布补丁，确认升级后才下载安装程序。

## 从源码构建

```bash
git clone https://github.com/WhatsFish/LineLens.git
cd LineLens
```

**macOS** · 安装 Xcode 并完成首次启动后，在仓库根目录运行以下命令。

```bash
bash build.sh
open ../LineLens.app
```

首次构建会下载并校验 Sparkle SDK。可用 `LINELENS_OUT` 指定输出路径，或用 `LINELENS_SIGN_IDENTITY` 指定完整的签名身份。临时签名更新后可能需要重新授权屏幕录制。

**Windows** · 从源码运行需 .NET 10 SDK。在仓库根目录运行 `windows\run.cmd`。有关本地 OCR、跟看和模型测试，请参阅 [Windows 开发指南](windows/README.md) 和 [x64 打包说明](windows/packaging/README.md)。

## 参与项目

[报告问题或建议功能](https://github.com/WhatsFish/LineLens/issues/new/choose) · [贡献指南](CONTRIBUTING.md) · [macOS 更新记录](CHANGELOG.md) · [MIT 许可证](LICENSE)

欢迎附上可公开的最短复现例句。请先移除私人窗口、账号信息和密钥。

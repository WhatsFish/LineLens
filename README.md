<p align="center"><img src="docs/assets/icon.png" width="96" alt="LineLens"></p>
<h1 align="center">LineLens · 台词精读</h1>
<p align="center">看英文视频时，暂停一秒，弄懂刚才那句话。</p>
<p align="center"><a href="https://whatsfish.github.io/LineLens/">官网</a> · <a href="https://github.com/WhatsFish/LineLens/releases">下载预览版</a> · <a href="CHANGELOG.md">更新记录</a> · <a href="https://github.com/WhatsFish/LineLens/issues/new/choose">反馈问题</a></p>
<p align="center"><a href="https://github.com/WhatsFish/LineLens/actions/workflows/build.yml"><img alt="macOS CI" src="https://github.com/WhatsFish/LineLens/actions/workflows/build.yml/badge.svg"></a>　Apple 芯片 · macOS 14+ · MIT</p>

## 每个词都认识，整句却没看懂？

《风骚律师》里有句台词，明明在说字母，中文字幕却是“我会保证他们不漏掉一丝细节”。

> I’m gonna make sure they **dot their i’s and cross their t’s** —

在 Mac 上暂停视频，按 <kbd>⌥</kbd> <kbd>⌘</kbd> <kbd>L</kbd>。LineLens 在本机识别英文字幕，直接在视频旁边解释这句习语。

[![《风骚律师》播放画面和 LineLens 精读浮窗，左边是视频，右边是习语解释及例句](docs/assets/scene.jpg)](docs/assets/scene.jpg)

给 *i* 补上点、给 *t* 补上横，连最后一笔都要检查。这里的意思就是**逐项检查，把每个细节都处理妥当**。下次提醒朋友交申请前再核对一遍，就可以说 *Make sure you dot your i’s and cross your t’s.*

<details>
<summary>再看一个例子 · Let’s call it a day.</summary>

<img src="docs/assets/study.png" width="480" alt="精读示例：call it a day 的语境、含义和例句">

</details>

## 开始使用

1. 在 [Releases](https://github.com/WhatsFish/LineLens/releases) 下载最新预览版 DMG，把 LineLens 拖到 Applications。当前预览包使用临时签名，尚未完成 Apple 公证，macOS 可能阻止启动。开发者也可以[从源码构建](#从源码构建)。
2. 按 `⌘,` 打开设置。选择 OpenAI 或 DeepSeek，填入自己的 API Key。已有 Magpie 可以直接选择本机代理。其他兼容接口请选择「自定义」，填写基础地址和协议。
3. 点「获取列表」，选择文本模型或手填模型 ID，测试连接后保存。点「试一句」和「精读整句」就能体验。模型服务可能按使用量收费。
4. 在 macOS 系统设置的「隐私与安全性 → 屏幕与系统音频录制」中允许 LineLens 访问屏幕。回到视频，打开英文字幕，暂停并按 `⌥⌘L`。

## 看视频时怎么用

| 想做什么 | 怎么用 |
| --- | --- |
| 理解一句台词 | 按 `⌥⌘L`，先读中文意思，再看最值得学的表达。`Esc` 返回视频。 |
| 只查一个生词 | 用「指定查词」，直接看词义、音标和本句用法。 |
| 先看完再回顾 | 点「跟看视频」选择窗口缩略图，或在视频窗口按 `⌥⌘K`。浮窗的历史里可以点任意一句精读。 |
| 复习整段视频 | 在跟看浮窗开启「AI 学习提取」，停止时按词汇、短语和句式查看小结，可复制到笔记。 |

## 常见问题

**支持哪些播放器？** 识别依据是窗口中可见的英文字幕。建议单独开一个浏览器窗口播放。切换应用时仍会跟看原窗口，浏览器标题变化时会暂停。同名标签可能难以区分。最小化、受保护的画面、模糊字幕或过快切换都可能导致漏句。可以手动修正原句后再分析。

**什么会发送给模型？** 截图、窗口预览和 OCR 都在本机处理。精读会发送台词、选词和最多八条前文。AI 学习提取每次默认关闭，开启后会即时发送当前字幕，模型忙时合并后续字幕，停止时处理剩余内容。历史和小结保存在内存中，开始下一次跟看或退出前请复制要保留的内容。

**密钥和诊断放在哪里？** 密钥存储在 macOS 钥匙串，地址和模型列表保存在本机偏好设置。启动与打开设置时可能请求模型清单。遇到等待过久，可在「设置 → 性能诊断」查看最近十次请求的阶段耗时。

## 更新应用

从 0.5.2 起，LineLens 使用 [Sparkle](https://sparkle-project.org/) 每天从 GitHub Pages 检查正式更新。可在设置里关闭自动检查，也可以在应用菜单选择「检查更新…」。安装前会提示确认。早期 0.5.1 需手动升级一次。预览版仍通过 Releases 下载。

## 从源码构建

在 Apple 芯片 Mac 上安装 Xcode 并完成首次启动，然后运行：

```bash
git clone https://github.com/WhatsFish/LineLens.git
cd LineLens
bash build.sh
open ../LineLens.app
```

首次构建会下载并校验 Sparkle SDK。默认在仓库上一级生成应用。可用 `LINELENS_OUT` 指定其他路径。开发者可设置 `LINELENS_SIGN_IDENTITY='Apple Development'` 使用本机证书。临时签名更新后可能需要重新授权录屏。

## 参与项目

[报告问题或建议功能](https://github.com/WhatsFish/LineLens/issues/new/choose) · [贡献与发版指南](CONTRIBUTING.md) · [MIT 许可证](LICENSE)

欢迎附上可公开的最短复现例句。请先移除私人窗口、账号信息和密钥。

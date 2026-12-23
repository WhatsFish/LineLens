# LineLens · 台词精读

<img src="Icon.png" width="96" alt="LineLens">

暂停视频，用全局快捷键抓取英文字幕，优先解释陌生词、习语和语境。使用 SwiftUI、ScreenCaptureKit 和 Vision。支持 Apple 芯片 Mac，macOS 14 起。

## 安装和首次使用

打开 DMG，把 LineLens 拖到 Applications，然后从启动台或 Spotlight 打开。开发预览包仅供本地验证，尚待正式签名和公证。也可以从源码构建。

1. 打开设置（⌘,）。使用 OpenAI 或 DeepSeek 时，点击「前往服务商创建密钥」，将个人 API Key 粘贴回应用。已有 Magpie 可选择本机代理。其他兼容服务选择「自定义」，填写 API 基础地址并指定 Responses 或 Chat Completions。远程地址要求 HTTPS，本机允许 HTTP。
2. 点「获取列表」，选择能生成文本的模型，或直接填写模型 ID。点「测试连接」发送一条简短请求，再保存。模型费用按自己的服务商账户计算。
3. 点「试一句」再点「自动精读」，可直接体验文本分析。视频取句需要在系统设置中为 LineLens 允许屏幕录制。若系统提示重启应用，请按提示操作。
4. 在有可见英文字幕的播放器或浏览器中暂停，按 ⌥⌘L 精读，按 Esc 返回。页面布局复杂时把鼠标指向字幕，按 ⇧⌥⌘L。按 ⌥⌘K 切换前文采集。受保护的画面可能无法截取。菜单栏图标可选，Dock 和 ⌘ Tab 也能返回应用。

## 数据流

OCR 在本机执行。精读会将识别到的文字、选词和前文传给选定模型，截图留在本机。前文采集使用最近 18 秒的内存缓冲，自动附带最多四条，手填前文会完整发送。API Key 由本机钥匙串按服务与地址保存。地址、模型和列表缓存保存在本机偏好设置。启动及打开设置时可能向已配置服务请求模型清单。

## 开发

安装 Xcode，进入源码目录执行 `bash build.sh`。应用输出到源码目录的上一级。默认临时签名，开发时可用 `LINELENS_SIGN_IDENTITY='Apple Development' bash build.sh` 保持签名身份。运行 `bash package.sh` 生成含 Applications 快捷方式的 DMG。公开分发前使用自己的 Developer ID 完成签名、公证和下载验证。

## 反馈与贡献

请在 GitHub Issues 中选择问题或建议模板，附上 macOS、版本、模型协议及最短复现步骤。请移除密钥、账号和私人字幕。欢迎提交小范围的 Pull Request，附测试步骤和结果。

MIT License

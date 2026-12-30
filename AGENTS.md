# LineLens 协作约定

本文件适用于整个仓库，包括 `windows/`。macOS 和 Windows 会话共同维护[项目记忆](PROJECT_MEMORY.md)。两个平台都可以直接在自己的 PR 中补充或修正它。

## 开工

1. 读[项目记忆](PROJECT_MEMORY.md)，再按任务查看平台文档和实现。以用户最新决定、当前分支代码和实测结果校正过时记录。
2. 查看 `git status -sb` 和分支基线。同步前先确认本地改动。需要并行改代码时用各自的分支和工作目录，避免覆盖另一个会话的工作。
3. 两端新增或改变用户可用的功能、默认值、API、数据兼容或异常恢复时，先查[跨端验收表](design/FEATURE_PARITY.md)。发起端在同一 PR 写明另一端的现状、复现输入和预期结果；接手端复测后回填证据和实际发布渠道。已有并行任务时关联原任务。
4. 界面与交互改动先看[最新 Mac 稳定版场景](design/README.md)与[跨端验收表](design/FEATURE_PARITY.md)。Windows 以此对齐信息层级、操作路径和窗口行为，保留原生键盘、托盘与授权习惯。PR 附场景截图、版本和实测差异，影响另一端时在表中交接。
5. 日常用中文沟通。Git 提交、PR 标题和正文用英文。涉及同一问题的两端实现可互相参考，交互遵循各自平台习惯。

## 开发与验证

- **macOS** 入口在根目录。先看 [CONTRIBUTING.md](CONTRIBUTING.md)。离线检查用 `bash scripts/tool.sh test`，涉及构建和分发时运行 `bash scripts/verify.sh`。更新用户机器上的应用前先核对运行版本和跟看会话。个人项目使用个人签名身份。交付本机测试使用 `bash scripts/install-local.sh`，统一从 `/Applications/LineLens.app` 启动，核对运行路径与构建号。
- **Windows** 入口在 [windows/README.md](windows/README.md)。从仓库根目录运行 `dotnet run --project .\windows\Checks -c Release`，再按改动选取文档中的交互、视频、模型或打包检查。
- **跨端体验** 对照项目记忆中的样例。性能相关改动说明模型、输入、计时边界和样本数。区分本机已测项与等待另一平台验证的项。
- **提交前** 对照目标分支检查完整变更。PR 说明用户可感知的变化、关键实现、验证结果、已知限制和跨端影响。仅修改文档时核对引用、示例与 Git 差异即可。

## 维护记忆

如果本次工作改变了产品取舍、跨端行为或可复用的排障结论，在同一 PR 更新 [PROJECT_MEMORY.md](PROJECT_MEMORY.md) 的对应段落，写清适用平台、原因和验证方式。普通修复按需补测试或更新日志。个人信息、密钥、本机路径、未公开素材和临时计划放在仓库外或本机忽略目录，提交前检查暂存内容。

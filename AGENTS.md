# 上下文洞察协作规范

本仓库维护 EveryWhere 的 `posyra.context-insight` 桌面模组。开始前阅读相关实现、宿主契约和测试，执行 `git status --short --branch`，保留其他协作者的改动。用户明确指定的工作范围、提交方式和交付要求优先。

## Git 提交规范

必须使用 Git Emoji Commit。每完成一个能独立验证的模块任务，先运行相应检查，检查通过后立即自动创建一次本地提交，无需逐次询问。修复回归也按模块单独提交。不要把所有模块攒到最后一次提交，不要提交无关文件、用户数据或临时产物。除非用户要求，不推送、不改写已有提交。

```text
emoji type(模块): 具体变更内容
```

模块名用简短的英文小写标识，标题用中文描述实际结果。示例如下。

- `✨ feat(dashboard): 增加主页用量趋势与会话筛选`
- `🐛 fix(chat): 从会话卡片唤起对应聊天窗口`
- `📝 docs(agents): 添加仓库协作规则`
- `♻️ refactor(analysis): 统一上下文分类与计数逻辑`

| Emoji 与 type | 用途 |
| --- | --- |
| ✨ feat | 新增功能 |
| 🐛 fix | 缺陷修复 |
| 📝 docs | 文档变更 |
| ♻️ refactor | 重构 |
| ✅ test | 测试相关 |
| 🎨 style | 样式或格式调整 |
| ⚡ perf | 性能优化 |
| 🔧 chore | 工程配置或杂项维护 |
| 🚀 deploy | 部署相关 |
| 🔒 security | 安全相关 |

提交前用 `git diff --check` 和 `git diff --cached` 核对内容，按路径暂存。交付时汇总提交、验证范围和未验证的平台或场景。

## 版本更新与自动发布

用户要求更新版本号时，按以下流程完成一次正式发布，除非用户对本次任务另有说明。日常功能提交沿用上面的规则。

1. 在 `main` 核对工作区、`git fetch origin --tags` 和远程分支，先完成各模块提交。版本以 `ContextInsight.csproj` 的 `<Version>` 为准。用户给出版本号时用指定值，只要求常规更新时递增补丁版本。
2. 运行 `python3 -m build.version bump patch`，参数也可以是 `minor`、`major` 或明确的 `X.Y.Z`。脚本从上一个已合并正式标签之后的提交生成 `CHANGELOG.md`。审阅本次条目，合并重复项，用面向用户的语言说明影响、升级要求和破坏性变化。
3. 运行 `python3 -m unittest discover -s tests/automation -v` 和 `python3 -m build.ci`，按上面的 Git 检查规则核对差异。只将项目文件和更新日志作为一个 `🚀 deploy(release): 发布上下文洞察 vX.Y.Z` 提交，推送到 `origin/main`。无需手动打标签。
4. 跟进 [GitHub Actions](https://github.com/Posyra/context-insight/actions/workflows/release.yml) 到结束，检查 [Releases](https://github.com/Posyra/context-insight/releases) 中的版本、标签提交、通用 ZIP 和 SHA-256。失败时先排查原任务，按[发版说明](docs/releasing.md)重试。不得改写已公开的标签或覆盖已发布文件。

## 工程边界

- 模组 ID 固定为 `posyra.context-insight`，作者为 [Posyra](https://github.com/Posyra)，根命名空间为 `Posyra.ContextInsight`。在 `ContextInsight.csproj` 中声明标识，运行时读取 `IModContext.ModId` 和 `DataDirectory`。勿用本机用户名拼接标识或数据路径。
- `Core` 负责分词、分支重放与归因。`Services` 负责只读数据、缓存、测量和设置。`Mod` 负责注册、挂载及逆向清理。`Ui` 放公共控件，`Views` 组合界面，`Tools` 定义助手能读取的报告。
- 使用 .NET 11、Everywhere Modding SDK 与宿主提供的依赖。机器路径写入被忽略的 `Everywhere.local.props` 或通过 MSBuild 属性传入。新增依赖先说明用途并和用户确认。
- 对照实际宿主版本核查接口。UI 改动在 Avalonia 线程完成，优先使用公开注册点和可释放的属性覆盖。保留宿主与其他模组的控件、绑定、顺序和快捷键。模板变化时只停用受影响的增强。卸载应解除订阅、停止计时器、取消并等待异步任务、恢复原界面。
- 优先使用有语义的命名、早返回和轻量展示对象。代码注释使用英文。新的用户可见文本同时提供中英文。适应主题、缩放、窄窗口、长文本、键盘操作和关闭动画的偏好。避免在 UI 线程读库或反复构建不可见的大型视图。
- 明确区分服务商上报、可见内容估算和无法可靠归因的部分。缓存与推理分别属于输入与输出的子集。防止重复计数，不按密文长度推算推理词元。统计库只读，日志和测试快照不含真实会话正文、凭证或密文。

## 验证与交付

- 构建用 `dotnet build ContextInsight.csproj -c Release -t:EverywherePack`，开发机也可使用 `./build.sh Release -t:EverywherePack`。以进程退出码和实际产物为准。
- `tests/ContextInsight.Proof` 使用隔离宿主和合成数据。运行 `./proof.sh` 检查逻辑与渲染，打包后运行 `./proof.sh --dashboard --integration` 验证统计页面、窗口挂载与卸载。动画相关变更再用 `PROOF_ANIM=1` 检查。图像输出在 `proof-out/`，发布前检查浅色、深色和窄宽布局。
- 可选回放只用于明确授权的数据集。令 `CONTEXT_INSIGHT_PROOF_DATA` 指向含 `db/` 的宿主数据目录，执行 `./proof.sh --replay` 可只读核对保留会话用量。可另设 `CONTEXT_INSIGHT_PREFIX_DATA` 指向含 `prefix-counts.db` 的目录。回放结果仅含汇总数字，不提交数据和日志。
- 逻辑修改同时补充可复现的边界测试。核对每步明细之和、增量、压缩、缺失上报与多模型数据。导航变更验证首次显示、重复切换、失败提示和卸载恢复。文档变更核对命令、链接与打包内容。

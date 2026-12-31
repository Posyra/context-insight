<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/intro-dark.png">
  <img src="docs/images/intro.png" width="100%" alt="Context Insight for Everywhere，戴薄荷绿领巾的小猫用放大镜查看笔记本上的用量图">
</picture>

# 上下文洞察 · Context Insight

作者 [Posyra](https://github.com/Posyra)　·　[English](README.md)　·　简体中文　·　适用于 macOS、Windows 与 Linux

**哪一次请求，让上下文突然变长了？** 在 Everywhere 主页点开用量突增的那一天，进入会话。展开回复下的统计，沿着时间线点一根增长柱，就能查看这一步新增的消息、工具结果和附件。

<a href="https://everywhere.sylinko.com/mods/install/posyra.context-insight">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://everywhere.sylinko.com/badges/mod.svg?theme=dark&amp;lang=zh" />
    <img alt="一键安装至 Everywhere" src="https://everywhere.sylinko.com/badges/mod.svg?theme=light&amp;lang=zh" height="42" />
  </picture>
</a>
<a href="https://everywhere.sylinko.com/mods/add-source?url=https%3A%2F%2Fraw.githubusercontent.com%2FPosyra%2Fchatlet%2Fmod-source%2Findex.json&amp;id=posyra.mods">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://everywhere.sylinko.com/badges/source.svg?theme=dark&amp;lang=zh" />
    <img alt="订阅 Posyra 模组源" src="https://everywhere.sylinko.com/badges/source.svg?theme=light&amp;lang=zh" height="42" />
  </picture>
</a>

[官方源详情](https://everywhere.sylinko.com/mods/open/posyra.context-insight)　·　[从作者源安装](https://everywhere.sylinko.com/mods/install/posyra.context-insight?sourceUrl=https%3A%2F%2Fraw.githubusercontent.com%2FPosyra%2Fchatlet%2Fmod-source%2Findex.json)　·　[作者源详情](https://everywhere.sylinko.com/mods/open/posyra.context-insight?sourceUrl=https%3A%2F%2Fraw.githubusercontent.com%2FPosyra%2Fchatlet%2Fmod-source%2Findex.json)　·　[签名索引](https://raw.githubusercontent.com/Posyra/chatlet/mod-source/index.json)

安装徽章打开 Everywhere 官方源。订阅徽章可选，它会添加作者签名源 `posyra.mods`。请在客户端核对模组和来源后确认。旧版客户端也可手动导入 ZIP。

[**下载模组**](https://github.com/Posyra/context-insight/releases/latest)　·　[版本记录](CHANGELOG.md)　·　[验证构建](https://github.com/Posyra/context-insight/actions/workflows/release.yml)　·　[校验下载](docs/releasing.md#verify-a-download)　·　[美术与配图](docs/artwork.md)

[深色主页](docs/examples/home-dark.zh-Hans.png)　·　[窄窗布局](docs/examples/home-compact.zh-Hans.png)　·　[会话分组](docs/images/groups.zh-Hans.png)

[![带有原生支持提示、用量趋势和活跃日历的主页](docs/images/home.zh-Hans.png)](docs/images/home.zh-Hans.png)

首页保留 Everywhere 的原生支持提示。可以直接点 Star、展开赞助菜单，或用右侧的 `×` 关闭。这个选择由 Everywhere 记住，与原版主页共享。窄窗下按钮会换到提示文字下方。

会话卡片只在边缘高亮，点任意位置都能打开对话。想看某天或某个时段的精确用量，把指针停在图表上即可。滚动会关闭提示，后台统计会等滚动结束再更新。

## 从一天的用量看到一轮对话

| [![聊天侧栏与回复下的增量统计](docs/images/chat.zh-Hans.png)](docs/images/chat.zh-Hans.png) | [![时间线、请求差异与文件活动](docs/images/requests.zh-Hans.png)](docs/images/requests.zh-Hans.png) |
| --- | --- |
| **展开一轮回复**　从窗口用量、缓存和耗时定位值得查看的步骤。 | **比较两次请求**　看压缩后新增了什么，哪些工具结果被移除。 |

**活动 → 引用**　查看本次对话读取的技能和调用过的 MCP 服务器。展开一项可查看每次读取或调用的时间、工具名和状态，点击记录可跳到时间线的对应步骤。

[![技能、MCP 服务器、子代理与数据覆盖情况](docs/images/activity.zh-Hans.png)](docs/images/activity.zh-Hans.png)

所有截图来自隔离测试宿主。会话内容、用量、价格和活动记录均为合成示例。安装后在 **模组 → 上下文洞察 → 概览** 也能离线查看。

## 跟进子代理的多轮任务

下图中，同一个子代理先找出 12 条引用，又合并了两条重复项。**编队** 用一张卡片汇总当前分支中的两轮任务。点 **打开子代理对话**，即可在 Everywhere 的「子助手」标签页只读查看往来消息，主会话和未发送的草稿都保留。关闭内容预览后，这个入口也会隐藏。

| [![编队将同一个子代理的两轮资料核对合并到一张卡片](docs/examples/agents.zh-Hans.png)](docs/examples/agents.zh-Hans.png) | [![子助手标签页展示两轮任务和回报](docs/examples/agent-detail.zh-Hans.png)](docs/examples/agent-detail.zh-Hans.png) |
| --- | --- |
| **编队** 分开显示子代理自身用量与回传给上级的词元数。 | **子助手** 展示当前分支中的任务指令与回复。 |

每个子代理有独立的上下文窗口。后台任务的排队回执和停止请求不算回报，结果送达主会话时才计入一次。会话账本已包含有记录的子代理请求，无需再加一次。标有「部分加载」时，仍有消息尚未载入。

## 在浮语里查看用量

启用 [浮语 1.2 或更新版](https://github.com/Posyra/chatlet)，气泡输入框右下角就有实时占用环。点一下，在原位查看「概览、时间线、浏览、活动、编队、诊断」。点「返回聊天」继续输入，草稿还在。页面沿用侧栏的显示和隐私设置。

[![浮语气泡里的上下文构成，按来源拆分本地估算](docs/examples/chatlet.zh-Hans.png)](docs/examples/chatlet.zh-Hans.png)

- 打开本地指令后，可输入 `/context timeline` 直达时间线，或用 `/context browse`、`/context activity`、`/context agents`、`/context health` 跳转。仅在没有附件、未选策略且界面已识别指令时本地处理。
- 同时启用 [帧贴 1.5 或更新版](https://github.com/Posyra/framelet)，点详情页的图钉可贴出当前用量、容量和数值来源。贴图保留点击时的数字，不带标题或正文，也不改动剪贴板。
- 不需要气泡入口时，关闭「在浮语气泡中显示洞察」。关闭侧栏也会移除入口。两个搭配模组均可选。

## 安装和首页

适用的 [Everywhere 桌面版](https://github.com/Sylinko/Everywhere) 为 `>=1.0.0-canary.20261231.46` 且 `<2.0.0`。请启用随客户端提供的 `everywhere.api` 1.2 或更高的 1.x 版本。仍在使用 Canary 40 或 41 时，请保留 [1.3.3](https://github.com/Posyra/context-insight/releases/tag/v1.3.3)，先升级客户端再更新模组。Canary 42 或 43 请保留 [1.4.0](https://github.com/Posyra/context-insight/releases/tag/v1.4.0)。Canary 44 或 45 请保留 [1.5.0](https://github.com/Posyra/context-insight/releases/tag/v1.5.0)。

三款模组可独立使用。若需联动，在 Canary 46 上推荐搭配上下文洞察 1.6.0、帧贴 1.8.0 和浮语 1.4.0。

1. 在 [Releases](https://github.com/Posyra/context-insight/releases/latest) 的 **Assets** 中下载 `posyra.context-insight-版本号.zip`。Windows、macOS 和 Linux 共用这一个文件。`.sha256` 用于[校验下载](docs/releasing.md#verify-a-download)，`Source code` 是源码。
2. 在 Everywhere 打开 **模组 → 更多操作（…）→ 导入模组包 (.zip)**，直接选择下载的 ZIP，无需解压。
3. 启用 **上下文洞察**。原来的 **主页** 会直接显示统计总览，名称和导航位置保持不变。
4. 在 **模组 → 上下文洞察 → 设置** 或总览右上角的设置按钮中调整显示。所有聊天组件均可独立开关。

| 想要的入口 | 启用跨会话统计页 | 使用上下文洞察替换主页 |
| --- | --- | --- |
| 在主页查看统计（默认） | 开 | 开 |
| 原版主页和独立的“上下文洞察”标签页 | 开 | 关 |
| 仅使用聊天窗口中的洞察 | 关 | 任意 |

如果首页已被其他模组接管，或当前宿主布局无法识别，插件会尝试使用独立标签页。停用时恢复原有控件。

### 升级时保留旧版设置

先在模组详情中核对 ID。已使用 `posyra.context-insight` 时，可直接导入新版。如果之前安装的“上下文洞察”使用其他 ID，Everywhere 会把两者视为独立模组。请先卸载旧版，保留模组数据，并按提示完成重启。

如需沿用设置和计数缓存，在导入前打开 Everywhere 用户目录中的 `mods-data`，将对应的旧文件夹重命名为 `posyra.context-insight`。默认用户目录是主目录下的 `.everywhere`。如果目标文件夹已存在，请先核对内容，避免覆盖已有数据。

## 从总量追溯到一次请求

- **选时间**。在今天、近 7 天、近 30 天和全部记录之间切换，比较词元、请求和预估费用。日历可独立设置周数，选中日期即可查看当天活动。日期和活跃时段使用本地时间。
- **找会话**。从用途、模型和工具排行缩小范围，也可以搜索标题或模型、包含归档记录并排序。点击卡片直接打开对应会话，归档状态保持不变。搜索框旁的布局按钮可切换[卡片与紧凑列表](docs/images/groups.zh-Hans.png)，按活跃日、模型或工作区创建日期（UTC）分组。可选的目录搜索使用会话元数据推算的相对路径，不扫描磁盘。
- **看增长**。展开回复下方的统计，选择某根增量柱进入时间线。用左右键逐步移动，按住 `⌘` 或 `Ctrl` 滚动缩放。切换到按轮统计，观察压缩前后的变化。
- **查内容**。在“浏览”页按分类、发送顺序或大小查看当前分支，选择“变化”与上一步或上一轮比较。长内容可分段阅读。查看“活动”中的文件、命令和工具记录，或在“编队”中核对各子代理用量与回报。

点击聊天标题栏的彩环头像，在右侧打开洞察，再点一次收起。入口默认固定，可从 Everywhere 的扩展菜单取消固定或重新固定。输入框旁的圆环可以快速查看占用、压缩预留和最近增量，原有的发送、语音等控件仍保留。

### 这次对话用了哪些技能和 MCP 服务器？

打开 **活动 → 引用**，也可以点输入框圆环里的技能或 MCP 标签。统计范围是当前分支已加载的消息，包含压缩前的步骤。子代理的独立对话另计。只在可用目录中列出的项目不会出现在这里。

- **技能**按 `SKILL.md` 路径归组。识别成功的 `read_file` 读取，以及有成功退出记录、使用单个绝对路径的简单 `cat` 或 `Get-Content` 命令。不会解析脚本、管道或变量。
- **MCP 服务器**按宿主记录的服务器标识归组。同名服务器会显示短标识。旧记录若缺少归属，会列在「未记录服务器」下，不增加服务器数量。
- 关闭「显示会话标题与内容预览」后，这里只显示数量。关闭「工具调用统计」会隐藏 MCP 卡片。

### 左侧看历史，右侧看洞察

宽窗下可[同时展开两侧](docs/examples/shared-history.zh-Hans.png)，也可[只保留洞察](docs/examples/shared-insights.zh-Hans.png)。左右分隔线独立。临时收起右侧栏会保留当前页面。点右侧栏的 `+`，在[新标签页](docs/examples/agent-launchers.zh-Hans.png)选择「上下文洞察」，就能回到已打开的洞察标签，或恢复已关闭的标签。也可以直接点彩环头像。[窄窗](docs/examples/chat-compact.zh-Hans.png)下，标签区为历史按钮和 `+` 留出空间。

在 **模组 → 上下文洞察 → 设置** 中，可关闭进入宽屏模式时的自动展开，或开启 **锁定洞察标签页宽度**，指定 280～560 个逻辑像素。切换到其他标签、收起或解锁后会恢复 Everywhere 记住的右侧宽度。

### 把用量快照附加到草稿

在右侧「概览」的「当前上下文」卡片里，点 **附加用量快照到草稿**。附件记录当时的占用量、已知容量、下次输入估算、已加载轮次和请求数。它不含对话正文、会话标题、文件名或模型名称。浮语 1.3 也能在气泡内显示这张附件卡。

快照不会自动发送或随用量变化。要更新它，先移除旧附件，再附加一次。关闭「允许导出本地报告」可隐藏此按钮。已发送的快照随对话保留，停用模组后仍可读取。

切换分支后，请等新读数就绪再附加、固定或导出。如果服务商上次上报的是另一条分支，且当前分支尚无匹配的请求记录，洞察会显示本地估算。

[查看侧栏和草稿中的用量快照](docs/examples/usage-attachment.zh-Hans.png)

### 按哪个助手和哪些工具估算？

新会话策略下方能查看当前助手的上下文上限并打开洞察。即使两个助手使用同一模型，估算和「诊断」中的策略编辑器也会跟随本会话选中的助手。调整压缩阈值或视觉上下文详略后，使用该助手的所有会话都会生效。

估算工具定义时会读取宿主为当前分支汇总的工具规则。后台任务按已保存的完成通知统计。MCP 返回的图像先按引用文字计入，等 `view_image` 等工具实际提供图像时再估算像素用量。模组附件只按已保存的备用文本估算，实际发送内容可能不同。

### 可选的本地快捷入口

在“聊天窗口”设置中可分别开启 `Ctrl/⌘ + Shift + I` 和本地 `/context` 指令。两项默认关闭。空闲时，在没有附件或提示词的新草稿中单独输入 `/context`。**发送键变成彩环头像后**，提交会打开概览，不会添加消息。可在指令后加空格和 `timeline`、`browse`、`activity`、`agents` 或 `health` 直达相应页面。未开启指令或仍显示原发送图标时，文本按普通消息处理。

## 数字怎么读

| 指标 | 含义 |
| --- | --- |
| 最近窗口 | 优先使用服务商上报。历史会话可用匹配到同一请求的成功记录校准。压缩或剪枝后等待新测量，避免沿用旧窗口。 |
| 下次输入 | 根据当前分支、提示词、工具定义、摘要、技能、消息与附件等重建。`≈` 表示估算，`—` 表示缺少可靠值。 |
| 累计用量 | 对统计范围内的请求求和。同一段历史可能随多次请求发送，因此累计用量可以大于窗口容量。缓存读取属于输入，推理属于输出，不重复相加。 |
| 活跃时长与累计耗时 | 活跃时长合并重叠区间。累计耗时包含并行请求和工具各自的耗时。 |
| 预估费用 | 使用本地模型价目，按美元估算并显示已计价的请求数。未匹配的模型不按免费计算，实际费用以账单为准。 |

插件按可见文本和宿主提供的分词器估算各部分。图像按支持的模型与已知预览尺寸估算。**加密推理不会被解密，也不会按密文长度计数**。有推理用量上报时优先采用上报；可见摘要单独按文本估算。无法可靠分配的请求差额单独列出。在 **诊断 → 逐次请求明细** 中可以筛选失败或取消的尝试、辅助任务和缺少回复片段的请求。它们的用量仍计入累计统计。

“校准工具调用与结果用量”默认开启。若同一回复中相邻请求使用相同模型，且只增加了工具调用与结果，插件会用两次输入之差和上次输出估算额外开销。浏览页保留原始分词值，便于比较。混入图像、切换模型或移除历史时，不从该次变化推断工具开销。

主页的整体统计来自宿主记录。跨会话组成、技能和程序排行仅覆盖本次运行中已分析并能关联的记录，切换日期或重启后覆盖率可能变化。

## 设置与隐私

本模组由社区独立维护，无遥测，不自行发起网络请求。分析用到 Everywhere 目录中的 `statistics.db`、`chat-v2.db` 会话元数据和 `models-dev.json` 本地价格缓存。手动导出后，点击文件夹按钮由系统打开导出目录。可选快捷键由宿主处理。

可分组调整主页卡片、侧栏与输入框、时间线、压缩提醒、刷新频率、配色及动画。开启屏幕共享前，可关闭 **显示会话标题与内容预览**，洞察界面仍显示模型、工具名和计数。该选项不隐藏 Everywhere 原生聊天正文。

- **本机分析**。插件只读查询宿主的 `statistics.db`、`chat-v2.db` 会话元数据和本地价目。在内存中分析当前聊天，不另存提示词、工具参数、聊天正文或密文。可关闭 `prefix-counts.db` 计数缓存。缓存仅含会话、助手与模型标识和提示词、技能及工具计数，跳过临时聊天。
- **手动导出**。侧栏导出按钮将 `report.md` 与 `steps.csv` 写入插件数据目录的 `exports/`。会话和事件标签默认关闭。文件含统计与工具名，分享前请检查。
- **助手工具**。`describe_context` 默认可用，受宿主工具权限控制。调用结果会进入当前对话，可能随请求发给模型。重复访问的文件名须另行开启。可独立关闭整项工具。

## 从源码构建

构建使用 .NET 11 和 `Everywhere.Modding.Sdk 1.0.0-beta.5`。CI 用 SDK 的 `build-index` 生成并校验 V2 仓库索引。Linux 打包任务对发布 ZIP 签发 GitHub 构建溯源证明，Windows 和 macOS 验证同一份文件。

复制 `Everywhere.local.props.example` 为 `Everywhere.local.props`，将 `EverywhereHost` 设为 macOS 应用包或 Windows、Linux 中包含 `mod-host.json` 的目录。也可直接指定路径。

```sh
dotnet build ContextInsight.csproj -c Release -t:EverywherePack -warnaserror -p:EverywhereHost="/path/to/Everywhere"
```

配置好本地路径后，在 macOS 或 Linux 运行 `./build.sh Release -t:EverywherePack -warnaserror`。安装包输出到 `bin/Release/net11.0/`。`./proof.sh --dashboard --integration --bundle` 会运行合成数据、界面渲染、装卸和本机应用验证，截图写入 `proof-out/`。加上 `PROOF_ANIM=1` 检查动画。`--examples` 生成中英文侧栏示例，`--integration --english` 渲染英文聊天窗口。

[协作规范](AGENTS.md)　/　[发版流程](docs/releasing.md)　/　[Apache-2.0 许可证](LICENSE)

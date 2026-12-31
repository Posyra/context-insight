# 更新日志 / Changelog

## [1.6.0] - 2027-01-01

### 在原生侧栏查看当前分支的子助手和用量

- 从聊天右侧栏的 `+` 打开 **上下文洞察**。重新选择会回到原来的页面，关闭后可从新标签页恢复。窄窗口里，历史按钮不再挡住洞察、子助手或新建标签。
- **编队** 把同一子助手的多轮任务合并到一张卡片。点 **打开子代理对话** 可查看该分支的完整记录。与浮语 1.4.0 搭配时，也可从气泡里的洞察进入。后台任务的受理回执与最终回报分开显示。
- 用量和开场预算跟随当前会话的助手。切换分支或重新启用模组时，无法确认归属的旧读数不会被当作当前实测。历史记录仍在加载时标明不完整，附件、导出和图钉也会核对当前分支。
- 跟随新版宿主的工具结果回放，区分 MCP 图片引用、实际图片和后台通知。保留统计主页、每轮明细和可选的草稿用量快照。
- **升级**　需要 Everywhere `1.0.0-canary.20261231.46` 或更新的 1.x 版本，并启用内置 `everywhere.api` 1.2 或更新的 1.x 版本。Canary 44、45 请保留 v1.5.0。

### Inspect the active branch in the native sidebar

- Select `+` in the chat sidebar and open **Context Insight**. Return to the same view or reopen a closed tab from the start page. Compact tabs stay clear of the History button.
- **Agents** groups multiple turns from the same subagent. Open its branch-specific conversation directly or from the inspector inside Chatlet 1.4.0. Background receipts stay separate from completed reports.
- Usage and starting budgets follow the conversation’s assistant. Switching branches or enabling the mod no longer attributes unverified readings to the current branch. Incomplete history is labeled. Snapshots, exports and pins check the branch before use.
- Tool replay distinguishes MCP image references, actual images and background notifications. The Home dashboard, turn details and optional usage attachments remain available.
- **Upgrade**　Use Everywhere `1.0.0-canary.20261231.46` or a newer 1.x build with the bundled `everywhere.api` 1.2 or later in the 1.x series enabled. Keep v1.5.0 on Canary 44 or 45.

## [1.5.0] - 2026-12-28

### 把当前用量带到下一轮对话

- 在右侧「概览」中点「附加用量快照到草稿」。快照只包含占用量、读数来源、已知容量、预计下次输入以及轮次和请求数。不含对话正文、文件名、模型名或会话标识。确认发送前可移除。浮语 1.3 支持在气泡内查看和附加。
- 工具估算采用宿主为当前分支合并的规则。修正文本附件计数。模组附件按保留的备用文本估算，发送方生成的额外内容可能与估算有差异。
- 在 `everywhere.api` 1.1 提供的空白会话区域查看当前助手的上下文上限并直达洞察。兼容新版模型价格目录和减少动态效果设置，修复鼠标停在侧栏按钮时热卸载可能需要重启的问题。
- **升级要求**　请先更新至 Everywhere `1.0.0-canary.20261223.44` 或更新的 1.x 版本，启用内置 `everywhere.api`。Canary 44 可直接使用侧栏和附件。Canary 42、43 用户请保留 v1.4.0。

### Bring a usage snapshot into the next turn

- Choose **Attach usage to draft** in Overview. The snapshot includes usage, its source, known capacity, estimated next input, turn count and request count. It excludes chat text, file names, model names and conversation IDs. Remove it before sending or use it inside Chatlet 1.3.
- Tool estimates follow the host’s combined rules on the selected branch. Text attachments now count their actual text. Mod attachment estimates use saved fallback text. A sending mod may supply different content.
- On hosts with the `everywhere.api` 1.1 starter area, check the selected assistant’s limit and open the inspector. This version also supports the revised price catalog and reduced motion preference, and releases hovered sidebar controls during hot unload.
- **Upgrade**　Use Everywhere `1.0.0-canary.20261223.44` or later in the 1.x series with the bundled `everywhere.api` enabled. The inspector and attachment action work on Canary 44. Stay on v1.4.0 for Canary 42 or 43.

## [1.4.0] - 2026-12-20

### 在右侧看洞察，左侧保留会话历史

- 点击标题栏的彩环头像即可展开或收起右侧的洞察。可以在扩展菜单里调整固定状态。关闭标签后，可从右侧栏的 `+` 菜单、彩环头像或浮语重新打开。
- 宽窗下两侧可同时显示，分隔线各自独立。固定宽度仅在查看洞察时生效。窄窗下使用浮层，切换标签或横向滚动时仍为历史按钮留出空间。
- 输入框用量环、逐轮统计和可选的 `/context` 指令接入 Everywhere 的标准聊天接口。浮语 1.2 可以直接显示用量环和六个洞察页面。原有主页、统计、导出、隐私设置和计数缓存继续可用。
- **升级要求**　先更新至 Everywhere `1.0.0-canary.20261219.42` 或更新的 1.x 版本并启用内置 `everywhere.api`，再导入 ZIP。仍使用 Canary 40 或 41 时请保留 1.3.3。

### Keep History on the left and Context Insight on the right

- Select the title bar portrait to open or collapse the inspector. Manage the pin in Extensions. Reopen a closed tab from the right sidebar’s `+` menu, the portrait or Chatlet.
- Wide windows can show both sidebars with independent dividers. The inspector’s width lock applies only while viewing it. In compact windows the overlay keeps History accessible even when switching or scrolling tabs.
- The composer meter, turn summaries and optional `/context` commands use the Everywhere chat API. Chatlet 1.2 can project the meter and all six inspector pages. Home, reports, exports, privacy preferences and count caches remain available.
- **Upgrade**　Use Everywhere `1.0.0-canary.20261219.42` or a later 1.x build with the bundled `everywhere.api` enabled before importing this ZIP. Keep 1.3.3 on Canary 40 or 41.

## [1.3.3] - 2026-12-17

### 在对话中查看技能和 MCP 引用

- 打开 **活动 → 引用**，或点击输入框占用环里的技能、MCP 标签。按技能文件和服务器查看使用次数，展开后可从单条记录跳到时间线。当前分支中已加载的压缩前记录也能查看。
- 技能统计包含成功读取 `SKILL.md` 的 `read_file` 调用，以及用单个绝对路径成功执行的简单 `cat` 和 `Get-Content` 命令。MCP 按服务器标识分组，缺少归属的旧调用单独显示。仅在可用目录中列出的项目不计入引用。
- 关闭内容预览后，引用页仅显示数量。关闭工具调用统计可隐藏 MCP 卡片。直接导入新版 ZIP 即可升级，原有设置和计数缓存继续可用。

### Skills and MCP servers used in this chat

- Open **Activity → References** or select a skill or MCP badge in the composer ring. Expand a skill or server to see each use and jump to its timeline step. Loaded records from before compaction remain available on the current branch.
- Skill reads include successful `read_file` calls for `SKILL.md` and simple `cat` or `Get-Content` commands that succeeded with a single absolute path. MCP calls are grouped by server ID. Older calls without a recorded server appear separately. Catalog entries alone do not count.
- Disable content previews to show only counts in References. Turning off tool statistics hides the MCP card. Import the new ZIP to upgrade with your existing preferences and count cache.

## [1.3.2] - 2026-12-17

### 滚动浏览会话时减少干扰

- 会话卡片整张可点，移入时只高亮轮廓。圆环、标题和各行指标不再弹出重复说明，读屏仍可读取会话摘要。
- 指针停在日历、趋势或时段图表上时显示精确数值，开始滚动即关闭。滚过图表不会触发待显示的提示。
- 复用环图和指标排版，加载更多时只追加新卡片，保留已有分组和位置。改进主页、侧栏和浮语详情滚动到末尾及离开底部时的流畅度。
- 后台统计在滚动停止后再更新卡片。搜索、筛选、手动刷新和隐私设置仍即时响应。

### Smoother browsing on Home

- Click anywhere on a chat card. Moving across its title, ring or metrics now highlights the card without opening repeated tooltips. Screen readers retain the summary.
- Pause on an interactive chart to see exact figures. Scrolling dismisses the detail and cancels pending hints.
- Cards reuse chart and text layout. Loading more appends new cards and preserves groups and position. Scrolling to and from the bottom is smoother on Home, in the sidebar and inside Chatlet.
- Background updates wait for scrolling to stop before rebuilding cards. Search, filters, manual refresh and privacy settings remain immediate.

## [1.3.1] - 2026-12-16

### 滚动到最后一行

- 修复主页滚动到末尾或离开底部时的短暂停顿，保留原生滚动条和触控板操作。侧栏与浮语内的洞察详情也使用相同的滚动设置。
- 会话卡片复用环图和指标文字的排版结果。明暗切换、悬停说明、辅助朗读和点击打开会话仍然可用。
- 加载更多只追加新卡片，保留已显示的会话与分组。紧凑列表和按模型、日期、工作区分组也支持增量加载。

### Smoother scrolling through sessions

- Remove the pause when reaching or leaving the bottom of Home. Native scrollbars and trackpad gestures remain in place. The sidebar and Chatlet details use the same scroll settings.
- Reuse settled charts and metric text layouts while preserving theme changes, explanations, accessible labels and click-through to chats.
- Load the next page without rebuilding existing cards. Compact lists and groups by model, date or workspace keep their existing rows.

## [1.3.0] - 2026-12-16

### 用量跟着对话走

- 配合[浮语 1.1](https://github.com/Posyra/chatlet)及以上版本，气泡输入框右下角显示实时占用环。点开查看概览、时间线、浏览、活动、编队和诊断。返回时保留草稿与附件。
- 详情沿用侧栏的页面和隐私设置。可单独关闭气泡入口。启用本地指令后，输入 `/context timeline` 等指令可直达对应页面。
- 配合[帧贴 1.4](https://github.com/Posyra/framelet)及以上版本，可从完整侧栏或气泡贴出用量快照。只显示用量、容量和读数来源，不复制聊天内容或改动剪贴板。
- 两个搭配模组均为可选项。原有统计、侧栏设置和缓存继续可用。可直接升级 ZIP，或使用项目首页的作者签名源安装入口。

### Usage follows the conversation

- With Chatlet 1.1 or later, open the live meter in the composer to inspect the same six views available in full chat. Return to your draft and attachments in place.
- Shared privacy and tab preferences, a separate bubble switch and optional local commands such as `/context timeline` give you control over the inspector.
- With Framelet 1.4 or later, pin a snapshot of the reading, capacity and source. No conversation text or clipboard changes are involved.
- Both companions are optional. Import the new ZIP over your current installation or use the signed author source on the project page. Existing settings and counts are preserved.

## [1.2.2] - 2026-12-16

### 兼容新版模组概览

Everywhere `1.0.0-canary.20261215.41` 调整了模组详情页。更新后，「上下文洞察 → 概览」可以继续浏览、放大中英文示例图，切换到「设置」时显示原生设置。保留 `.40` 支持和原有侧栏宽度。已安装的用户可直接导入新版 ZIP。

### Mod overview compatibility

The example gallery now opens on both Everywhere `1.0.0-canary.20261215.41` and the previous `.40` build. Switching to Settings keeps the native page intact. Import the ZIP over the current installation to keep your sidebar width and preferences.

## [1.2.1] - 2026-12-15

### 两个标签，共用一个宽度

- 修复切换到「上下文洞察」时侧栏自动缩回 360 个逻辑像素的问题。在任一标签中拖动分隔线，[会话历史](https://github.com/Posyra/context-insight/blob/v1.2.1/docs/examples/shared-history.zh-Hans.png)和[上下文洞察](https://github.com/Posyra/context-insight/blob/v1.2.1/docs/examples/shared-insights.zh-Hans.png)都会沿用 Everywhere 记住的宽度。标题栏按钮和快捷键也遵守同一设置。
- 在窄窗口中，两个标签都从右侧展开。空间不足时只临时缩小显示范围，放大窗口即可恢复。
- 如需指定尺寸，在「模组 → 上下文洞察 → 设置」中开启「锁定两个标签的侧栏宽度」，可选择 280～560 个逻辑像素。旧版填写过的固定宽度会保留，开启锁定后生效。取消锁定后恢复原来拖动的位置。

已安装 `posyra.context-insight` 的用户可直接导入新版 ZIP。保留原版主页的 Star、赞助与关闭交互，适用于 Everywhere `>=1.0.0-canary.20261214.40` 且 `<2.0.0`。

### One shared sidebar width

Drag the divider in either tab. Insights and History now share the position saved by Everywhere, including when you switch with title-bar buttons or shortcuts. Both tabs open on the right in narrow windows and recover their previous size when space returns.

To use the fixed width from earlier versions, turn on **Lock the width of both sidebar tabs** in mod settings. Choose 280–560 logical pixels. Unlock to restore the last divider position. Existing users can import the ZIP directly.

## [1.2.0] - 2026-12-15

### 上下文洞察 1.2 · 保留原版主页的支持提示

- **原生提示与交互。** 替换主页时，Everywhere 的支持提示仍在标题下方。Star、赞助菜单和关闭按钮沿用原版控件。关闭一次后，原版主页与洞察主页共享这一选择。窄窗口会把操作按钮排到提示下方。
- **侧栏圆角。** 修复聊天侧栏左上角背景覆盖边线的问题。展开、切换会话历史或停用模组时，保留宿主原有的圆角和底色。
- **窄栏阅读。** 上下文浏览器内的展开箭头、摘要、时间和词元数对齐。英文工具调用提示区分单次与多次调用。
- **中英文介绍。** 新的海岸手账主题提供浅色和深色封面。用隔离数据重新截取主页、聊天、请求差异与工具活动的实际界面。安装后可离线浏览。

### 升级与验证

请先将 Everywhere 更新至 `>=1.0.0-canary.20261214.40` 且 `<2.0.0`。已经使用 `posyra.context-insight` 的用户直接导入新版 ZIP 即可。保留现有设置和本地数据。模组详情页已适配新版宿主，构建流程校验 V2 仓库索引，在实际编译、打包的任务中签发 ZIP 构建溯源证明。

### English

Home retains Everywhere’s original Star, Sponsor and dismiss controls. The host remembers dismissal across Home layouts and the buttons wrap on narrow screens. The chat drawer now respects its rounded top-left border. Compact browser rows align their arrows, summaries, timestamps and token counts. The bilingual gallery includes new day and night covers and real views rendered with synthetic sessions.

Update Everywhere before importing the ZIP. Existing installations with the same mod ID keep settings and local data. This release supports the new mod detail view, validates the V2 repository index and attests the ZIP in the build job.

## [1.1.2] - 2026-12-14

### 首个正式版

从主页选中用量突然增长的那一天，打开相关会话，再沿时间线找到让上下文变大的请求。Windows、macOS 和 Linux 共用一个安装包。

- **主页总览**　按日期、模型、用途和工具筛选会话，查看用量、缓存命中、活跃时间和预估费用。默认在主页显示，也可以保留原主页并使用独立标签页。
- **聊天洞察**　展开回复查看每一步的增量，在侧栏对比消息、工具、技能、附件和压缩摘要。输入框圆环可快速查看剩余空间，支持与语音输入控件共存。
- **用量核对**　区分服务商上报、可见内容估算和未归因差额。加密推理不按密文长度计数。缓存读取和推理用量分别归入输入与输出，避免重复相加。
- **诊断与分享**　查看失败的请求和子代理用量，按需导出 Markdown 与 CSV。屏幕共享时可隐藏洞察中的会话标题和内容预览。

### 修复与升级

- 修复从主页打开会话、聊天侧栏数字裁切和回复统计未铺满宽度的问题。历史记录和洞察按钮现在可以互相切换，再点当前按钮即可收起。
- 按宿主平台处理附件和图片说明的换行，保留正文原有格式，避免 Windows 上的估算偏差。
- 已使用 `posyra.context-insight` 的用户可直接导入新版，沿用原有设置。

### First stable release

Follow a usage spike from Home to a chat, then compare individual requests and see what changed after compaction. The inspector separates measured usage, visible estimates and unattributed tokens. This release also fixes chat navigation, narrow layouts and Windows attachment formatting. All three desktop platforms use one ZIP. Existing `posyra.context-insight` installations can import it directly.

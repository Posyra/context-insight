# 更新日志 / Changelog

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

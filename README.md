<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/intro-dark.png">
  <img src="docs/images/intro.png" width="100%" alt="Context Insight for Everywhere. A kitten in a mint scarf inspects the charts in a notebook.">
</picture>

# Context Insight

By [Posyra](https://github.com/Posyra)　·　English　·　[简体中文](README.zh-Hans.md)　·　For macOS, Windows and Linux

**Which request made this conversation grow?** Pick a busy day on Everywhere’s Home page and open a chat. Expand a reply, follow a growth bar to the timeline, then inspect the messages, tool results and attachments that entered that request.

<a href="https://everywhere.sylinko.com/mods/install/posyra.context-insight">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://everywhere.sylinko.com/badges/mod.svg?theme=dark&amp;lang=en" />
    <img alt="Install in Everywhere" src="https://everywhere.sylinko.com/badges/mod.svg?theme=light&amp;lang=en" height="42" />
  </picture>
</a>
<a href="https://everywhere.sylinko.com/mods/add-source?url=https%3A%2F%2Fraw.githubusercontent.com%2FPosyra%2Fchatlet%2Fmod-source%2Findex.json&amp;id=posyra.mods">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://everywhere.sylinko.com/badges/source.svg?theme=dark&amp;lang=en" />
    <img alt="Add the Posyra source to Everywhere" src="https://everywhere.sylinko.com/badges/source.svg?theme=light&amp;lang=en" height="42" />
  </picture>
</a>

[Official listing](https://everywhere.sylinko.com/mods/open/posyra.context-insight)　·　[Install from the author’s source](https://everywhere.sylinko.com/mods/install/posyra.context-insight?sourceUrl=https%3A%2F%2Fraw.githubusercontent.com%2FPosyra%2Fchatlet%2Fmod-source%2Findex.json)　·　[Source details](https://everywhere.sylinko.com/mods/open/posyra.context-insight?sourceUrl=https%3A%2F%2Fraw.githubusercontent.com%2FPosyra%2Fchatlet%2Fmod-source%2Findex.json)　·　[Signed index](https://raw.githubusercontent.com/Posyra/chatlet/mod-source/index.json)

The install badge opens the official Everywhere registry. The optional subscription badge adds the author’s signed source `posyra.mods`. Review the mod and source in the app before confirming. Older clients can import a ZIP.

[**Download**](https://github.com/Posyra/context-insight/releases/latest)　·　[Changelog](CHANGELOG.md)　·　[Builds](https://github.com/Posyra/context-insight/actions/workflows/release.yml)　·　[Verify a download](docs/releasing.md#verify-a-download)　·　[Artwork](docs/artwork.md)

[Dark Home](docs/examples/home-dark.png)　·　[Compact layout](docs/examples/home-compact.png)

[![The native support card, usage trends and calendar on Everywhere Home.](docs/images/home.png)](docs/images/home.png)

Home retains the original Everywhere support card. Star the project, open the Sponsor menu or dismiss the card with `×`. Everywhere remembers your choice across both Home layouts. On narrow screens the buttons move below the text.

Click anywhere on a chat card to open it. Cards highlight at the edges without popups. Pause over a chart for exact figures. Scrolling dismisses chart details and postpones background updates until you stop.

## From a day of usage to a single turn

| [![The chat sidebar and per-turn summary](docs/images/chat.png)](docs/images/chat.png) | [![Request timeline, comparison and file activity](docs/images/requests.png)](docs/images/requests.png) |
| --- | --- |
| **Expand a reply** · Check usage, caching and time across its steps. | **Compare requests** · See what compaction added or removed. |

**Activity → References** · See which skills this chat read and which MCP servers it called. Expand an entry to check times, tool names and outcomes. Select a record to jump to that step on the timeline.

[![Skills, MCP servers, subagent usage and reporting coverage.](docs/images/activity.png)](docs/images/activity.png)

Every screenshot comes from the isolated test host. Conversations, usage, prices and activity are synthetic. The **Mods → Context Insight → Overview** gallery also works offline.

## Follow a subagent across turns

In the example below, the same subagent finds 12 citations, then removes two duplicates. **Agents** shows one card with both turns on the selected branch. Choose **Open agent chat** to review the conversation in Everywhere’s read-only **Subagents** tab. The main chat and unsent draft stay in place. Turning off content previews also hides this shortcut.

| [![One subagent card combines the two source checks.](docs/examples/agents.png)](docs/examples/agents.png) | [![Both tasks and their answers in the read-only Subagents tab.](docs/examples/agent-detail.png)](docs/examples/agent-detail.png) |
| --- | --- |
| **Agents** shows the agent’s usage and the amount returned to the parent. | **Subagents** shows the instructions and replies for this branch. |

Each agent has its own context window. A background task’s receipt and stop request do not count as reports. Its completed reply counts once when it reaches the parent. The session ledger already includes recorded child requests. **Partial** means some messages have yet to load.

## Check usage without leaving the bubble

With [Chatlet 1.2 or later](https://github.com/Posyra/chatlet), click the live meter at the lower right of the composer. Explore the same six views as the sidebar, then choose **Back to chat** to resume your draft. The bubble follows your tab and preview settings.

[![A local estimate broken down by source in Chatlet](docs/examples/chatlet.png)](docs/examples/chatlet.png)

- Enable local commands to jump to `/context timeline`, `/context browse`, `/context activity`, `/context agents` or `/context health`. Check that the command is recognized before submitting. It requires a plain draft with no attachment or strategy.
- With [Framelet 1.5 or later](https://github.com/Posyra/framelet), click the pin in the inspector to keep a snapshot of usage, capacity and the source of the reading. The pin omits chat titles and text and leaves the clipboard alone.
- Turn off **Show insights in Chatlet** to remove the meter. Turning off the sidebar also removes this entry. Both companion mods are optional.

## Install and choose a home page

Requires [Everywhere desktop](https://github.com/Sylinko/Everywhere) `>=1.0.0-canary.20261231.46` and `<2.0.0`. Enable the bundled `everywhere.api` 1.2 or newer within 1.x. On Canary 40 or 41, keep [1.3.3](https://github.com/Posyra/context-insight/releases/tag/v1.3.3) until you upgrade Everywhere. On Canary 42 or 43, keep [1.4.0](https://github.com/Posyra/context-insight/releases/tag/v1.4.0). On Canary 44 or 45, keep [1.5.0](https://github.com/Posyra/context-insight/releases/tag/v1.5.0).

Each mod works on its own. For all three integrations on Canary 46, use Context Insight 1.6.0, Framelet 1.8.0 and Chatlet 1.4.0 together.

1. Download `posyra.context-insight-X.Y.Z.zip` under **Assets** in the [latest release](https://github.com/Posyra/context-insight/releases/latest). Windows, macOS and Linux use the same ZIP. The `.sha256` file is for [verification](docs/releasing.md#verify-a-download). The **Source code** archives are for developers.
2. Open **Mods → … → Import package (.zip)** in Everywhere. Select the downloaded ZIP without unpacking it.
3. Enable **Context Insight**. The dashboard opens under the existing **Home** name and icon.
4. Use the settings button at the top of the dashboard or **Mods → Context Insight → Settings**. The chat controls work independently of the dashboard.

| Preferred layout | Enable the dashboard | Use Context Insight as Home |
| --- | --- | --- |
| Statistics on Home (default) | On | On |
| Original Home and a separate Context Insight tab | On | Off |
| Chat controls only | Off | Either |

If another mod has replaced the original Home view or the host layout is unfamiliar, Context Insight tries to register a separate tab. Disabling the mod restores the original controls.

### Moving from an installation with a different mod ID

Check the ID on the mod details page. If it is `posyra.context-insight`, import the new ZIP directly. Everywhere treats different IDs as separate mods. If an earlier copy of Context Insight has another ID, uninstall that copy first, keep its data and restart if prompted.

To keep your preferences and token counts, rename the previous folder under `mods-data` in the Everywhere user directory to `posyra.context-insight` before importing the ZIP. The default user directory is `.everywhere` in your home folder. If the destination exists, compare the contents before moving any files to avoid overwriting data.

## Follow a spike back to its source

- **Choose a date.** Compare tokens, requests and estimated cost over today, 7 days, 30 days or all time. The activity calendar has its own week range. Select a day to narrow the results. Dates and active hours use local time.
- **Open a chat.** Filter by purpose, model or tool. Search titles or models, include archived chats and sort the results. The layout button next to search switches between cards and a compact grouped list. Group the results by last active day, model or UTC workspace date. Optional folder search uses the relative path calculated from chat metadata without examining the file system. Select a card to open that conversation without changing its archive status.
- **Inspect a turn.** Expand the row below a reply and select a growth bar. Use the arrow keys on the timeline to move between requests and `⌘` or `Ctrl` plus the scroll wheel to zoom. Switch to turns to see the effect of compaction.
- **Compare prompts.** In the browser, group items by category, follow their send order or sort by size. Use **Diff** to compare the previous step or turn. Check file, command and tool activity, then inspect individual subagents and their reports.

Select the portrait on the chat title bar to open or collapse Context Insight on the right. It starts pinned. You can unpin or restore it from the Everywhere extensions menu. The composer ring opens a quick view of occupancy, the compaction threshold and recent growth. Voice input and the original send controls stay in place.

### Which skills and MCP servers did this chat use?

Open **Activity → References** or select a skill or MCP badge in the composer ring. The list covers loaded messages on the current branch, including steps before compaction. It excludes separate subagent chats and entries that only appeared in the available catalog.

- **Skills** are grouped by `SKILL.md` path. The list includes successful `read_file` reads and simple `cat` or `Get-Content` commands with one absolute path and a recorded successful exit. Scripts, pipes and variable expansions are skipped.
- **MCP servers** are grouped by their recorded identifiers. A short ID distinguishes servers with the same name. Older calls without a server ID appear under **Server not recorded** and do not increase the server count.
- Turning off **Show chat titles and content previews** leaves only counts here. Turning off **Tool statistics** hides the MCP card.

### History on the left, insights on the right

In a wide chat, keep [both sides open](docs/examples/shared-history.png) or [just the inspector](docs/examples/shared-insights.png). Drag each divider independently. Collapsing the inspector preserves the current page. Select `+` in the right sidebar, then **Context Insight** on the [sidebar start page](docs/examples/agent-launchers.png). This brings an open tab to the front or restores a closed one. You can also select the portrait. In a [narrow window](docs/examples/chat-compact.png), the tabs leave room for History and `+`.

Under **Mods → Context Insight → Settings**, you can disable automatic opening in Expanded mode or turn on **Lock the width of the Context Insight tab**. Choose 280–560 logical pixels. Switching tabs, collapsing the inspector or turning off the lock restores the right divider position saved by Everywhere.

### Attach a usage snapshot to a draft

Open **Overview** in the right sidebar and select **Attach usage to draft** on the Context card. The snapshot records usage, known capacity, estimated next input, loaded turns and request count. It omits chat text, titles, file names and model names. Chatlet 1.3 also displays this chip in the bubble.

Nothing is sent automatically. Remove the old attachment to take a fresh reading. Turn off **Allow local report export** to hide the button. Sent snapshots stay readable after the mod is disabled.

After switching branches, wait for the new reading before attaching, pinning or exporting. The inspector uses a local estimate when the last provider reading belongs to another branch and no matching request is available.

### Which assistant and tools are included?

Check the context limit below the starter cards. Estimates and the **Health** policy editor follow the assistant selected for this chat, even when two assistants use the same model. Changes to compaction or visual detail apply to every chat that uses that assistant.

Tool estimates use the host’s combined rules for the loaded branch. The inspector counts saved background completions and MCP image references. Image pixels count separately when a tool such as `view_image` supplies them. Mod attachments use saved fallback text, which can differ from the content supplied when sending.

[See the snapshot in the sidebar and draft](docs/examples/usage-attachment.png)

### Optional local shortcuts

In the chat settings, enable `Ctrl/⌘ + Shift + I` or the local `/context` command independently. Both are off by default. While idle, type `/context` alone in a new draft with no attachments or prompt selected. **Once the send icon changes to the mod logo**, submit to open the overview without adding a message. Add a space and `timeline`, `browse`, `activity`, `agents` or `health` for a specific tab. If commands are off or the original send icon is still visible, the text is handled as an ordinary message.

## Reading the numbers

| Metric | What it measures |
| --- | --- |
| Latest window | Provider usage when available. A matching successful record can restore a historical measurement. Compaction and pruning invalidate stale readings. |
| Next input | A reconstruction of the current branch, system instructions, tools, skills, summaries, messages and attachments. `≈` marks estimates. `—` means a reliable value is unavailable. |
| Cumulative usage | The sum of requests in scope. History can travel with many requests, so this number can exceed the window limit. Cache reads are part of input. Reasoning is part of output. |
| Active time and cumulative time | Active time merges overlapping intervals. Cumulative time includes the duration of each parallel request and tool run. |
| Estimated cost | USD estimates from the local price catalog, with coverage for priced requests. Missing prices stay unknown. Check your provider's invoice for actual charges. |

Composition uses visible content and the host tokenizer. Supported image estimates use the model and known preview dimensions. **Encrypted reasoning is never decrypted or counted by ciphertext length.** Reported reasoning usage takes precedence for generated output. Visible summaries are counted as text. Unassigned differences stay separate. Open **Health → Request details** to find failed attempts, auxiliary tasks and requests without a matching reply span. These records stay in cumulative usage.

**Calibrate tool exchanges** is on by default. When consecutive requests for one reply and model add only a tool exchange, the inspector uses the input difference and previous output to estimate extra overhead. The browser preserves the raw counts. Images, model changes and history removals rule out calibration for that exchange.

Home totals use the host's statistics. Cross-chat composition and skill and program rankings cover the requests analyzed and matched during the current run. Their coverage can change after restarting or selecting another date range.

## Controls and privacy

This independent community mod has no telemetry or network client. It reads `statistics.db`, session metadata from `chat-v2.db` and the cached `models-dev.json` price list in Everywhere’s data folders. After a manual export, the folder button asks the system file manager to open the report directory. Everywhere handles the optional shortcut.

Configure individual cards, chat surfaces, timeline defaults, warning thresholds, refresh intervals, colors and motion. Before screen sharing, turn off **Show chat titles and content previews**. The inspector retains model names, tool names and counts. The host's own chat messages remain visible.

- **Local analysis.** The mod reads host statistics, chat metadata and cached prices. It analyzes the loaded conversation in memory without archiving prompts, tool arguments, messages or ciphertext. The optional `prefix-counts.db` stores chat, assistant and model IDs plus prompt, skill and tool counts. Temporary chats are excluded.
- **Manual export.** The drawer writes `report.md` and `steps.csv` under `exports/` in the mod data directory. Chat and event labels are off by default. Check the statistics and tool names before sharing.
- **Assistant access.** The optional `describe_context` tool is enabled by default and follows host permissions. Its results enter the calling conversation and may be sent to the model. Sharing repeated file names requires a separate opt-in.

## Build from source

Builds use .NET 11 and `Everywhere.Modding.Sdk 1.0.0-beta.5`. CI generates a V2 repository index with the SDK’s `build-index` and checks it against the ZIP. The Linux build job attests the release archive. Windows and macOS verify the same file.

Copy `Everywhere.local.props.example` to `Everywhere.local.props`. Set `EverywhereHost` to the macOS application bundle or the folder containing `mod-host.json` on Windows or Linux. You can also pass it directly.

```sh
dotnet build ContextInsight.csproj -c Release -t:EverywherePack -warnaserror -p:EverywhereHost="/path/to/Everywhere"
```

With a local path configured, `./build.sh Release -t:EverywherePack -warnaserror` also works on macOS and Linux. The ZIP is written to `bin/Release/net11.0/`. Run `./proof.sh --dashboard --integration --bundle` to exercise synthetic conversations, rendering, mounting, unloading and the native app in an isolated profile. Screenshots go to `proof-out/`. Add `PROOF_ANIM=1` to exercise motion. Use `--examples` for bilingual drawer examples and `--integration --english` for the English chat window.

[Contributing](AGENTS.md)　/　[Release process](docs/releasing.md)　/　[Apache-2.0 license](LICENSE)

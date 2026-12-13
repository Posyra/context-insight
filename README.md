<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/intro-dark.png">
  <img src="docs/images/intro.png" width="100%" alt="The EveryWhere face and segmented context ring connected to a chat, a usage curve and an activity calendar">
</picture>

# Context Insight

By [Posyra](https://github.com/Posyra)　｜　English　/　[简体中文](README.zh-Hans.md)

**A context inspector for EveryWhere.** Find a day when usage jumped, open the chat responsible, then follow a single request back to the messages, tool results and attachments that filled its window.

[**Download the latest release**](https://github.com/Posyra/context-insight/releases/latest)　｜　[Changelog](CHANGELOG.md)　｜　[Build and test results](https://github.com/Posyra/context-insight/actions/workflows/release.yml)

## See it in action

Open a screenshot to follow a usage spike back to its source. After enabling the mod, browse the same examples offline in **Mods → Context Insight → Overview**. The screenshots use synthetic chats and usage records.

| [![Home with usage trends, an activity calendar and request health](docs/images/home.png)](docs/images/home.png) | [![Expanded reply and context breakdown in the chat window](docs/images/chat.png)](docs/images/chat.png) |
| --- | --- |
| **Home**　Compare 30 days of usage and cache reuse. Pick a day to find its chats. | **In chat**　Expand a reply to find which tool call made the context grow. |
| [![Timeline, changes after compaction and file activity](docs/images/requests.png)](docs/images/requests.png) | [![Dark theme with tool rankings, subagents and usage diagnostics](docs/images/activity.png)](docs/images/activity.png) |
| **Request comparison**　See what compaction removed and which summary replaced it. | **Tools and agents**　Compare a subagent’s own usage with its report to the parent chat. |

## Install and choose a home page

1. Download `posyra.context-insight-X.Y.Z.zip` under **Assets** in the [latest release](https://github.com/Posyra/context-insight/releases/latest). Windows, macOS and Linux use the same ZIP. The `.sha256` file is for [verification](docs/releasing.md#verify-a-download). The **Source code** archives are for developers.
2. Open **Mods → … → Import package (.zip)** in EveryWhere. Select the downloaded ZIP without unpacking it.
3. Enable **Context Insight**. The dashboard opens under the existing **Home** name and icon.
4. Use the settings button at the top of the dashboard or **Mods → Context Insight → Settings**. The chat controls work independently of the dashboard.

| Preferred layout | Enable the dashboard | Use Context Insight as Home |
| --- | --- | --- |
| Statistics on Home (default) | On | On |
| Original Home and a separate Context Insight tab | On | Off |
| Chat controls only | Off | Either |

If another mod has replaced the original Home view or the host layout is unfamiliar, Context Insight tries to register a separate tab. Disabling the mod restores the original controls.

### Moving from an installation with a different mod ID

Check the ID on the mod details page. If it is `posyra.context-insight`, import the new ZIP directly. EveryWhere treats different IDs as separate mods. If an earlier copy of Context Insight has another ID, uninstall that copy first, keep its data and restart if prompted.

To keep your preferences and token counts, rename the previous folder under `mods-data` in the EveryWhere user directory to `posyra.context-insight` before importing the ZIP. The default user directory is `.everywhere` in your home folder. If the destination exists, compare the contents before moving any files to avoid overwriting data.

## Follow a spike back to its source

- **Choose a date.** Compare tokens, requests and estimated cost over today, 7 days, 30 days or all time. The activity calendar has its own week range. Select a day to narrow the results. Dates and active hours use local time.
- **Open a chat.** Filter by purpose, model or tool. Search titles or models, include archived chats and sort the results. The layout button next to search switches between cards and a compact grouped list. Group the results by last active day, model or UTC workspace date. Optional folder search uses the relative path calculated from chat metadata without examining the file system. Select a card to open that conversation without changing its archive status.
- **Inspect a turn.** Expand the row below a reply and select a growth bar. Use the arrow keys on the timeline to move between requests and `⌘` or `Ctrl` plus the scroll wheel to zoom. Switch to turns to see the effect of compaction.
- **Compare prompts.** In the browser, group items by category, follow their send order or sort by size. Use **Diff** to compare the previous step or turn. Check file, command and tool activity, then inspect individual subagents and their reports.

The ring-shaped face at the top left of the chat opens the inspector. Select History to switch panes, or press the active button again to close the drawer. The composer ring opens a quick view of occupancy, the compaction threshold and recent growth. Voice input and the original send controls stay in place.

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

Configure individual cards, chat surfaces, timeline defaults, warning thresholds, refresh intervals, colors and motion. Before screen sharing, turn off **Show chat titles and content previews**. The inspector retains model names, tool names and counts. The host's own chat messages remain visible.

- **Local analysis.** The mod reads host statistics, chat metadata and cached prices. It analyzes the loaded conversation in memory without archiving prompts, tool arguments, messages or ciphertext. The optional `prefix-counts.db` stores chat and model IDs plus prompt, skill and tool counts. Temporary chats are excluded.
- **Manual export.** The drawer writes `report.md` and `steps.csv` under `exports/` in the mod data directory. Chat and event labels are off by default. Check the statistics and tool names before sharing.
- **Assistant access.** The optional `describe_context` tool is enabled by default and follows host permissions. Its results enter the calling conversation and may be sent to the model. Sharing repeated file names requires a separate opt-in.

## Build from source

Use .NET 11 SDK and a compatible EveryWhere desktop build. The manifest targets `1.0.0-canary.20261211.38` through `1.0.0`. Copy `Everywhere.local.props.example` to `Everywhere.local.props` and point `EverywhereHost` at the macOS application bundle or the directory containing `mod-host.json` on Windows or Linux. You can also pass the path directly.

```sh
dotnet build ContextInsight.csproj -c Release -t:EverywherePack -warnaserror -p:EverywhereHost="/path/to/Everywhere"
```

With a local path configured, `./build.sh Release -t:EverywherePack -warnaserror` also works on macOS and Linux. The ZIP is written to `bin/Release/net11.0/`. Run `./proof.sh --dashboard --integration --bundle` to exercise synthetic conversations, rendering, mounting, unloading and the native app in an isolated profile. Screenshots go to `proof-out/`. Add `PROOF_ANIM=1` to exercise motion. Use `--examples` for bilingual drawer examples and `--integration --english` for the English chat window.

[Contributing](AGENTS.md)　/　[Release process](docs/releasing.md)　/　[Apache-2.0 license](LICENSE)

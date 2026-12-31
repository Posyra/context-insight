# Context Insight

By [Posyra](https://github.com/Posyra)

**Follow a point on the calendar to one request.** Start with a change in Everywhere usage, open a conversation and see how much space its messages, tool results and attachments took up.

Once enabled, select a screenshot above to enlarge it. Use left and right arrows to browse and `Esc` to return. All four examples use sample data and work offline.

Use Everywhere Canary 46 (`1.0.0-canary.20261231.46`) or a later 1.x build. Enable the bundled `everywhere.api` 1.2 or newer within 1.x. Keep 1.4.0 on Canary 42 or 43. On Canary 44 or 45, keep 1.5.0.

Each mod works on its own. For all three integrations on Canary 46, use Context Insight 1.6.0, Framelet 1.8.0 and Chatlet 1.4.0 together.

## Get started

1. **Home** shows usage trends, an activity calendar, models and tools. Pick a date, search for a chat and select its card to open it.
2. **In chat**, select the title bar portrait to open or collapse the inspector on the right. Manage its pin in the extensions menu. Select `+` in the right sidebar and choose **Context Insight** to return to an open tab or restore a closed one. The composer ring shows occupancy and recent growth.
3. **Below a reply**, expand the summary and select a bar to locate a request. Compare the previous step or turn in the browser. Inspect file operations, commands and individual subagents.
4. **Activity → References** groups skill reads and MCP calls on the loaded branch, including steps before compaction. Expand a skill or server to see paths, tools and outcomes. Select an entry to locate it on the timeline. Disable content previews to show counts only or turn off tool statistics to hide the MCP card.
5. **Agents** groups follow-ups with the same subagent on one card for the selected branch. **Open agent chat** shows its read-only conversation in the native **Subagents** tab, preserving your main chat and draft. Turning off content previews also hides this shortcut.

Each agent has its own context window. Background receipts and stop requests do not count as reports. Completed replies count once when they reach the parent. The session ledger includes recorded child requests. **Partial** means some messages have yet to load.

Click anywhere on a chat card to open it. Cards highlight at the edges without popups. Pause over a chart for exact figures. Scrolling dismisses chart details and postpones background updates until you stop.

Wide windows can show History on the left and Context Insight on the right. In compact windows the inspector floats over the chat. In settings you can turn off automatic opening in Expanded mode or lock just the inspector’s width.

The original Everywhere support card sits below the Home header. Star and Sponsor use the host’s own actions. Dismiss the card with its close button and Everywhere remembers the choice, including when you return to the original Home.

## Attach a usage snapshot to a draft

Open **Overview** in the right sidebar and select **Attach usage to draft** on the Context card. The snapshot records usage, known capacity, estimated next input, loaded turns and request count. It omits chat text, titles, file names and model names. Chatlet 1.3 also displays this chip in the bubble.

Nothing is sent automatically. Remove the old attachment to take a fresh reading. Turn off **Allow local report export** to hide the button. Sent snapshots stay readable after the mod is disabled.

After switching branches, wait for the new reading before attaching, pinning or exporting. A local estimate fills in when the provider reading belongs to another branch and no matching request is available.

## Assistant settings and estimates

Check the context limit below the starter cards. Estimates and the **Health** policy editor follow the assistant selected for this chat. Changes to compaction or visual detail apply to every chat that uses that assistant.

Tool estimates use the host’s combined rules for the loaded branch. They include saved background completions and MCP image references. Pixels count separately when a tool such as `view_image` supplies them. Mod attachments use saved fallback text, which can differ from the content supplied when sending.

## Inside Chatlet

In Chatlet 1.2 or later, click the meter at the lower right of the composer to open the inspector in place. Return to your draft with **Back to chat**. Enable local commands and try `/context timeline` without attachments or a strategy. Check for recognition before submitting. Disable **Show insights in Chatlet** to remove this entry. Framelet 1.5 or later can also pin the reading, capacity and source without copying conversation text or changing the clipboard.

## Customize the layout

Turn off **Use Context Insight as Home** to keep the original Home and use a separate tab. Turn off **Enable the dashboard** to keep just the chat surfaces. The drawer, composer ring, reply summaries, charts and animations have independent settings.

The `Ctrl/⌘ + Shift + I` shortcut and local `/context` command are opt-in. After enabling commands, type `/context` alone. Submit only once the send button shows the mod logo to open the inspector locally. The original icon means a normal send.

## Read the numbers

The latest window, projected next input and cumulative usage have different scopes. Input includes cached tokens and output includes reasoning. The inspector estimates composition from visible content, never from the length of encrypted reasoning. Unassigned differences stay separate. `≈` marks estimates and `—` indicates missing data. Only requests with a local price contribute to estimated cost. Cross-chat composition, skills and programs cover records analyzed during this run.

## Privacy and export

The mod reads local statistics and chat metadata. You can disable count caching and content previews. Use the drawer to export Markdown and CSV. Chat and event labels are off by default. The optional `describe_context` tool follows host permissions and puts its report in the calling conversation. File name sharing is off by default.

This independent community mod has no telemetry or network client. It reads `statistics.db`, session metadata from `chat-v2.db` and the cached `models-dev.json` price list in Everywhere’s data folders. After a manual export, the folder button asks the system file manager to open the report directory. Everywhere handles the optional shortcut.

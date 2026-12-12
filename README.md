# Context Insight

See what your agent is carrying, where it came from and what it cost. Version `1.0.0` targets Everywhere `1.0.0-canary.20261211.38`. It follows and extends [dsh-context](https://github.com/bowenliang123/dsh-context).

## Five entry points

- **Chat drawer** (the ring icon in the title bar). Six tabs: Overview, Timeline, Browse, Activity, Fleet and Health.
- **Composer ring.** The outer track is window occupancy, the inner ring is the composition. Its flyout shows the current context, the last 20 steps and activity counts.
- **Under each reply.** A one-line summary of the turn that expands into per-step growth and usage.
- **Main window → Context Insight.** Totals across conversations: KPIs, seven-day usage, an activity heatmap, token and timing rings, rankings by purpose, model and tool, and searchable session cards that open the chat.
- **`describe_context` tool.** The assistant can read its own context report.

## Drawer tabs

- **Overview.** The current context drawn against the whole model window, insights worth acting on, session counters, token stats and timing stats.
- **Timeline.** One stacked bar per model request. Step or turn, total or delta, with a curve for duration, throughput or cache hit rate, event flags and a turn ruler. Pin a bar to read actual usage, time to first token and cost.
- **Browse.** Open the current prompt or any earlier request and expand each category down to the text of an item: prompt sections, tool schemas with their source, messages, reasoning, tool arguments and results. Badges show the difference from the previous step or turn. DNA mode lists everything in prompt order.
- **Activity.** Context events, file activity with line counts, command executions, tools ranked by calls or by context cost, and web access.
- **Fleet.** The main agent and every subagent with context size, composition, usage and final report.
- **Health.** Measurement source, estimate coverage, the session ledger and the assistant's context policy.

## How numbers are produced

Window occupancy is the provider-reported value of the latest request. The category split is a local estimate: the mod replays the branch the way the host assembles a request and counts tokens with the host tokenizer (o200k_base). Image pixels and request framing are excluded. Estimates carry a ≈ sign and are shown next to actual values. Costs are estimated per request from the local models.dev catalog; your provider's bill is authoritative.

## Data and privacy

Everything is computed locally and nothing is sent anywhere. The mod reads `db/statistics.db` (counts), the titles and flags in `db/chat-v2.db` (never message payloads) and `models-dev.json` from the cache directory, all read-only. It writes only to its own data directory: `settings.json`, `prefix-counts.db` (token counts of the prompt and tool definitions) and the reports you export. Prompts, messages and tool output are shown from memory and never stored.

## Build

With the .NET 11 SDK: `./build.sh Release -t:EverywherePack` creates the package and `./proof.sh [--dashboard] [--integration]` runs the logic checks and renders every surface to PNG. Apache-2.0.
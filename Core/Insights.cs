using System.Collections.Immutable;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Core;

internal enum Severity { Info, Good, Warn, Critical }

/// <summary>A short, actionable reading derived from the numbers. <c>Target</c> names the view that explains it.</summary>
internal sealed record Insight(Severity Severity, string Title, string Detail, string? Target = null);

internal static class InsightRules
{
    public static ImmutableArray<Insight> Evaluate(SessionAnalysis a, WindowInsight w, int warningPercent, WindowReading? reading = null)
    {
        var list = new List<Insight>();
        var cur = a.Current;
        var total = cur.Total;

        reading ??= WindowReading.Resolve(a, w);
        if (reading is { Used: > 0, Capacity: > 0 })
        {
            var ratio = (double)reading.Used / reading.Capacity.Value;
            var threshold = (w.CompressionPercent ?? 80) / 100d;
            if (ratio >= threshold)
                list.Add(new(Severity.Critical, Tr.Of("已到自动压缩线", "Compaction threshold reached"),
                    Tr.Of($"窗口占用 {ratio:P1}，下一次请求可能触发自动压缩。", $"The window is {ratio:P1} full. The next request may trigger automatic compaction."), "overview"));
            else if (ratio >= warningPercent / 100d)
                list.Add(new(Severity.Warn, Tr.Of("窗口占用偏高", "Window is filling up"),
                    Tr.Of($"已用 {ratio:P1}，距自动压缩线还有 {(long)(reading.Capacity.Value * threshold - reading.Used):N0} 词元。",
                        $"{ratio:P1} used; {(long)(reading.Capacity.Value * threshold - reading.Used):N0} tokens remain before automatic compaction."), "overview"));
        }

        if (total > 4000)
        {
            var top = Cats.All.OrderByDescending(c => cur[c]).First();
            var share = cur.Share(top);
            if (share >= 0.5 && top is Cat.ToolResults or Cat.Tools or Cat.Injected or Cat.Skills or Cat.Media or Cat.Summary or Cat.Attachments or Cat.AgentResults)
            {
                var detail = top == Cat.ToolResults && a.ItemsAt(a.Head).Where(i => i.Cat == Cat.ToolResults).GroupBy(i => i.Title)
                    .Select(g => new { Name = g.Key, Calls = g.Count(), ResultTokens = g.Sum(i => (long)i.Tokens) })
                    .MaxBy(t => t.ResultTokens) is { ResultTokens: > 0 } heavy
                    ? Tr.Of($"其中 {heavy.Name} 的 {heavy.Calls} 次调用累计返回约 {heavy.ResultTokens:N0} 词元。",
                        heavy.Calls == 1 ? $"One {heavy.Name} call returned about {heavy.ResultTokens:N0} tokens." :
                        $"{heavy.Name} returned about {heavy.ResultTokens:N0} tokens across {heavy.Calls} calls.")
                    : Tr.Of("可在浏览器页展开该类别，查看最大的条目。", "Open the browser tab to see its largest items.");
                list.Add(new(Severity.Info, Tr.Of($"{Tr.Name(top)}占下次预计输入的 {share:P0}", $"{Tr.Name(top)} take {share:P0} of the projected input"), detail, "browser"));
            }
            var biggest = a.ItemsAt(a.Head).Where(i => i.NodeId is not null).MaxBy(i => i.Tokens);
            if (biggest is not null && w.Capacity is > 0 && biggest.Tokens >= w.Capacity.Value * 0.08)
                list.Add(new(Severity.Warn, Tr.Of("存在超大单条内容", "One item is very large"),
                    Tr.Of($"{biggest.Title}（{Tr.Name(biggest.Cat)}）约 {biggest.Tokens:N0} 词元，占窗口 {(double)biggest.Tokens / w.Capacity.Value:P1}。",
                        $"{biggest.Title} ({Tr.Name(biggest.Cat)}) is about {biggest.Tokens:N0} tokens, {(double)biggest.Tokens / w.Capacity.Value:P1} of the window."), "browser"));
        }

        var measured = a.Steps.Where(s => s.Actual?.CacheRatio is not null && s.Actual.Input > 8000).TakeLast(6).ToArray();
        if (measured.Length >= 3)
        {
            var hit = measured.Sum(s => (double)s.Actual!.Cached!.Value) / measured.Sum(s => s.Actual!.Input!.Value);
            if (hit < 0.4)
                list.Add(new(Severity.Warn, Tr.Of("近期缓存命中偏低", "Recent cache hits are low"),
                    Tr.Of($"最近 {measured.Length} 次请求平均命中 {hit:P0}。切换模型、修改系统提示或工具集会让前缀缓存失效。",
                        $"The last {measured.Length} requests averaged {hit:P0}. Switching models or changing the prompt or tools resets the prefix cache."), "timeline"));
            else if (hit >= 0.9)
                list.Add(new(Severity.Good, Tr.Of("缓存复用良好", "Cache reuse is healthy"),
                    Tr.Of($"最近 {measured.Length} 次请求平均命中 {hit:P0}。", $"The last {measured.Length} requests averaged {hit:P0}."), "timeline"));
        }

        if (a.ToolCalls >= 5 && a.FailedTools * 5 >= a.ToolCalls)
            list.Add(new(Severity.Warn, Tr.Of("工具失败率偏高", "Many tool calls fail"),
                Tr.Of($"{a.ToolCalls} 次调用中有 {a.FailedTools} 次失败。失败的调用同样占用上下文。", $"{a.FailedTools} of {a.ToolCalls} calls failed. Failed calls still occupy context."), "activity"));

        var reread = a.Files.Where(f => f.Reads >= 3).OrderByDescending(f => f.Reads).FirstOrDefault();
        if (reread is not null)
            list.Add(new(Severity.Info, Tr.Of("同一文件被重复读取", "A file is read repeatedly"),
                Tr.Of($"{reread.Name} 已读取 {reread.Reads} 次，可在活动页对照读取记录，确认是否仍需重复加载。", $"{reread.Name} was read {reread.Reads} times; check the activity log before reading it again."), "activity"));

        var compactions = a.Events.Count(e => e.Kind == EventKind.Compaction);
        if (compactions >= 2)
            list.Add(new(Severity.Info, Tr.Of($"本会话已压缩 {compactions} 次", $"Compacted {compactions} times"),
                Tr.Of("多次压缩后早期细节只保留在摘要中，长任务可考虑拆分到新会话或子代理。", "After repeated compaction early details survive only in summaries. Consider a new chat or subagents for long tasks."), "timeline"));

        if (a.Coverage.Unloaded > 0)
            list.Add(new(Severity.Info, Tr.Of("部分历史尚未加载", "Some history is not loaded"),
                Tr.Of($"有 {a.Coverage.Unloaded} 个节点的正文未加载，估算未包含它们。向上滚动聊天记录即可加载。", $"{a.Coverage.Unloaded} nodes are not loaded and are excluded from estimates. Scroll the chat to load them."), "diagnostics"));

        if (a.Coverage.AttachmentPlaceholders > 0)
            list.Add(new(Severity.Warn, Tr.Of("文本附件只有占位符", "Text attachment placeholder"),
                Tr.Of($"宿主构建请求时有 {a.Coverage.AttachmentPlaceholders} 个文本附件只包含类型名。重要内容请直接粘贴到消息中。",
                    $"The host projected only the type name for {a.Coverage.AttachmentPlaceholders} text attachments. Paste important text directly into the message."), "browser"));

        if (a.Coverage.ProtectedBlocks > 0)
            list.Add(new(Severity.Info, Tr.Of("包含受保护的推理", "Protected reasoning present"),
                Tr.Of($"{a.Coverage.ProtectedBlocks} 个片段只计可见文字。推理输出优先采用服务商上报，回传占用仅在输入差额内估算。",
                    $"{a.Coverage.ProtectedBlocks} blocks have protected state. Generated reasoning uses reported usage. Replay estimates are bounded by the input gap."), "diagnostics"));
        var last = a.Steps.LastOrDefault(s => s.Actual?.Input is > 2000);
        if (last is not null && last.Context.Total > 0)
        {
            var drift = (double)last.Context.Total / last.Actual!.Input!.Value;
            if (drift is < 0.7 or > 1.35)
                list.Add(new(Severity.Info, Tr.Of("估算与实际用量存在偏差", "Estimates differ from actual usage"),
                    Tr.Of($"最近一步估算 {last.Context.Total:N0}，服务商上报 {last.Actual.Input.Value:N0}。差异可能来自分词、请求封装、未加载内容或不可见数据。",
                        $"The last step estimated {last.Context.Total:N0} against {last.Actual.Input.Value:N0} reported. Tokenization, request framing, unloaded or opaque data can cause differences."), "diagnostics"));
        }
        return [.. list.OrderByDescending(i => i.Severity == Severity.Critical).ThenByDescending(i => i.Severity == Severity.Warn)];
    }
}

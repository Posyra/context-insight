using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Everywhere.Chat;
using Everywhere.I18N;
using Everywhere.Modding.Abstractions;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Services;

// An explicit snapshot, never a link back to a live conversation. Keep the payload
// independent of chat IDs, titles, provider names, tools, paths and message content.
internal sealed record UsagePayload(long Used, long? Capacity, long EstimatedNextInput, bool Reported, int Turns, int Requests);

[JsonSerializable(typeof(UsagePayload))]
internal sealed partial class UsageJson : JsonSerializerContext;

internal sealed class UsageAttachment : ModAttachmentHandler<UsagePayload>
{
    public override string LocalTypeId => "usage";
    protected override JsonSerializerOptions SerializerOptions => UsageJson.Default.Options;

    public ModAttachment Snapshot(IModContext context, SessionSnapshot session)
    {
        var reading = session.Reading;
        var data = new UsagePayload(reading.Used, reading.Capacity, reading.NextEstimate, reading.IsReported,
            session.Analysis.Turns.Length, session.Analysis.Steps.Length);
        var amount = data.Capacity is > 0 ? $"{data.Used} / {data.Capacity}" : $"{data.Used}";
        var source = data.Reported ? Tr.Of("上次请求上报", "last reported request") : Tr.Of("估算", "estimate");
        var summary = Tr.Of(
            $"上下文用量快照（{source}）\n已用 {amount} 词元，预计下次输入约 {data.EstimatedNextInput} 词元。\n已加载 {data.Turns} 轮，{data.Requests} 次请求。",
            $"Context snapshot ({source})\nUsed {amount} tokens. Estimated next input is {data.EstimatedNextInput} tokens.\nLoaded {data.Turns} turns and {data.Requests} requests.");
        return Create(context, new DirectLocaleKey(Caption(data)), TablerIconKind.ChartDonut, data, summary,
            deduplicationKey: "usage-snapshot");
    }

    private static string Caption(UsagePayload data) => Tr.Of("用量 ", "Usage ") + (data.Reported ? "" : "≈") + Fmt.Tokens(data.Used);

    protected override Control? CreateContent(ModAttachment attachment, UsagePayload payload, ModAttachmentViewContext viewContext)
    {
        if (attachment.PayloadVersion != CurrentPayloadVersion || payload.Used < 0 || payload.Capacity < 0) return null;
        var label = new TextBlock
        {
            Text = Caption(payload), FontSize = 12, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        return Kit.Row(5, new TablerIcon { Kind = TablerIconKind.ChartDonut, Size = 15 }, label).Named("UsageChip");
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Statistics;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;

namespace Posyra.ContextInsight.Proof;

internal static class RequestLedgerChecks
{
    public static async Task RunAsync(SessionSnapshot snapshot, string output, Action<bool, string> check)
    {
        var analysis = snapshot.Analysis;
        var first = analysis.Steps[0];
        var records = new List<RequestInsight>();
        var calls = new List<TimelineEvent>();
        void Record(Guid? node, TimelineOutcome outcome, StatisticsModelInvocationPurpose purpose = StatisticsModelInvocationPurpose.ChatResponse,
            Guid? invocation = null, Guid? origin = null)
        {
            var id = invocation ?? Guid.NewGuid();
            var time = first.Started.AddMinutes(records.Count);
            var tokens = outcome is TimelineOutcome.Running or TimelineOutcome.Canceled
                ? new UsageTotals(null, null, null, null, null, null) : new(15500, 12900, 507, 205, 16007, 3);
            records.Add(new(node, Scenario.Model, time, tokens) { InvocationId = id, Purpose = purpose,
                OriginChatId = origin ?? analysis.ChatId, Succeeded = outcome == TimelineOutcome.Succeeded });
            calls.Add(new(id.ToString(), TimelineLane.Model, node, id, time, outcome == TimelineOutcome.Running ? null : time.AddSeconds(6), outcome));
        }
        Record(first.NodeId, TimelineOutcome.Failed);
        Record(first.NodeId, TimelineOutcome.Canceled);
        Record(Guid.NewGuid(), TimelineOutcome.Succeeded);
        Record(null, TimelineOutcome.Succeeded);
        Record(first.NodeId, TimelineOutcome.Running);
        Record(first.NodeId, TimelineOutcome.Succeeded);
        Record(first.NodeId, TimelineOutcome.Succeeded, origin: Guid.NewGuid());
        Record(first.NodeId, TimelineOutcome.Succeeded, StatisticsModelInvocationPurpose.ToolApproval);
        Record(first.NodeId, TimelineOutcome.Succeeded, invocation: first.Actual!.InvocationId);
        var history = snapshot.History! with { Requests = records, Calls = records.Count, Timeline = new(calls) };
        var rows = RequestLedger.Read(analysis, history);
        check(rows.Select(r => r.Link).SequenceEqual([RequestLink.Step, RequestLink.Auxiliary, RequestLink.Agent, RequestLink.MissingSpan,
            RequestLink.Unfinished, RequestLink.MissingNode, RequestLink.OutsideBranch, RequestLink.Attempt, RequestLink.Attempt]) &&
            rows.Sum(r => r.Request.Tokens.Total ?? 0) == records.Sum(c => c.Tokens.Total ?? 0) &&
            RequestLedger.Read(analysis, history with { ChatId = Guid.NewGuid() }).Length == 0,
            "each ledger row has a single explanation even with missing spans, attempts, agents and approvals");
        var engine = new SessionEngine(new(), output);
        var selected = -1;
        engine.InspectStepRequested += step => selected = step;
        var motion = Anim.Enabled;
        Anim.Enabled = false;
        var list = new RequestList(engine);
        var frame = new Border { Child = Kit.Scroll(list.Root), Padding = new Thickness(8) }.Bind(Border.BackgroundProperty, K.Window);
        var window = new Window { Content = frame, Width = 284, Height = 806 };
        IEnumerable<T> Find<T>(string id) where T : Control => list.Root.GetVisualDescendants().OfType<T>()
            .Where(c => AutomationProperties.GetAutomationId(c) == "ContextInsight." + id);
        void Press(string id)
        {
            Find<Border>(id).Single().RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            window.UpdateLayout();
        }
        int Count() => Find<StackPanel>("LedgerRows").Single().Children.Count;
        try
        {
            list.Update(analysis, history);
            window.Show();
            window.UpdateLayout();
            check(!Find<StackPanel>("LedgerRows").Any(), "request details stay unmaterialized until opened");
            Press("RequestListToggle");
            using var bitmap = new RenderTargetBitmap(new PixelSize(284, 806), new Vector(96, 96));
            bitmap.Render(frame);
            bitmap.Save(Path.Combine(output, "ledger.png"), PngBitmapEncoderOptions.Default);
            Press("GoToLedgerStep");
            check(selected == first.Index && Count() == 9, "only an exact request can navigate to its corresponding step");
            Press("RequestsUnlinked");
            check(Count() == 6 && !Find<Border>("GoToLedgerStep").Any(), "unlinked requests have no misleading navigation action");
            Press("RequestsRelated");
            check(Count() == 2, "subagent and auxiliary calls are independently inspectable");
            Press("RequestsFailed");
            check(Count() == 2, "failed and canceled calls exclude unfinished records");
            engine.Settings.ShowRequestList = false;
            list.Update(analysis, history);
            check(!list.Root.IsVisible && !Find<StackPanel>("LedgerRows").Any(), "turning request details off releases the expanded list");
        }
        finally { window.Close(); Anim.Enabled = motion; await engine.StopAsync(); }
    }
}

using Everywhere.Harness;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Tools;

namespace Posyra.ContextInsight.Proof;

internal static class ReportChecks
{
    public static async Task RunAsync(SessionSnapshot source, string profile, Action<bool, string> check)
    {
        const string marker = "private-label";
        var a = source.Analysis;
        var read = new FileOp(FileUse.Read, "read_file", 1, 0, DateTimeOffset.Now, true, 0, 0, null);
        var first = a.Steps[0];
        a = a with
        {
            Events = [new(EventKind.Steer, DateTimeOffset.UtcNow, 0, 0, marker, "private-detail", null, null)],
            Steps = a.Steps.SetItem(0, first with { Actual = first.Actual! with { Model = "\t  =cmd,\"test\"\r\n" } }),
            Files = [new(@"C:\private-path\repeated.txt", [read, read])],
            Items = [new("item", Cat.User, ItemKind.UserText, marker, marker, 55, true, 0, 1, null, 0, null, null, null,
                () => throw new InvalidOperationException("No export may invoke a content loader"))]
        };
        var snapshot = source with { Analysis = a, Title = marker + "\n![private](local)" };
        var settings = new InsightSettings();
        var folder = await SessionReport.WriteAsync(profile, snapshot, settings, default);
        var markdown = await File.ReadAllTextAsync(Path.Combine(folder!, "report.md"));
        var csv = await File.ReadAllTextAsync(Path.Combine(folder!, "steps.csv"));
        check(!markdown.Contains(marker) && !markdown.Contains("private-path") && !markdown.Contains("private-detail") &&
            markdown.Contains(Tr.Of("上下文组成", "Context composition")) && csv.Split('\n').Length == a.Head + 2 &&
            csv.Contains("\"'=cmd,\"\"test\"\"\"") && csv.Contains("GeneratedResidual") && csv.Contains("UsdCost"),
            "default export omits private labels, preserves numeric rows and quotes spreadsheet-sensitive model names");
        settings.IncludeReportLabels = true;
        settings.ShowCostEstimates = false;
        var second = await SessionReport.WriteAsync(profile, snapshot, settings, default);
        var titled = await File.ReadAllTextAsync(Path.Combine(second!, "report.md"));
        check(folder != second && File.Exists(Path.Combine(folder!, "report.md")) && titled.Contains(marker) && !titled.Contains("![private]") &&
            !titled.Contains("private-detail") && !titled.Contains('$') && !File.ReadAllText(Path.Combine(second!, "steps.csv")).Contains("UsdCost"),
            "explicit labels are escaped, disabled costs are absent and subsequent exports never replace older reports");
        var report = InspectContextPlugin.Describe(a, source.History, ContextUsageSnapshot.NotMeasured, 5, settings);
        check(report.Contains("Estimated composition") && report.Contains("Ledger") && !report.Contains("repeated.txt") && !report.Contains(marker),
            "the assistant report uses the same ledger reading and excludes file names by default");
        settings.AllowAssistantFileNames = true;
        var optIn = InspectContextPlugin.Describe(a, source.History, ContextUsageSnapshot.NotMeasured, 5, settings);
        check(optIn.Contains("repeated.txt") && !optIn.Contains("private-path"), "assistant file summaries require opt-in and never include parent paths");
        settings.AllowContentPreview = false;
        check(!InspectContextPlugin.Describe(a, source.History, ContextUsageSnapshot.NotMeasured, 5, settings).Contains("repeated.txt") &&
            !SessionReport.Markdown(snapshot, ReportOptions.From(settings)).Contains(marker),
            "disabling previews takes priority over both label preferences");
        settings.AllowReportExport = false;
        check(await SessionReport.WriteAsync(profile, snapshot, settings, default) is null, "export permission is enforced at the write boundary");
        settings.AllowReportExport = true;
        check(await SessionReport.WriteAsync(profile, snapshot, settings, default, () => false) is null &&
            Directory.GetDirectories(Path.Combine(profile, "exports")).Length == 2,
            "switching branches before publication discards the staged report and both output files");
        try { await SessionReport.WriteAsync(profile, snapshot, settings, new CancellationToken(true)); check(false, "canceled export"); }
        catch (OperationCanceledException)
        {
            check(Directory.GetDirectories(Path.Combine(profile, "exports")).Length == 2, "canceling an export leaves no incomplete folder");
        }
    }
}

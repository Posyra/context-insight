using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class ActivityIndexChecks
{
    public static void Run(SessionAnalysis raw, Action<bool, string> check)
    {
        var scope = new ActivityIndex.Scope(true, true);
        var index = new ActivityIndex();
        index.Configure(scope);
        var chat = Guid.NewGuid();
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(now.Date);
        var analysis = Sample(chat, now, raw);
        var first = ActivityIndex.Prepare(analysis, false, scope)!;
        check(ActivityIndex.Prepare(analysis, true, scope) is null && ActivityIndex.Prepare(analysis, false, default) is null &&
            first.Entries.All(e => e.Name is "release" or "dotnet" or "git" or "before") && first.Entries.Length == 4,
            "observations exclude temporary chats, paths, raw commands and disabled scopes");
        index.Update(first);
        var version = index.Version;
        index.Update(ActivityIndex.Prepare(analysis with { At = now.AddSeconds(1) }, false, scope));
        var current = Day(chat, today);
        var ranks = index.Rank(current, default);
        check(index.Version == version && ranks is { Chats: 1, Partial: 1, Skills.Length: 1, Programs.Length: 2 } &&
            ranks.Programs.First().Calls == 2 && current.Chats[0].Skills.SetEquals(["release"]) && current.Chats[0].Programs.SetEquals(["git", "dotnet"]),
            "replaying a branch replaces its activity, with no double counting on refresh");
        check(index.Rank(Day(chat, today.AddDays(-1)), default).Programs.Single().Name == "before" &&
            index.Rank(Day(Guid.NewGuid(), today), default).Chats == 0,
            "observed program filters honor event dates and ignore deleted or unrelated chats");
        index.Configure(new(false, true));
        index.Update(first);
        var hidden = index.Rank(Day(chat, today), default);
        check(hidden.Skills.IsEmpty && hidden.Programs.Length == 2,
            "disabling one activity type purges its entries and rejects late results");
        index.Configure(default);
        index.Configure(scope);
        check(index.Rank(Day(chat, today), default).Chats == 0, "disabling content previews clears the in-memory rankings");
        index.Update(first);
        for (var i = 0; i < ActivityIndex.ChatLimit; i++) index.Update(first with { ChatId = Guid.NewGuid(), At = now.AddSeconds(i + 1) });
        check(index.Rank(Day(chat, today), default).Chats == 0, "the visited-chat index evicts its oldest snapshot at the memory limit");
    }

    public static SessionAnalysis Sample(Guid id, DateTimeOffset now, SessionAnalysis? raw = null) => (raw ?? SessionAnalysis.Empty(id)) with
    {
        ChatId = id, Revision = 1, At = now, Coverage = new(6, 1, 0, 0, false),
        Events = [new(EventKind.SkillLoad, now, 1, 0, "release", "private/path/SKILL.md", 200, null),
            new(EventKind.SkillLoad, now, 1, 0, "private/path", null, null, null)],
        Commands = [new("dotnet test -f private", null, "shell", 1, 0, now, 1, 0, true, false, ["dotnet", "git", "git"], null),
            new("before", null, "shell", 0, 0, now.AddDays(-1), 1, 0, true, false, ["before"], null)]
    };

    private static GlobalStats Day(Guid id, DateOnly day) => new()
    {
        Chats = [new(id, "example", DateTimeOffset.Now, false, false)], Query = new(DashboardRange.Today, day, day, 18)
    };
}

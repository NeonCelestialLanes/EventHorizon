using EventHorizon.Models;
using EventHorizon.Persistence;

namespace EventHorizon.Hosting;

internal static class SchedulePlan
{
    public static int AddMissing(EventDocument ev)
    {
        var usedScripts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var activity in ev.Schedule)
        {
            if (!string.IsNullOrWhiteSpace(activity.ScriptId))
                usedScripts.Add(activity.ScriptId);
        }
        var blocks = new List<Block>();

        foreach (var script in Roots(ev, ScriptCategory.Welcome))
            blocks.Add(ScriptBlock(script, ActivityCategory.Welcome, 15));

        foreach (var dj in ev.Djs.Where(dj => !string.IsNullOrWhiteSpace(dj.Name) && ev.Schedule.All(activity => activity.DjId != dj.DjId)))
        {
            blocks.Add(new Block
            {
                Title = dj.Name.Trim(),
                Category = ActivityCategory.DjSet,
                DjId = dj.DjId,
                ScriptId = Unused(dj.IntroScriptId, usedScripts),
                Start = Clock(dj.StartTime),
                End = Clock(dj.EndTime),
                Minutes = 30,
            });
        }

        foreach (var game in ev.Games.Where(game => !string.IsNullOrWhiteSpace(game.Name) && ev.Schedule.All(activity => activity.GameInstanceId != game.InstanceId)))
        {
            var script = Roots(ev, ScriptCategory.GameIntroduction, ScriptCategory.GameInstructions)
                .FirstOrDefault(item => !usedScripts.Contains(item.ScriptId) && Mentions(item.Title, game.Name));
            var prize = ev.Prizes.FirstOrDefault(item =>
                string.Equals(item.GameInstanceId, game.InstanceId, StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(game.PrizeId) && string.Equals(item.PrizeId, game.PrizeId, StringComparison.Ordinal)));
            if (script is not null)
                usedScripts.Add(script.ScriptId);
            blocks.Add(new Block
            {
                Title = game.Name.Trim(),
                Category = ActivityCategory.Game,
                GameInstanceId = game.InstanceId,
                ScriptId = script?.ScriptId,
                PrizeId = prize?.PrizeId,
                Minutes = 30,
            });
        }

        foreach (var contest in ev.Contests.Where(contest => !string.IsNullOrWhiteSpace(contest.Title) && ev.Schedule.All(activity => activity.Category != ActivityCategory.Contest || !string.Equals(activity.Title, contest.Title.Trim(), StringComparison.OrdinalIgnoreCase))))
        {
            blocks.Add(new Block
            {
                Title = contest.Title.Trim(),
                Category = ActivityCategory.Contest,
                PrizeId = contest.PrizeId,
                Start = Clock(contest.StartTime),
                End = Clock(contest.Deadline),
                Minutes = 20,
            });
        }

        foreach (var prize in ev.Prizes.Where(prize => string.IsNullOrWhiteSpace(prize.GameInstanceId) && string.IsNullOrWhiteSpace(prize.ContestId) && ev.Schedule.All(activity => activity.PrizeId != prize.PrizeId) && ev.Games.All(game => game.PrizeId != prize.PrizeId)))
        {
            var name = string.IsNullOrWhiteSpace(prize.RewardName) ? Labels.Reward(prize) : prize.RewardName.Trim();
            blocks.Add(new Block
            {
                Title = name,
                Category = ActivityCategory.Giveaway,
                PrizeId = prize.PrizeId,
                Minutes = 10,
            });
        }

        foreach (var script in Roots(ev, ScriptCategory.Closing))
            blocks.Add(ScriptBlock(script, ActivityCategory.Closing, 15));

        foreach (var script in Roots(ev, ScriptCategory.GeneralAnnouncement, ScriptCategory.Giveaway))
        {
            if (!usedScripts.Contains(script.ScriptId))
                blocks.Add(ScriptBlock(script, script.Category == ScriptCategory.Giveaway ? ActivityCategory.Giveaway : ActivityCategory.Announcement, 10));
        }

        var cursor = LastEnd(ev) ?? Clock(ev.StartTime) ?? TimeSpan.FromHours(20);
        var added = 0;
        foreach (var block in blocks)
        {
            if (block.ScriptId is not null)
                usedScripts.Add(block.ScriptId);
            var start = block.Start ?? cursor;
            var end = block.End ?? start.Add(TimeSpan.FromMinutes(block.Minutes));
            if (end <= start)
                end = start.Add(TimeSpan.FromMinutes(block.Minutes));
            ev.Schedule.Add(new ScheduleActivity
            {
                ActivityId = Ids.Unique("act-", ev.Schedule.Select(activity => activity.ActivityId)),
                Title = block.Title,
                Category = block.Category,
                StartTime = Format(start),
                EndTime = Format(end),
                DjId = block.DjId,
                GameInstanceId = block.GameInstanceId,
                ScriptId = block.ScriptId,
                PrizeId = block.PrizeId,
            });
            if (end > cursor)
                cursor = end;
            added++;
        }

        return added;
    }

    private static Block ScriptBlock(ScriptDocument script, ActivityCategory category, int minutes) => new()
    {
        Title = string.IsNullOrWhiteSpace(script.Title) ? Labels.Spaced(category.ToString()) : script.Title.Trim(),
        Category = category,
        ScriptId = script.ScriptId,
        Minutes = minutes,
    };

    private static IEnumerable<ScriptDocument> Roots(EventDocument ev, params ScriptCategory[] categories) =>
        ev.Scripts.Where(script =>
            categories.Contains(script.Category)
            && !ScriptSpeech.IsFollowOn(ev.Scripts, script.ScriptId)
            && ev.Schedule.All(activity => activity.ScriptId != script.ScriptId));

    private static string? Unused(string? scriptId, HashSet<string> used) =>
        string.IsNullOrWhiteSpace(scriptId) || used.Contains(scriptId) ? null : scriptId;

    private static bool Mentions(string? title, string name) =>
        !string.IsNullOrWhiteSpace(title)
        && !string.IsNullOrWhiteSpace(name)
        && (title.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase) || name.Contains(title.Trim(), StringComparison.OrdinalIgnoreCase));

    private static TimeSpan? LastEnd(EventDocument ev)
    {
        TimeSpan? last = null;
        foreach (var activity in ev.Schedule)
        {
            var end = Clock(activity.EndTime) ?? Clock(activity.StartTime);
            if (end is null)
                continue;
            if (last is null || end > last)
                last = end;
        }

        return last;
    }

    private static TimeSpan? Clock(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var parts = value.Trim().Split(':');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var hour) || !int.TryParse(parts[1], out var minute))
            return null;
        return new TimeSpan(hour, minute, 0);
    }

    private static string Format(TimeSpan time)
    {
        var minutes = ((int)Math.Round(time.TotalMinutes) % (24 * 60) + (24 * 60)) % (24 * 60);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    private sealed class Block
    {
        public string Title { get; init; } = "";

        public ActivityCategory Category { get; init; }

        public string? DjId { get; init; }

        public string? GameInstanceId { get; init; }

        public string? ScriptId { get; init; }

        public string? PrizeId { get; init; }

        public TimeSpan? Start { get; init; }

        public TimeSpan? End { get; init; }

        public int Minutes { get; init; }
    }
}

using System.Text.RegularExpressions;
using EventHorizon.Models;
using EventHorizon.Persistence;

namespace EventHorizon.Hosting;

internal static class RedRover
{
    public const string Prompt = "Red Rover, Red Rover send <t> right over!";

    public static string YellLine => "/yell " + Prompt;

    private static readonly Regex Roll = new(
        @"^(?:Random!\s*)?(?:(?<you>You)\s+roll|(?<name>.+?)\s+rolls)\s+a\s+(?<n>\d+)\s+\((?:out of\s+|1-)?\d+\)\.?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly RoverLive Blank = new();

    public static bool Is(GameInstance game)
    {
        var name = game.Name ?? "";
        var template = game.TemplateId ?? "";
        return name.Contains("red rover", StringComparison.OrdinalIgnoreCase)
            || template.Contains("red-rover", StringComparison.OrdinalIgnoreCase)
            || template.Contains("redrover", StringComparison.OrdinalIgnoreCase);
    }

    public static RoverLive View(GameProgress progress)
    {
        progress.Rover?.Normalize();
        return progress.Rover ?? Blank;
    }

    public static RoverLive Desk(GameProgress progress)
    {
        progress.Rover ??= new RoverLive();
        progress.Rover.Normalize();
        return progress.Rover;
    }

    public static (EventDocument Event, GameInstance Game)? Listening(HorizonStore store)
    {
        var ev = store.SelectedEvent();
        if (ev is null)
            return null;

        var state = store.StateFor(ev.EventId);
        if (string.IsNullOrWhiteSpace(state.OpenGameInstanceId))
            return null;

        var game = ev.Games.FirstOrDefault(item => item.InstanceId == state.OpenGameInstanceId);
        if (game is null || !Is(game))
            return null;

        return (ev, game);
    }

    public static void Arm(GameProgress progress, string? target)
    {
        var live = Desk(progress);
        live.Target = (target ?? "").Trim();
        live.TargetRoll = null;
        live.Other = "";
        live.OtherRoll = null;
    }

    public static void ResetRolls(GameProgress progress)
    {
        var live = Desk(progress);
        live.TargetRoll = null;
        live.Other = "";
        live.OtherRoll = null;
    }

    public static bool Hear(GameProgress progress, string name, int roll)
    {
        if (string.IsNullOrWhiteSpace(name) || roll < 0)
            return false;

        var live = Desk(progress);
        var who = name.Trim();
        if (Same(live.Target, who))
        {
            if (live.TargetRoll is not null)
                return false;

            live.TargetRoll = roll;
            return true;
        }

        if (live.Target.Length == 0 && live.TargetRoll is null && live.OtherRoll is null)
        {
            live.Target = who;
            live.TargetRoll = roll;
            return true;
        }

        if (live.OtherRoll is not null)
            return false;
        if (live.Other.Length > 0 && !Same(live.Other, who))
            return false;

        live.Other = who;
        live.OtherRoll = roll;
        return true;
    }

    public static bool TryRoll(string? message, out string? name, out int roll)
    {
        name = null;
        roll = 0;
        var text = (message ?? "").Trim();
        var start = 0;
        while (start < text.Length && !char.IsLetter(text[start]))
            start++;
        if (start >= text.Length)
            return false;

        var match = Roll.Match(text[start..].Trim());
        if (!match.Success || !int.TryParse(match.Groups["n"].Value, out roll))
            return false;

        if (match.Groups["you"].Success)
            return true;

        name = match.Groups["name"].Value.Trim();
        return name.Length > 0;
    }

    private static bool Same(string left, string right) =>
        left.Length > 0 && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}

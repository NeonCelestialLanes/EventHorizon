using EventHorizon.Models;

namespace EventHorizon.Hosting;

internal static class Deathroll
{
    public static bool Is(GameInstance game)
    {
        var name = game.Name ?? "";
        var template = game.TemplateId ?? "";
        return name.Contains("deathroll", StringComparison.OrdinalIgnoreCase)
            || template.Contains("deathroll", StringComparison.OrdinalIgnoreCase);
    }

    public static string Announcement(string champion, string prize) =>
        "/yell " + champion.Trim() + " wins Deathroll! Every match was two players, and they rolled through the bracket. Congratulations! You've won " + prize.Trim() + "!";

    public static void Reset(GameInstance game, GameProgress progress)
    {
        progress.MatchWinners.Clear();
        progress.Winners.Clear();
        progress.RegistrationOpen = false;
        game.Tournament ??= new TournamentBoard();
        game.Tournament.Format = "SingleElimination";
        game.Tournament.Seats = 2;
        game.Tournament.Matches.Clear();
    }

    public static void LinkChampion(EventDocument ev, GameInstance game, GameProgress progress, LiveEventState state)
    {
        PrizeEntry? prize = null;
        if (!string.IsNullOrWhiteSpace(game.PrizeId))
            prize = ev.Prizes.FirstOrDefault(item => item.PrizeId == game.PrizeId);
        prize ??= ev.Prizes.FirstOrDefault(item => string.Equals(item.GameInstanceId, game.InstanceId, StringComparison.Ordinal));
        if (prize is null)
            return;

        var award = HostController.EditPrize(state, prize);
        if (award.Status == AwardStatus.Awarded)
            return;

        award.Winners.Clear();
        var champion = progress.Winners.Count == 1 ? progress.Winners[0] : null;
        if (string.IsNullOrWhiteSpace(champion))
        {
            award.Status = AwardStatus.NotAwarded;
            return;
        }

        award.Winners.Add(champion.Trim());
        award.Status = AwardStatus.Pending;
    }
}

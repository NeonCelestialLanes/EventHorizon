using EventHorizon.Models;
using EventHorizon.Persistence;

namespace EventHorizon.Hosting;

internal readonly record struct BoardAnswer(int Index, int Points, string Label);

internal static class NameSomething
{
    private static readonly SurveyLive Blank = new();

    private static readonly int[][] Curves =
    [
        [100],
        [60, 40],
        [50, 30, 20],
        [40, 30, 20, 10],
        [36, 28, 16, 12, 8],
        [32, 24, 16, 12, 10, 6],
        [30, 22, 16, 12, 10, 6, 4],
        [28, 20, 16, 12, 10, 7, 4, 3],
    ];

    public static bool Is(GameInstance game)
    {
        var name = game.Name ?? "";
        var template = game.TemplateId ?? "";
        return name.Contains("name something", StringComparison.OrdinalIgnoreCase)
            || template.Contains("name-something", StringComparison.OrdinalIgnoreCase)
            || template.Contains("namesomething", StringComparison.OrdinalIgnoreCase);
    }

    public static SurveyLive View(GameProgress progress)
    {
        progress.Survey?.Normalize();
        return progress.Survey ?? Blank;
    }

    public static SurveyLive Desk(GameProgress progress)
    {
        progress.Survey ??= new SurveyLive();
        progress.Survey.Normalize();
        return progress.Survey;
    }

    public static GameRound? Current(GameInstance game, GameProgress progress)
    {
        var index = progress.RoundIndex;
        return index >= 0 && index < game.Rounds.Count ? game.Rounds[index] : null;
    }

    public static List<BoardAnswer> Answers(GameRound round)
    {
        var parsed = new List<(int? Points, string Label)>();
        foreach (var raw in round.Choices)
        {
            var text = (raw ?? "").Trim();
            if (text.Length == 0)
                continue;

            if (TryPoints(text, out var points, out var label))
                parsed.Add((points, label));
            else
                parsed.Add((null, text));
        }

        var curve = parsed.Count == 0 ? [] : Curves[Math.Min(parsed.Count, Curves.Length) - 1];
        var answers = new List<BoardAnswer>();
        for (var i = 0; i < parsed.Count; i++)
        {
            var points = parsed[i].Points ?? (i < curve.Length ? curve[i] : 1);
            answers.Add(new BoardAnswer(i, points, parsed[i].Label));
        }

        return answers;
    }

    public static int Pot(GameRound round, SurveyLive live)
    {
        var total = 0;
        foreach (var answer in Answers(round))
        {
            if (live.Revealed.Contains(answer.Index))
                total += answer.Points;
        }

        return total;
    }

    public static string Team(SurveyLive live, string side)
    {
        var written = side == "B" ? live.TeamB : live.TeamA;
        var name = (written ?? "").Trim();
        if (name.Length > 0)
            return name;

        return side == "B" ? "Team B" : "Team A";
    }

    public static string? Play(GameProgress progress, string side)
    {
        if (side is not ("A" or "B"))
            return "Pick a team.";

        var live = Desk(progress);
        if (live.Awarded.Length > 0)
            return "This board is already decided.";
        if (live.Stealing || live.Revealed.Count > 0 || live.Strikes > 0)
            return "This board is already in play.";

        live.Playing = side;
        return null;
    }

    public static string? Pass(GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Awarded.Length > 0)
            return "This board is already decided.";
        if (live.Playing.Length == 0)
            return "Pick the team that won the face-off.";
        if (live.Stealing || live.Revealed.Count > 0 || live.Strikes > 0)
            return "They can only pass before the board starts.";

        live.Playing = live.Playing == "A" ? "B" : "A";
        return null;
    }

    public static string? FaceOff(GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Awarded.Length > 0 || live.Revealed.Count > 0 || live.Strikes > 0 || live.Stealing)
            return "This board is already in play.";

        live.Playing = "";
        return null;
    }

    public static string? Reveal(GameInstance game, GameProgress progress, int index)
    {
        var live = Desk(progress);
        var round = Current(game, progress);
        if (round is null)
            return "This game has no questions.";
        if (live.Awarded.Length > 0)
            return "This board is already decided.";
        if (live.Playing.Length == 0)
            return "Pick the team that won the face-off.";

        var answers = Answers(round);
        if (answers.All(answer => answer.Index != index))
            return "That answer is not on this board.";
        if (live.Revealed.Contains(index))
            return "That answer is already up.";

        var answer = answers.First(item => item.Index == index);
        var side = live.Stealing ? Other(live.Playing) : live.Playing;
        live.Revealed.Add(index);
        live.Owners.Add(side);
        live.Paid.Add(answer.Points);
        Pay(live, side, answer.Points);
        if (live.Stealing || live.Revealed.Count >= answers.Count)
            Close(live, side);

        return null;
    }

    public static string? Hide(GameProgress progress, int index)
    {
        var live = Desk(progress);
        if (live.Awarded.Length > 0)
            return "This board is already decided.";

        var at = live.Revealed.IndexOf(index);
        if (at < 0)
            return "That answer is still hidden.";

        var side = at < live.Owners.Count && live.Owners[at].Length > 0 ? live.Owners[at] : live.Playing;
        var points = at < live.Paid.Count ? live.Paid[at] : 0;
        Pay(live, side, -points);
        live.Revealed.RemoveAt(at);
        if (at < live.Owners.Count)
            live.Owners.RemoveAt(at);
        if (at < live.Paid.Count)
            live.Paid.RemoveAt(at);
        return null;
    }

    public static string? Strike(GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Awarded.Length > 0)
            return "This board is already decided.";
        if (live.Playing.Length == 0)
            return "Pick the team that won the face-off.";
        if (live.Stealing)
            return "The other team is already stealing.";

        live.Strikes++;
        if (live.Strikes >= 3)
        {
            live.Strikes = 3;
            live.Stealing = true;
        }

        return null;
    }

    public static string? UndoStrike(GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Awarded.Length > 0)
            return "This board is already decided.";
        if (live.Strikes <= 0)
            return "There is no strike to take back.";

        live.Stealing = false;
        live.Strikes--;
        return null;
    }

    public static string? Miss(GameInstance game, GameProgress progress)
    {
        var live = Desk(progress);
        var round = Current(game, progress);
        if (round is null)
            return "This game has no questions.";
        if (!live.Stealing)
            return "Nobody is stealing.";
        if (live.Awarded.Length > 0)
            return "This board is already decided.";

        Close(live, live.Playing);
        return null;
    }

    public static string? Next(GameInstance game, GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Awarded.Length == 0 && (live.Playing.Length > 0 || live.Revealed.Count > 0 || live.Strikes > 0))
            return "Finish this board before the next question.";
        if (game.Rounds.Count == 0)
            return "This game has no questions.";
        if (progress.RoundIndex >= game.Rounds.Count - 1)
        {
            progress.RoundIndex = game.Rounds.Count;
            ClearRound(live);
            return null;
        }

        progress.RoundIndex++;
        ClearRound(live);
        return null;
    }

    public static string QuestionBody(GameInstance game, GameProgress progress)
    {
        var prompt = (Current(game, progress)?.Prompt ?? "").Trim();
        return prompt.Length == 0 ? "" : "Name Something. " + prompt;
    }

    public static IReadOnlyList<string> QuestionShout(GameInstance game, GameProgress progress)
    {
        var body = QuestionBody(game, progress);
        return body.Length == 0 ? [] : ScriptSpeech.Fit(body);
    }

    public static string ScoreBody(GameProgress progress)
    {
        var live = View(progress);
        return "Name Something. " + Team(live, "A") + " " + live.ScoreA + ". " + Team(live, "B") + " " + live.ScoreB + ".";
    }

    public static IReadOnlyList<string> ScoreShout(GameProgress progress) => ScriptSpeech.Fit(ScoreBody(progress));

    public static string BoardBody(GameInstance game, GameProgress progress)
    {
        var live = View(progress);
        var round = Current(game, progress);
        if (round is null || live.Awarded.Length == 0)
            return "";

        return "Board closed. " + Team(live, "A") + " " + live.ScoreA + ". " + Team(live, "B") + " " + live.ScoreB + ".";
    }

    public static IReadOnlyList<string> BoardShout(GameInstance game, GameProgress progress)
    {
        var body = BoardBody(game, progress);
        return body.Length == 0 ? [] : ScriptSpeech.Fit(body);
    }

    public static string Other(string side) => side == "A" ? "B" : "A";

    private static void Pay(SurveyLive live, string side, int points)
    {
        if (side == "B")
            live.ScoreB = Math.Max(0, live.ScoreB + points);
        else
            live.ScoreA = Math.Max(0, live.ScoreA + points);
    }

    private static void Close(SurveyLive live, string side)
    {
        live.Awarded = side == "B" ? "B" : "A";
        live.Stealing = false;
    }

    private static void ClearRound(SurveyLive live)
    {
        live.Playing = "";
        live.Strikes = 0;
        live.Stealing = false;
        live.Awarded = "";
        live.Revealed.Clear();
        live.Owners.Clear();
        live.Paid.Clear();
    }

    private static bool TryPoints(string text, out int points, out string label)
    {
        points = 0;
        label = text;
        var space = text.IndexOf(' ');
        if (space <= 0)
            return false;
        if (!int.TryParse(text[..space], out points) || points <= 0)
            return false;

        label = text[(space + 1)..].Trim();
        return label.Length > 0;
    }
}

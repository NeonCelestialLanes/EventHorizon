using EventHorizon.Models;
using EventHorizon.Persistence;

namespace EventHorizon.Hosting;

internal readonly record struct YearbookTally(string Letter, int Count);

internal static class Yearbook
{
    private static readonly YearbookLive Blank = new();

    public static bool Is(GameInstance game)
    {
        var name = game.Name ?? "";
        var template = game.TemplateId ?? "";
        return name.Contains("yearbook", StringComparison.OrdinalIgnoreCase)
            || name.Contains("scrollback", StringComparison.OrdinalIgnoreCase)
            || template.Contains("yearbook", StringComparison.OrdinalIgnoreCase)
            || template.Contains("scrollback", StringComparison.OrdinalIgnoreCase);
    }

    public static YearbookLive View(GameProgress progress)
    {
        progress.Yearbook?.Normalize();
        return progress.Yearbook ?? Blank;
    }

    public static YearbookLive Desk(GameProgress progress)
    {
        progress.Yearbook ??= new YearbookLive();
        progress.Yearbook.Normalize();
        return progress.Yearbook;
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

        var live = Peek(state, game);
        if (!live.RoomOpen || live.Outcome.Length > 0)
            return null;

        return (ev, game);
    }

    public static GameRound? Current(GameInstance game, GameProgress progress)
    {
        if (game.Rounds.Count == 0 || View(progress).Outcome == "win")
            return null;

        var index = progress.RoundIndex;
        return index >= 0 && index < game.Rounds.Count ? game.Rounds[index] : null;
    }

    public static bool IsSafe(GameRound round)
    {
        if (ContainsSafe(round.Title) || ContainsSafe(round.HostNotes))
            return true;

        return round.Extras is not null
            && round.Extras.TryGetValue("safe", out var value)
            && (value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    public static string Label(GameRound? round)
    {
        if (round is null)
            return "nothing";

        var title = (round.Title ?? "").Replace("safe", "", StringComparison.OrdinalIgnoreCase).Trim().Trim(' ', '-', ':', '·');
        return title.Length == 0 ? "this rung" : title;
    }

    public static string CallName(GameInstance game)
    {
        var name = (game.Name ?? "").Trim().TrimEnd('!', '?', '.', ',', ':', ';', ' ');
        return name.Length == 0 ? "Yearbook: Scrollback" : name;
    }

    public static string Bank(GameInstance game, GameProgress progress)
    {
        var live = View(progress);
        if (live.Outcome == "win")
            return Label(game.Rounds.Count == 0 ? null : game.Rounds[^1]);
        if (live.Outcome == "miss")
            return Label(Floor(game, progress));

        return Label(Cleared(game, progress));
    }

    public static int IndexOf(IReadOnlyList<string> choices, string? answer)
    {
        var text = (answer ?? "").Trim();
        if (text.Length == 0)
            return -1;

        for (var i = 0; i < choices.Count; i++)
        {
            if (string.Equals((choices[i] ?? "").Trim(), text, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        var index = char.ToUpperInvariant(text[0]) - 'A';
        var lone = text.Length == 1 || !char.IsLetterOrDigit(text[1]);
        if (lone && index >= 0 && index < choices.Count && index < 4)
            return index;

        return -1;
    }

    public static List<string> Hide(IReadOnlyList<string> choices, string? answer, int salt)
    {
        var correct = IndexOf(choices, answer);
        if (correct < 0)
            return [];

        var wrong = new List<int>();
        for (var i = 0; i < choices.Count && i < 4; i++)
        {
            if (i != correct && !string.IsNullOrWhiteSpace(choices[i]))
                wrong.Add(i);
        }

        var random = new Random(salt);
        for (var i = wrong.Count - 1; i > 0; i--)
        {
            var swap = random.Next(i + 1);
            (wrong[i], wrong[swap]) = (wrong[swap], wrong[i]);
        }

        var hidden = new List<string>();
        for (var i = 0; i < wrong.Count && i < 2; i++)
            hidden.Add(choices[wrong[i]].Trim());
        return hidden;
    }

    public static string? ChoiceOf(IReadOnlyList<string> choices, IReadOnlyList<string> hidden, string? message)
    {
        var text = (message ?? "").Trim().TrimEnd('.', '!', '?', ',', ';', ':');
        if (text.Length == 0)
            return null;

        for (var i = 0; i < choices.Count && i < 4; i++)
        {
            var choice = (choices[i] ?? "").Trim();
            if (choice.Length == 0 || hidden.Any(item => string.Equals(item, choice, StringComparison.OrdinalIgnoreCase)))
                continue;

            var letter = Letter(i);
            if (string.Equals(text, letter, StringComparison.OrdinalIgnoreCase) || string.Equals(text, choice, StringComparison.OrdinalIgnoreCase))
                return letter;
        }

        return null;
    }

    public static string? Lock(GameInstance game, GameProgress progress, char letter)
    {
        var live = Desk(progress);
        if (live.Outcome.Length > 0)
            return "This run is already over.";
        if (string.IsNullOrWhiteSpace(live.Seat))
            return "Put someone in the seat first.";

        var round = Current(game, progress);
        if (round is null)
            return "This ladder has no questions.";

        var index = char.ToUpperInvariant(letter) - 'A';
        if (index < 0 || index >= round.Choices.Count || string.IsNullOrWhiteSpace(round.Choices[index]))
            return "That choice is not on this question.";
        if (live.Hidden.Any(item => string.Equals(item, round.Choices[index].Trim(), StringComparison.OrdinalIgnoreCase)))
            return "That choice was removed.";

        var answer = IndexOf(round.Choices, round.CorrectAnswer);
        if (answer < 0)
            return "Write the correct answer on this question before locking one in.";

        live.Locked = Letter(index);
        live.RoomOpen = false;
        if (answer == index)
        {
            if (progress.RoundIndex >= game.Rounds.Count - 1)
            {
                progress.RoundIndex = game.Rounds.Count;
                live.Outcome = "win";
            }
            else
            {
                progress.RoundIndex++;
                live.Hidden.Clear();
                live.Votes.Clear();
                live.Locked = null;
            }

            return null;
        }

        live.Outcome = "miss";
        return null;
    }

    public static string? Walk(GameInstance game, GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Outcome.Length > 0)
            return "This run is already over.";
        if (string.IsNullOrWhiteSpace(live.Seat))
            return "Put someone in the seat first.";
        if (progress.RoundIndex <= 0)
            return "They have not cleared a rung yet.";

        live.Outcome = "walk";
        live.RoomOpen = false;
        return null;
    }

    public static string? Fifty(GameInstance game, GameProgress progress, int salt)
    {
        var live = Desk(progress);
        if (live.Outcome.Length > 0)
            return "This run is already over.";
        if (live.Fifty)
            return "Fifty-fifty is already used.";

        var round = Current(game, progress);
        if (round is null)
            return "This ladder has no questions.";

        var hidden = Hide(round.Choices, round.CorrectAnswer, salt);
        if (hidden.Count == 0)
            return "Write the correct answer before fifty-fifty can remove two choices.";

        live.Hidden.AddRange(hidden);
        live.Fifty = true;
        return null;
    }

    public static string? OpenRoom(GameInstance game, GameProgress progress)
    {
        var live = Desk(progress);
        if (live.Outcome.Length > 0)
            return "This run is already over.";
        if (live.Room)
            return "Ask the room is already used.";
        if (Current(game, progress) is null)
            return "This ladder has no questions.";

        live.Room = true;
        live.RoomOpen = true;
        live.Votes.Clear();
        return null;
    }

    public static void CloseRoom(GameProgress progress)
    {
        var live = Desk(progress);
        live.RoomOpen = false;
    }

    public static string? UseFriend(GameInstance game, GameProgress progress, string friend)
    {
        var live = Desk(progress);
        if (live.Outcome.Length > 0)
            return "This run is already over.";
        if (live.FriendUsed)
            return "Phone a friend is already used.";
        if (string.IsNullOrWhiteSpace(friend))
            return "Type the friend's name first.";
        if (QuestionBody(game, progress).Length == 0)
            return "This question is empty.";

        live.Friend = friend.Trim();
        live.FriendUsed = true;
        return null;
    }

    public static bool Hear(GameProgress progress, GameRound round, string name, string message)
    {
        var live = Desk(progress);
        if (!live.RoomOpen || live.Outcome.Length > 0 || string.IsNullOrWhiteSpace(name))
            return false;

        var letter = ChoiceOf(round.Choices, live.Hidden, message);
        if (letter is null)
            return false;

        live.Votes.RemoveAll(vote => string.Equals(vote.Name, name, StringComparison.OrdinalIgnoreCase));
        live.Votes.Add(new YearbookVote { Name = name.Trim(), Choice = letter });
        return true;
    }

    public static List<YearbookTally> Tally(GameRound round, YearbookLive live)
    {
        var list = new List<YearbookTally>();
        for (var i = 0; i < round.Choices.Count && i < 4; i++)
        {
            var choice = (round.Choices[i] ?? "").Trim();
            if (choice.Length == 0 || live.Hidden.Any(item => string.Equals(item, choice, StringComparison.OrdinalIgnoreCase)))
                continue;

            var letter = Letter(i);
            list.Add(new YearbookTally(letter, live.Votes.Count(vote => string.Equals(vote.Choice, letter, StringComparison.Ordinal))));
        }

        return list;
    }

    public static string QuestionBody(GameInstance game, GameProgress progress)
    {
        var round = Current(game, progress);
        if (round is null)
            return "";

        var live = View(progress);
        var number = Math.Clamp(progress.RoundIndex, 0, Math.Max(0, game.Rounds.Count - 1)) + 1;
        var parts = new List<string> { CallName(game) + ", question " + number + " for " + Label(round) + "." };
        var prompt = (round.Prompt ?? "").Trim();
        if (prompt.Length > 0)
            parts.Add(prompt);

        for (var i = 0; i < round.Choices.Count && i < 4; i++)
        {
            var choice = (round.Choices[i] ?? "").Trim();
            if (choice.Length == 0 || live.Hidden.Any(item => string.Equals(item, choice, StringComparison.OrdinalIgnoreCase)))
                continue;

            parts.Add(Letter(i) + " " + choice + ".");
        }

        return string.Join(" ", parts);
    }

    public static IReadOnlyList<string> QuestionShout(GameInstance game, GameProgress progress)
    {
        var body = QuestionBody(game, progress);
        return body.Length == 0 ? [] : ScriptSpeech.Fit(body);
    }

    public static string Tell(GameInstance game, GameProgress progress, string friend)
    {
        var body = QuestionBody(game, progress);
        return body.Length == 0 ? "" : "/tell " + friend.Trim() + " " + body;
    }

    public static string ResultBody(GameInstance game, GameProgress progress)
    {
        var live = View(progress);
        var seat = string.IsNullOrWhiteSpace(live.Seat) ? "The hot seat" : live.Seat.Trim();
        var prize = Bank(game, progress);
        var name = CallName(game);
        return live.Outcome switch
        {
            "win" => seat + " cleared " + name + " and takes " + prize + "!",
            "walk" => seat + " walks away from " + name + " with " + prize + "!",
            "miss" => seat + " missed " + name + " and drops to " + prize + ".",
            _ => "",
        };
    }

    public static IReadOnlyList<string> ResultShout(GameInstance game, GameProgress progress)
    {
        var body = ResultBody(game, progress);
        return body.Length == 0 ? [] : ScriptSpeech.Fit(body);
    }

    public static string AnswerLabel(GameRound round)
    {
        var index = IndexOf(round.Choices, round.CorrectAnswer);
        if (index < 0)
            return string.IsNullOrWhiteSpace(round.CorrectAnswer) ? "No answer was written down." : round.CorrectAnswer.Trim();

        return Letter(index) + "  " + round.Choices[index].Trim();
    }

    public static string Letter(int index) => ((char)('A' + index)).ToString();

    private static GameRound? Cleared(GameInstance game, GameProgress progress)
    {
        var index = progress.RoundIndex - 1;
        return index >= 0 && index < game.Rounds.Count ? game.Rounds[index] : null;
    }

    private static GameRound? Floor(GameInstance game, GameProgress progress)
    {
        GameRound? floor = null;
        var cleared = Math.Min(progress.RoundIndex, game.Rounds.Count);
        for (var i = 0; i < cleared; i++)
        {
            if (IsSafe(game.Rounds[i]))
                floor = game.Rounds[i];
        }

        return floor;
    }

    private static YearbookLive Peek(LiveEventState state, GameInstance game) =>
        View(HostController.PeekGame(state, game.InstanceId));

    private static bool ContainsSafe(string? text) =>
        text?.Contains("safe", StringComparison.OrdinalIgnoreCase) == true;
}

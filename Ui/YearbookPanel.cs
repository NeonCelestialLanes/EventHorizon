using System.Numerics;
using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class YearbookPanel
{
    public static void Draw(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        var live = Bind(app, game, progress);
        Seat(app, ev, game, progress, live);
        if (live.Outcome.Length == 0)
            Question(app, ev, game, progress, live);
        else
            Result(app, ev, game, progress, live);
        Ladder(game, progress, live);
    }

    public static void Compact(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        var live = Bind(app, game, progress);
        var round = Yearbook.Current(game, progress);
        if (live.Outcome.Length > 0)
            ImGui.TextColored(ThemeHolder.Gold, Yearbook.ResultBody(game, progress));
        else if (round is null)
            Chrome.Muted("This ladder has no questions.");
        else
        {
            ImGui.TextDisabled("Question " + (progress.RoundIndex + 1) + " of " + game.Rounds.Count + "  ·  " + Yearbook.Label(round));
            if (!string.IsNullOrWhiteSpace(round.Prompt))
                ImGui.TextWrapped(round.Prompt);
        }

        if (live.Outcome.Length == 0)
        {
            ChatCopy.Button(app, "yearbook-q-" + game.InstanceId, Yearbook.QuestionShout(game, progress), "Copy question", "This question is empty.");
            Chrome.Beside("Shout question");
            if (Chrome.Accent("Shout question##yearbook-compact"))
                Shout(app, Yearbook.QuestionShout(game, progress), "This question is empty.");
        }
        else
        {
            ChatCopy.Button(app, "yearbook-result-" + game.InstanceId, Yearbook.ResultShout(game, progress), "Copy result", "This run is still going.");
            Chrome.Beside("Shout result");
            if (Chrome.Accent("Shout result##yearbook-compact"))
                Shout(app, Yearbook.ResultShout(game, progress), "This run is still going.");
        }
    }

    private static void Seat(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, YearbookLive live)
    {
        Chrome.Section("Hot seat");
        var seat = app.Session.YearbookSeat;
        ImGui.SetNextItemWidth(220f);
        if (ImGui.InputText("##yearbook-seat", ref seat, 80))
            app.Session.YearbookSeat = seat;
        ImGui.SameLine();
        if (Chrome.Button("Set seat"))
        {
            var name = app.Session.YearbookSeat.Trim();
            Edit(app, ev, game, edit => Yearbook.Desk(edit).Seat = name);
        }

        if (string.IsNullOrWhiteSpace(live.Seat))
            Chrome.Muted("No one is in the seat.");
        else if (live.Outcome.Length == 0 && game.Rounds.Count > 0)
            ImGui.TextUnformatted(live.Seat.Trim() + "  ·  question " + (progress.RoundIndex + 1) + " of " + game.Rounds.Count);
        else
            ImGui.TextUnformatted("In the seat: " + live.Seat.Trim());
    }

    private static void Question(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, YearbookLive live)
    {
        var round = Yearbook.Current(game, progress);
        Chrome.Section("Question");
        if (round is null)
        {
            Chrome.Muted("Add questions in the games library. The round title is the prize. Write safe in the host notes for a guaranteed rung.");
            return;
        }

        ImGui.TextUnformatted("Question " + (progress.RoundIndex + 1) + " of " + game.Rounds.Count + "  ·  " + Yearbook.Label(round));
        if (Yearbook.IsSafe(round))
        {
            ImGui.SameLine();
            ImGui.TextColored(ThemeHolder.Gold, "Safe");
        }

        if (!string.IsNullOrWhiteSpace(round.Prompt))
            ImGui.TextWrapped(round.Prompt);

        ImGui.Spacing();
        var locking = app.Session.YearbookLock;
        if (locking is { Length: > 0 })
        {
            var pick = ChoiceText(round, locking[0]);
            ImGui.TextWrapped("Lock in " + locking + (pick.Length == 0 ? "?" : ", " + pick + "?"));
            if (Chrome.Accent("Lock in"))
            {
                var letter = locking[0];
                app.Session.YearbookLock = null;
                Try(app, ev, game, edit => Yearbook.Lock(game, edit, letter));
            }

            Chrome.Beside("Cancel");
            if (Chrome.Button("Cancel##yearbook-lock"))
                app.Session.YearbookLock = null;
        }
        else
        {
            for (var i = 0; i < round.Choices.Count && i < 4; i++)
            {
                var choice = (round.Choices[i] ?? "").Trim();
                if (choice.Length == 0 || live.Hidden.Any(item => string.Equals(item, choice, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var letter = Yearbook.Letter(i);
                if (Chrome.Button(letter + "   " + choice + "##yearbook-" + letter, new Vector2(-1f, 0f)))
                {
                    app.Session.YearbookWalk = null;
                    app.Session.YearbookLock = letter;
                }
            }
        }

        ImGui.Spacing();
        var revealed = HostController.IsRevealed(progress, round.RoundId);
        if (!revealed)
        {
            if (Chrome.Button("Reveal answer"))
                Edit(app, ev, game, edit => HostController.Reveal(edit, round.RoundId));
        }
        else
        {
            ImGui.TextColored(ThemeHolder.Mint, "Correct answer: " + Yearbook.AnswerLabel(round));
            Chrome.Beside("Hide answer");
            if (Chrome.Button("Hide answer"))
                Edit(app, ev, game, edit => HostController.Hide(edit, round.RoundId));
        }

        ImGui.Spacing();
        ChatCopy.Button(app, "yearbook-q-" + game.InstanceId + "-" + round.RoundId, Yearbook.QuestionShout(game, progress), "Copy question", "This question is empty.");
        Chrome.Beside("Shout question");
        if (Chrome.Accent("Shout question"))
            Shout(app, Yearbook.QuestionShout(game, progress), "This question is empty.");

        ImGui.Spacing();
        if (app.Session.YearbookWalk == game.InstanceId)
        {
            ImGui.TextWrapped("Walk away with " + Yearbook.Bank(game, progress) + "?");
            if (Chrome.Accent("Walk away"))
            {
                app.Session.YearbookWalk = null;
                Try(app, ev, game, edit => Yearbook.Walk(game, edit));
            }

            Chrome.Beside("Cancel");
            if (Chrome.Button("Cancel##yearbook-walk"))
                app.Session.YearbookWalk = null;
        }
        else if (progress.RoundIndex > 0 && Chrome.Button("Walk away"))
        {
            app.Session.YearbookLock = null;
            app.Session.YearbookWalk = game.InstanceId;
        }

        Lifelines(app, ev, game, progress, live, round);
    }

    private static void Lifelines(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, YearbookLive live, GameRound round)
    {
        ImGui.Spacing();
        Chrome.Section("Lifelines");
        if (live.Fifty)
            Chrome.Muted("Fifty-fifty is used.");
        else if (Chrome.Button("Fifty-fifty"))
            Try(app, ev, game, edit => Yearbook.Fifty(game, edit, Salt(round)));

        if (live.Room)
        {
            Chrome.Beside("Ask the room");
            Chrome.Muted(live.RoomOpen ? "Listening for a letter." : "Ask the room is used.");
            if (live.RoomOpen && Chrome.Button("Stop listening"))
                Edit(app, ev, game, edit => Yearbook.CloseRoom(edit));
        }
        else
        {
            Chrome.Beside("Ask the room");
            if (Chrome.Button("Ask the room"))
                Try(app, ev, game, edit => Yearbook.OpenRoom(game, edit));
        }

        var tally = Yearbook.Tally(round, live);
        if (live.Room && tally.Count > 0)
            ImGui.TextUnformatted(string.Join("    ", tally.Select(item => item.Letter + " " + item.Count)));

        ImGui.Spacing();
        var friend = app.Session.YearbookFriend;
        ImGui.SetNextItemWidth(220f);
        if (ImGui.InputText("##yearbook-friend", ref friend, 80))
            app.Session.YearbookFriend = friend;
        ImGui.SameLine();
        if (live.FriendUsed)
            Chrome.Muted("Phone a friend is used.");
        else if (Chrome.Button("Phone a friend"))
        {
            var name = app.Session.YearbookFriend.Trim();
            var tell = Yearbook.Tell(game, progress, name);
            if (Try(app, ev, game, edit => Yearbook.UseFriend(game, edit, name)) && tell.Length > 0)
            {
                ImGui.SetClipboardText(tell);
                app.Note("Copied the tell. Paste it into chat.");
            }
        }

        Chrome.Muted("Ask the room hears say, shout, party, and alliance while this game is open. One letter counts. Phone a friend copies a tell for you to paste.");
    }

    private static void Result(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, YearbookLive live)
    {
        Chrome.Section("Result");
        ImGui.TextWrapped(Yearbook.ResultBody(game, progress));
        var round = live.Outcome == "win"
            ? (game.Rounds.Count == 0 ? null : game.Rounds[^1])
            : Yearbook.Current(game, progress);
        if (round is not null && live.Outcome is "miss" or "win")
        {
            ImGui.TextColored(ThemeHolder.Mint, "Correct answer: " + Yearbook.AnswerLabel(round));
            if (live.Outcome == "miss" && !string.IsNullOrWhiteSpace(live.Locked))
                ImGui.TextColored(ThemeHolder.Pink, "They locked " + live.Locked);
        }

        ImGui.Spacing();
        ChatCopy.Button(app, "yearbook-result-" + game.InstanceId, Yearbook.ResultShout(game, progress), "Copy result", "This run is still going.");
        Chrome.Beside("Shout result");
        if (Chrome.Accent("Shout result"))
            Shout(app, Yearbook.ResultShout(game, progress), "This run is still going.");
        Chrome.Muted("Reset game to seat the next contestant. The questions stay.");
    }

    private static void Ladder(GameInstance game, GameProgress progress, YearbookLive live)
    {
        if (game.Rounds.Count == 0)
            return;

        ImGui.Spacing();
        Chrome.Section("Ladder");
        for (var i = game.Rounds.Count - 1; i >= 0; i--)
        {
            var round = game.Rounds[i];
            var label = (i + 1) + "   " + Yearbook.Label(round);
            if (Yearbook.IsSafe(round))
                label += "   safe";

            var here = live.Outcome.Length == 0 && i == progress.RoundIndex;
            var missed = live.Outcome == "miss" && i == progress.RoundIndex;
            var kept = i < progress.RoundIndex;
            if (here)
                ImGui.TextColored(ThemeHolder.Gold, label + "   now");
            else if (missed)
                ImGui.TextColored(ThemeHolder.Pink, label + "   missed");
            else if (kept)
                ImGui.TextColored(ThemeHolder.Mint, label);
            else
                ImGui.TextDisabled(label);
        }
    }

    private static YearbookLive Bind(HorizonApp app, GameInstance game, GameProgress progress)
    {
        var live = Yearbook.View(progress);
        if (app.Session.YearbookFor != game.InstanceId)
        {
            app.Session.YearbookFor = game.InstanceId;
            app.Session.YearbookSeat = live.Seat;
            app.Session.YearbookFriend = live.Friend;
            app.Session.YearbookLock = null;
            app.Session.YearbookWalk = null;
        }

        return live;
    }

    private static string ChoiceText(GameRound round, char letter)
    {
        var index = char.ToUpperInvariant(letter) - 'A';
        if (index < 0 || index >= round.Choices.Count)
            return "";

        return (round.Choices[index] ?? "").Trim();
    }

    private static int Salt(GameRound round)
    {
        var salt = 17;
        foreach (var character in round.RoundId)
            salt = unchecked((salt * 31) + character);
        return salt;
    }

    private static void Edit(HorizonApp app, EventDocument ev, GameInstance game, Action<GameProgress> edit)
    {
        var progress = HostController.EditGame(app.Store.StateFor(ev.EventId), game.InstanceId);
        edit(progress);
        app.Store.MarkState(ev.EventId);
    }

    private static bool Try(HorizonApp app, EventDocument ev, GameInstance game, Func<GameProgress, string?> edit)
    {
        string? message = null;
        Edit(app, ev, game, progress => message = edit(progress));
        if (message is null)
            return true;

        app.Fail(message);
        return false;
    }

    private static void Shout(HorizonApp app, IReadOnlyList<string> lines, string empty)
    {
        if (lines.Count == 0)
        {
            app.Fail(empty);
            return;
        }

        try
        {
            foreach (var line in lines)
                CrowdYell.Send(line);
            app.Note("Announced in shout.");
        }
        catch (Exception ex)
        {
            app.Log.Error(ex, "Could not shout Yearbook: Scrollback.");
            app.Fail(ex.Message);
        }
    }
}

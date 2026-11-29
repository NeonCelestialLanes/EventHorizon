using System.Numerics;
using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class TriviaPanel
{
    public static void Draw(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        var current = TriviaScore.Current(game, progress);
        var rows = TriviaScore.Board(progress);
        var counts = TriviaScore.Progress(game, progress);
        Chrome.Section("Question");
        ImGui.TextUnformatted(TriviaScore.Heading(game, progress));
        ImGui.SameLine();
        ImGui.TextDisabled(counts.Done + " done  ·  " + counts.Left + " left");
        LeaderLine(rows);

        if (current is { } question)
            Question(app, ev, game, progress, question);
        Heard(app, ev, game, progress, current?.Id);
        People(app, ev, game, progress, current?.Id);
        Board(app, ev, game, progress, rows);
        Copies(app, ev, game, rows, counts.Done, counts.Left);
    }

    private static void Question(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, TriviaQuestion question)
    {
        if (!string.IsNullOrWhiteSpace(question.Title))
            ImGui.TextColored(ThemeHolder.Accent, question.Title);
        if (!string.IsNullOrWhiteSpace(question.Prompt))
            ImGui.TextWrapped(question.Prompt);
        var round = game.Rounds.FirstOrDefault(item => item.RoundId == question.Id);
        if (round?.Choices.Count > 0)
            ImGui.TextDisabled(string.Join("   ", round.Choices));
        ChatCopy.Button(app, "trivia-question-" + game.InstanceId + "-" + question.Id, TriviaScore.QuestionYell(game, progress, question), "Copy question", "This question is empty.");

        ImGui.Spacing();
        Clock(app, ev, game, question.Id, app.Store.Config.UiScale);

        ImGui.Spacing();
        var revealed = HostController.IsRevealed(progress, question.Id);
        if (!revealed)
        {
            ImGui.TextColored(ThemeHolder.Gold, "Answer hidden. Only this window can reveal it.");
            if (Chrome.Accent("Reveal answer") && !string.IsNullOrWhiteSpace(question.Answer))
                Edit(app, ev, game, edit => HostController.Reveal(edit, question.Id));
        }
        else
        {
            ImGui.TextDisabled("Correct answer");
            ImGui.SameLine();
            ImGui.TextColored(ThemeHolder.Mint, string.IsNullOrWhiteSpace(question.Answer) ? "No answer was written down." : question.Answer);
            if (Chrome.Button("Hide answer"))
                Edit(app, ev, game, edit => HostController.Hide(edit, question.Id));
        }

        ImGui.Spacing();
        var result = progress.Trivia?.Results.FirstOrDefault(item => item.QuestionId == question.Id);
        if (result is { Skipped: true })
            ImGui.TextDisabled("Skipped. No point.");
        else if (result?.PlayerId is not null)
        {
            var holder = progress.Players.FirstOrDefault(player => player.PlayerId == result.PlayerId);
            ImGui.TextColored(ThemeHolder.Mint, "Point: " + (holder is null ? "Unknown" : UnoTournament.Label(holder.Name, holder.World)));
        }
        else
            ImGui.TextDisabled("No point yet.");

        if (Chrome.Accent("Award 1 point"))
            Give(app, ev, game, question.Id, app.Session.TriviaPlayerId);
        Chrome.Beside("Announce the point");
        if (Chrome.Button("Announce the point##" + question.Id))
            AnnouncePoint(app, game, progress, question);
        Chrome.Beside("Skip question");
        if (Chrome.Button("Skip question"))
            Try(app, ev, game, edit => TriviaScore.Skip(edit, question.Id));
        if (result is { Skipped: true })
        {
            Chrome.Beside("Restore question");
            if (Chrome.Button("Restore question"))
                Try(app, ev, game, edit => TriviaScore.Restore(edit, question.Id));
        }

        if (result is { Skipped: false, PlayerId: not null } && !string.IsNullOrWhiteSpace(app.Session.TriviaPlayerId) && app.Session.TriviaPlayerId != result.PlayerId)
        {
            Chrome.Beside("Reassign point");
            if (Chrome.Button("Reassign point"))
                GiveMove(app, ev, game, question.Id, app.Session.TriviaPlayerId);
        }

        ImGui.Spacing();
        if (Chrome.Button("Previous question"))
            Edit(app, ev, game, edit => TriviaScore.Move(game, edit, -1));
        Chrome.Beside("Next question");
        if (Chrome.Button("Next question"))
            Edit(app, ev, game, edit => TriviaScore.Move(game, edit, 1));

        ImGui.Spacing();
        if (Chrome.Button("End trivia"))
        {
            var state = app.Store.StateFor(ev.EventId);
            var live = HostController.EditGame(state, game.InstanceId);
            var message = TriviaScore.Finish(ev, game, live, state);
            if (message is null)
            {
                var ready = TriviaScore.FinalResults(TriviaScore.Board(live), TriviaScore.PrizeLabel(ev, game));
                if (ready.Count > 0)
                    ImGui.SetClipboardText(ready[0]);
                app.Store.MarkState(ev.EventId);
                app.Note(ready.Count > 0
                    ? "Trivia is complete. The winner announcement is copied."
                    : "Trivia is complete.");
            }
            else
            {
                app.Fail(message);
            }
        }
    }

    private static void People(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, string? questionId)
    {
        Chrome.Section("Players");
        TellWordBox.Draw(game.TellWord, value => game.TellWord = value, () => app.Store.MarkEvent(ev.EventId));
        var word = TellSignup.Word(game);
        Chrome.Badge(progress.RegistrationOpen ? "Registration open" : "Registration closed", progress.RegistrationOpen ? ThemeHolder.Mint : ThemeHolder.Gold);
        ImGui.SameLine();
        if (!progress.RegistrationOpen && Chrome.Accent("Open registration"))
        {
            if (word.Length == 0)
                app.Fail("Enter a tell word first.");
            else
            {
                Edit(app, ev, game, edit => edit.RegistrationOpen = true);
                app.Note("Registration is open. A tell that includes " + word + " will add that character. Capitals and lowercase both count.");
            }
        }
        else if (progress.RegistrationOpen && Chrome.Button("Close registration"))
        {
            Edit(app, ev, game, edit => edit.RegistrationOpen = false);
            app.Note("Registration is closed.");
        }

        TellWordBox.Shout(app, game);

        var ears = TriviaScore.Listening(app.Store);
        var hearing = ears?.Game.InstanceId == game.InstanceId
            && TriviaScore.Remaining(progress, ears.Value.QuestionId ?? "", DateTimeOffset.Now) is > 0;
        Chrome.Muted(hearing
            ? "Listening while the timer runs. Only players who registered by tell are counted."
            : "Trivia hears registered players only while this question's timer is running.");
        var search = app.Session.TriviaSearch;
        if (Chrome.Field("Find a player", search, value => app.Session.TriviaSearch = value ?? ""))
            _ = search;
        var name = app.Session.TriviaName;
        if (Chrome.Field("Character name", name, value => app.Session.TriviaName = value ?? ""))
            _ = name;
        if (Chrome.Button("Add player") && !string.IsNullOrWhiteSpace(app.Session.TriviaName))
        {
            var person = app.Session.TriviaName;
            Edit(app, ev, game, edit => TriviaScore.Ensure(edit, person, null));
            app.Session.TriviaName = "";
        }

        var needle = app.Session.TriviaSearch.Trim();
        foreach (var row in TriviaScore.Board(progress))
        {
            if (needle.Length > 0 && !row.Label.Contains(needle, StringComparison.OrdinalIgnoreCase))
                continue;

            ImGui.PushID(row.PlayerId);
            if (ImGui.Selectable(row.Label + "##pick", app.Session.TriviaPlayerId == row.PlayerId))
                app.Session.TriviaPlayerId = row.PlayerId;
            ImGui.PopID();
        }

        if (!string.IsNullOrWhiteSpace(questionId) && Chrome.Button("Remove a point") && app.Session.TriviaPlayerId is not null)
            Try(app, ev, game, edit => TriviaScore.RemoveLatest(edit, app.Session.TriviaPlayerId));
        ImGui.SameLine();
        if (Chrome.Button("Undo last point"))
            Try(app, ev, game, edit => TriviaScore.Undo(edit));

        var confirming = app.Session.ManualPointId is not null && app.Session.ManualPointId == app.Session.TriviaPlayerId;
        if (!confirming)
        {
            ImGui.SameLine();
            if (Chrome.Button("Add 1 manual point") && app.Session.TriviaPlayerId is not null)
                app.Session.ManualPointId = app.Session.TriviaPlayerId;
            return;
        }

        var who = "this player";
        foreach (var row in TriviaScore.Board(progress))
        {
            if (row.PlayerId != app.Session.TriviaPlayerId)
                continue;
            who = row.Label;
            break;
        }
        ImGui.Spacing();
        ImGui.TextWrapped("Add 1 point for " + who + " that is not tied to a question?");
        if (Chrome.Accent("Add point"))
        {
            var playerId = app.Session.TriviaPlayerId!;
            app.Session.ManualPointId = null;
            Try(app, ev, game, edit => TriviaScore.Adjust(edit, playerId, 1));
        }

        ImGui.SameLine();
        if (Chrome.Button("Cancel"))
            app.Session.ManualPointId = null;
    }

    private static void Heard(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, string? questionId)
    {
        Chrome.Section("Recent answers");
        var all = app.Session.TriviaAllAnswers;
        if (ImGui.Checkbox("Show every question", ref all))
            app.Session.TriviaAllAnswers = all;
        var heard = progress.Trivia?.Heard ?? [];
        var shown = heard.Where(item => all || item.QuestionId == questionId).OrderBy(item => item.Order).ToList();
        if (shown.Count == 0)
        {
            Chrome.Muted("No answers yet. The first line is the first one received.");
            return;
        }

        AnswerRows.Draw("trivia-heard", shown, "Award", item =>
        {
            var target = item.QuestionId ?? questionId;
            if (target is null)
            {
                app.Fail("Open a question before awarding a point.");
                return;
            }

            string? playerId = null;
            Edit(app, ev, game, edit => playerId = TriviaScore.Ensure(edit, item.Name, item.World).PlayerId);
            if (playerId is null)
                return;

            app.Session.TriviaPlayerId = playerId;
            Give(app, ev, game, target, playerId);
        });
    }

    private static void Board(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, IReadOnlyList<TriviaRow> rows)
    {
        Chrome.Section("Leaderboard");
        if (rows.Count == 0)
        {
            Chrome.Muted("No players yet.");
            return;
        }

        if (ImGui.BeginTable("trivia-board", 4))
        {
            ImGui.TableSetupColumn("Rank");
            ImGui.TableSetupColumn("Player");
            ImGui.TableSetupColumn("Points");
            ImGui.TableSetupColumn("Correct");
            ImGui.TableHeadersRow();
            foreach (var row in rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var color = row.Rank == 1 ? ThemeHolder.Gold : ThemeHolder.Text;
                ImGui.TextColored(color, row.Rank.ToString());
                ImGui.TableNextColumn();
                ImGui.TextColored(color, row.Label);
                ImGui.TableNextColumn();
                ImGui.TextColored(color, row.Points.ToString());
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Correct.ToString());
            }

            ImGui.EndTable();
        }

        var leaders = rows.Where(row => row.Rank == 1).ToList();
        if (leaders.Count > 1)
        {
            ImGui.TextColored(ThemeHolder.Gold, "Tiebreaker needed.");
            var filed = TriviaScore.Questions(game, progress.Trivia).FirstOrDefault(question => question.Extra);
            if (!string.IsNullOrWhiteSpace(filed.Id))
            {
                if (Chrome.Accent("Open tiebreaker"))
                    Edit(app, ev, game, edit => TriviaScore.OpenTiebreak(game, edit));
            }
            else
            {
                var prompt = app.Session.TiePrompt;
                if (Chrome.Field("Tiebreaker question", prompt, value => app.Session.TiePrompt = value ?? ""))
                    _ = prompt;
                var answer = app.Session.TieAnswer;
                if (Chrome.Field("Tiebreaker answer", answer, value => app.Session.TieAnswer = value ?? ""))
                    _ = answer;
                if (Chrome.Accent("Add tiebreaker") && !string.IsNullOrWhiteSpace(app.Session.TiePrompt))
                {
                    var text = app.Session.TiePrompt;
                    var hidden = app.Session.TieAnswer;
                    Edit(app, ev, game, edit => TriviaScore.AddTiebreak(game, edit, text, hidden));
                    app.Session.TiePrompt = "";
                    app.Session.TieAnswer = "";
                    app.Note("Tiebreaker added. Award one point when someone gets it.");
                }
            }
        }

        if (progress.Trivia is { Ended: true } && leaders.Count == 1)
        {
            ImGui.Spacing();
            ImGui.TextColored(ThemeHolder.Gold, "Champion");
            ImGui.TextUnformatted(leaders[0].Label + "  ·  " + leaders[0].Points + " points");
            ImGui.TextDisabled(TriviaScore.PrizeLabel(ev, game));
        }
    }

    private static void Copies(HorizonApp app, EventDocument ev, GameInstance game, IReadOnlyList<TriviaRow> rows, int done, int left)
    {
        Chrome.Muted("Copy scores to chat, then paste them in. Nothing is sent from here.");
        var prize = TriviaScore.PrizeLabel(ev, game);
        Copy(app, "trivia-top-" + game.InstanceId, "Copy top 3", TriviaScore.TopThree(rows, done, left));
        ImGui.SameLine();
        Copy(app, "trivia-all-" + game.InstanceId, "Copy all scores", TriviaScore.AllScores(rows));
        ImGui.SameLine();
        Copy(app, "trivia-now-" + game.InstanceId, "Copy current standings", TriviaScore.Standings(rows, left));
        Copy(app, "trivia-final-" + game.InstanceId, "Copy final results", TriviaScore.FinalResults(rows, prize));
    }

    private static void Copy(HorizonApp app, string key, string label, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            if (Chrome.Button(label + "##" + key))
                app.Fail("There are no scores to copy yet.");
            return;
        }

        if (lines.Any(line => line.Length > TriviaScore.YellLimit))
            ImGui.TextDisabled("One shout is longer than chat allows. The names were not shortened.");
        ChatCopy.Button(app, key, lines, label, "There are no scores to copy yet.");
    }

    public static void Clock(HorizonApp app, EventDocument ev, GameInstance game, string questionId, float fontScale, string pasted = "question")
    {
        var state = app.Store.StateFor(ev.EventId);
        var live = HostController.EditGame(state, game.InstanceId);
        if (live.Trivia is { Ended: true })
            return;

        var now = DateTimeOffset.Now;
        var running = live.Trivia is { TimerQuestionId: var timed, TimerStarted: not null } && timed == questionId;
        var key = running ? questionId + "\u001f" + live.Trivia!.TimerStarted!.Value.UtcTicks : null;
        var owned = key is not null && app.Session.TriviaYells.ContainsKey(key);
        if (owned)
            YellCountdown(app, key!, live, questionId, now);

        var clock = running
            ? TriviaScore.ReadClock(live, questionId, now)
            : TriviaScore.ReadClock(new GameProgress(), questionId, now);
        var boost = clock.Final ? 2.8f : clock.Done ? 2.2f : 1.8f;
        ImGui.SetWindowFontScale(Math.Max(0.8f, fontScale) * boost);
        var color = clock.Final || clock.Done ? ThemeHolder.Pink : ThemeHolder.Gold;
        ImGui.TextColored(color, clock.Label);
        ImGui.SetWindowFontScale(fontScale);
        if (!running)
            ImGui.TextDisabled("The timer starts when this " + pasted + " is pasted in chat.");
        else if (clock.Final)
            ImGui.TextDisabled("Last three seconds");
        else if (clock.Done)
            ImGui.TextDisabled("Time is up");
        ImGui.TextDisabled("Shouts last call at 15 seconds, then 3 at 10, 2 at 6, and 1 at 2.");
        if (app.Sync is { Sharing: true } && running && !owned)
            ImGui.TextDisabled("Start the timer to shout the countdown from this computer.");
        if (Chrome.Button((owned && !clock.Done ? "Restart timer##" : "Start timer##") + questionId))
        {
            var restartedAt = DateTimeOffset.Now;
            TriviaScore.Arm(live, questionId, restartedAt, true);
            app.Store.MarkState(ev.EventId);
            var restartKey = questionId + "\u001f" + live.Trivia!.TimerStarted!.Value.UtcTicks;
            app.Session.TriviaYellKey = restartKey;
            app.Session.TriviaYells[restartKey] = -1;
        }
    }

    private static void YellCountdown(HorizonApp app, string key, GameProgress live, string questionId, DateTimeOffset now)
    {
        var announced = app.Session.TriviaYells.TryGetValue(key, out var prior) ? prior : -1;
        var due = TriviaScore.DueYells(TriviaScore.Remaining(live, questionId, now), announced);
        app.Session.TriviaYells[key] = due.Announced;
        if (due.Lines.Count == 0)
            return;

        try
        {
            foreach (var line in due.Lines)
                CrowdYell.Send(line);
        }
        catch (Exception ex)
        {
            app.Log.Error(ex, "Could not shout the trivia countdown.");
            app.Fail(ex.Message);
        }
    }

    private static void LeaderLine(IReadOnlyList<TriviaRow> rows)
    {
        var leaders = rows.Where(row => row.Rank == 1).ToList();
        if (leaders.Count == 0)
            ImGui.TextDisabled("No leader yet.");
        else if (leaders.Count == 1)
            ImGui.TextColored(ThemeHolder.Gold, "Leader: " + leaders[0].Label + " (" + leaders[0].Points + ")");
        else
            ImGui.TextColored(ThemeHolder.Gold, "Tied: " + string.Join(", ", leaders.Select(row => row.Label)) + " (" + leaders[0].Points + ")");
    }

    public static void AnnouncePoint(HorizonApp app, GameInstance game, GameProgress progress, TriviaQuestion question)
    {
        var lines = TriviaScore.PointYell(game, progress, question);
        if (lines.Count == 0)
        {
            app.Fail("Award the point before announcing it.");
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
            app.Log.Error(ex, "Could not shout the trivia point.");
            app.Fail(ex.Message);
        }
    }

    private static void Give(HorizonApp app, EventDocument ev, GameInstance game, string questionId, string? playerId)
    {
        if (playerId is null)
        {
            app.Fail("Choose the player who answered first.");
            return;
        }

        Try(app, ev, game, edit => TriviaScore.Award(edit, questionId, playerId));
    }

    private static void GiveMove(HorizonApp app, EventDocument ev, GameInstance game, string questionId, string playerId) =>
        Try(app, ev, game, edit => TriviaScore.Reassign(edit, questionId, playerId));

    private static void Try(HorizonApp app, EventDocument ev, GameInstance game, Func<GameProgress, string?> change)
    {
        string? message = null;
        var state = app.Store.StateFor(ev.EventId);
        var progress = HostController.EditGame(state, game.InstanceId);
        message = change(progress);
        TriviaScore.LinkPrize(ev, game, progress, state);
        app.Store.MarkState(ev.EventId);
        if (message is not null)
            app.Fail(message);
    }

    private static void Edit(HorizonApp app, EventDocument ev, GameInstance game, Action<GameProgress> change)
    {
        var state = app.Store.StateFor(ev.EventId);
        var progress = HostController.EditGame(state, game.InstanceId);
        change(progress);
        app.Store.MarkState(ev.EventId);
    }
}

internal static class AnswerRows
{
    public static void Draw(string id, IReadOnlyList<TriviaHeard> items, string action, Action<TriviaHeard> award)
    {
        var line = ImGui.GetFrameHeightWithSpacing();
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.SizingStretchProp;
        var height = 0f;
        if (items.Count > 8)
        {
            flags |= ImGuiTableFlags.ScrollY;
            height = line * 9f;
        }

        if (!ImGui.BeginTable(id, 4, flags, new Vector2(0f, height)))
            return;

        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 36f);
        ImGui.TableSetupColumn("Player", ImGuiTableColumnFlags.WidthStretch, 0.42f);
        ImGui.TableSetupColumn("Answer", ImGuiTableColumnFlags.WidthStretch, 0.58f);
        ImGui.TableSetupColumn("##award", ImGuiTableColumnFlags.WidthFixed, Math.Max(76f, ImGui.CalcTextSize(action).X + 28f));
        ImGui.TableHeadersRow();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            ImGui.TableNextRow();
            ImGui.PushID(index);
            ImGui.TableNextColumn();
            Cell(item.Order.ToString(), ThemeHolder.Muted);
            ImGui.TableNextColumn();
            Cell(UnoTournament.Label(item.Name, item.World), ThemeHolder.Text);
            ImGui.TableNextColumn();
            var message = (item.Message ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            Cell(message.Length == 0 ? "—" : message, ThemeHolder.Mint);
            ImGui.TableNextColumn();
            if (ImGui.Button(action))
                award(item);
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private static void Cell(string text, Vector4 color)
    {
        ImGui.AlignTextToFramePadding();
        var wrap = ImGui.GetCursorPos().X + Math.Max(8f, ImGui.GetContentRegionAvail().X);
        ImGui.PushTextWrapPos(wrap);
        ImGui.TextColored(color, text);
        ImGui.PopTextWrapPos();
    }
}

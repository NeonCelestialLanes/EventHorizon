using System.Numerics;
using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class NameSomethingPanel
{
    public static void Draw(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        var live = Bind(app, game, progress);
        Teams(app, ev, game, progress, live);
        var round = NameSomething.Current(game, progress);
        if (round is null)
        {
            Chrome.Section("Question");
            if (game.Rounds.Count == 0)
                Chrome.Muted("This game file has no questions. Start each answer with its points, like 30 Hello, then import it again.");
            else
                ImGui.TextColored(ThemeHolder.Gold, NameSomething.ScoreBody(progress));
            return;
        }

        Question(app, ev, game, progress, live, round);
    }

    public static void Compact(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        var live = Bind(app, game, progress);
        ImGui.TextColored(ThemeHolder.Gold, NameSomething.Team(live, "A") + " " + live.ScoreA);
        ImGui.SameLine();
        ImGui.TextColored(ThemeHolder.Gold, NameSomething.Team(live, "B") + " " + live.ScoreB);
        var round = NameSomething.Current(game, progress);
        if (round is null)
            return;

        if (!string.IsNullOrWhiteSpace(round.Prompt))
            ImGui.TextWrapped(round.Prompt);
        ChatCopy.Button(app, "survey-q-" + game.InstanceId, NameSomething.QuestionShout(game, progress), "Copy question", "This question is empty.");
        Chrome.Beside("Shout question");
        if (Chrome.Accent("Shout question##survey-compact"))
            Shout(app, NameSomething.QuestionShout(game, progress), "This question is empty.");
    }

    private static void Teams(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, SurveyLive live)
    {
        Chrome.Section("Teams");
        var teamA = app.Session.SurveyTeamA;
        var teamB = app.Session.SurveyTeamB;
        ImGui.SetNextItemWidth(180f);
        if (ImGui.InputText("##survey-a", ref teamA, 80))
            app.Session.SurveyTeamA = teamA;
        ImGui.SameLine();
        ImGui.SetNextItemWidth(180f);
        if (ImGui.InputText("##survey-b", ref teamB, 80))
            app.Session.SurveyTeamB = teamB;
        ImGui.SameLine();
        if (Chrome.Button("Set teams"))
        {
            var a = app.Session.SurveyTeamA.Trim();
            var b = app.Session.SurveyTeamB.Trim();
            Edit(app, ev, game, edit =>
            {
                var survey = NameSomething.Desk(edit);
                survey.TeamA = a;
                survey.TeamB = b;
            });
        }

        ImGui.TextColored(ThemeHolder.Gold, NameSomething.Team(live, "A") + "  " + live.ScoreA);
        ImGui.SameLine();
        ImGui.TextColored(ThemeHolder.Gold, NameSomething.Team(live, "B") + "  " + live.ScoreB);
        ChatCopy.Button(app, "survey-score-" + game.InstanceId, NameSomething.ScoreShout(progress), "Copy the score", "There is no score yet.");
        Chrome.Beside("Shout the score");
        if (Chrome.Button("Shout the score"))
            Shout(app, NameSomething.ScoreShout(progress), "There is no score yet.");
    }

    private static void Question(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, SurveyLive live, GameRound round)
    {
        Chrome.Section("Question");
        ImGui.TextDisabled("Question " + (progress.RoundIndex + 1) + " of " + game.Rounds.Count);
        if (!string.IsNullOrWhiteSpace(round.Prompt))
            ImGui.TextWrapped(round.Prompt);
        ChatCopy.Button(app, "survey-q-" + game.InstanceId + "-" + round.RoundId, NameSomething.QuestionShout(game, progress), "Copy question", "This question is empty.");
        Chrome.Beside("Shout question");
        if (Chrome.Accent("Shout question"))
            Shout(app, NameSomething.QuestionShout(game, progress), "This question is empty.");

        ImGui.Spacing();
        FaceOff(app, ev, game, progress, live);
        Board(app, ev, game, progress, live, round);
    }

    private static void FaceOff(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, SurveyLive live)
    {
        Chrome.Section("Face-off");
        if (live.Awarded.Length > 0)
        {
            ImGui.TextColored(ThemeHolder.Mint, NameSomething.BoardBody(game, progress));
            ChatCopy.Button(app, "survey-board-" + game.InstanceId, NameSomething.BoardShout(game, progress), "Copy the board", "This board is still open.");
            Chrome.Beside("Shout the board");
            if (Chrome.Accent("Shout the board"))
                Shout(app, NameSomething.BoardShout(game, progress), "This board is still open.");
            ImGui.Spacing();
            if (Chrome.Button("Next question"))
                Try(app, ev, game, edit => NameSomething.Next(game, edit));
            return;
        }

        if (live.Playing.Length == 0)
        {
            Chrome.Muted("Pick the team that wins the face-off.");
            if (Chrome.Button(NameSomething.Team(live, "A") + " plays"))
                Try(app, ev, game, edit => NameSomething.Play(edit, "A"));
            Chrome.Beside(NameSomething.Team(live, "B") + " plays");
            if (Chrome.Button(NameSomething.Team(live, "B") + " plays"))
                Try(app, ev, game, edit => NameSomething.Play(edit, "B"));
            return;
        }

        var playing = NameSomething.Team(live, live.Playing);
        if (live.Stealing)
            ImGui.TextColored(ThemeHolder.Pink, NameSomething.Team(live, NameSomething.Other(live.Playing)) + " can steal.");
        else
            ImGui.TextUnformatted(playing + " is playing.");

        if (live.Revealed.Count == 0 && live.Strikes == 0)
        {
            if (Chrome.Button("Pass"))
                Try(app, ev, game, edit => NameSomething.Pass(edit));
            Chrome.Beside("Back to face-off");
            if (Chrome.Button("Back to face-off"))
                Try(app, ev, game, edit => NameSomething.FaceOff(edit));
        }

        ImGui.TextUnformatted("Strikes  " + new string('X', live.Strikes) + new string('·', 3 - live.Strikes));
        if (!live.Stealing && Chrome.Button("Strike"))
            Try(app, ev, game, edit => NameSomething.Strike(edit));
        if (live.Strikes > 0)
        {
            Chrome.Beside("Undo strike");
            if (Chrome.Button("Undo strike"))
                Try(app, ev, game, edit => NameSomething.UndoStrike(edit));
        }

        if (live.Stealing)
        {
            if (app.Session.SurveyConfirm == "miss")
            {
                ImGui.TextWrapped("The steal missed. Close this board?");
                if (Chrome.Accent("Close the board"))
                {
                    app.Session.SurveyConfirm = null;
                    Try(app, ev, game, edit => NameSomething.Miss(game, edit));
                }

                Chrome.Beside("Cancel");
                if (Chrome.Button("Cancel##survey-miss"))
                    app.Session.SurveyConfirm = null;
            }
            else if (Chrome.Button("Steal missed"))
                app.Session.SurveyConfirm = "miss";
        }
    }

    private static void Board(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, SurveyLive live, GameRound round)
    {
        var answers = NameSomething.Answers(round);
        if (answers.Count == 0)
        {
            Chrome.Muted("This question has no answers. Start each one with its points, like 30 Hello.");
            return;
        }

        ImGui.Spacing();
        Chrome.Section("Board");
        ImGui.TextDisabled("On the board: " + NameSomething.Pot(round, live));
        Chrome.Muted("The room does not see an answer until you reveal it.");
        var confirm = app.Session.SurveyConfirm;
        foreach (var answer in answers)
        {
            var up = live.Revealed.Contains(answer.Index);
            var line = (answer.Index + 1) + "    " + answer.Points + "    " + answer.Label;
            if (up)
            {
                ImGui.TextColored(ThemeHolder.Mint, line);
                if (live.Awarded.Length == 0)
                {
                    ImGui.SameLine();
                    if (Chrome.Button("Put back##survey-" + answer.Index))
                        Try(app, ev, game, edit => NameSomething.Hide(edit, answer.Index));
                }

                continue;
            }

            if (live.Awarded.Length > 0)
            {
                ImGui.TextDisabled(line);
                continue;
            }

            var key = "reveal:" + answer.Index;
            if (confirm == key)
            {
                var taker = live.Stealing ? NameSomething.Team(live, NameSomething.Other(live.Playing)) : NameSomething.Team(live, live.Playing);
                ImGui.TextWrapped("Reveal " + answer.Label + " for " + answer.Points + " to " + taker + "?");
                if (Chrome.Accent("Reveal##survey-yes-" + answer.Index))
                {
                    app.Session.SurveyConfirm = null;
                    Try(app, ev, game, edit => NameSomething.Reveal(game, edit, answer.Index));
                }

                Chrome.Beside("Cancel");
                if (Chrome.Button("Cancel##survey-" + answer.Index))
                    app.Session.SurveyConfirm = null;
                continue;
            }

            if (Chrome.Button("Reveal " + (answer.Index + 1) + "##survey-show-" + answer.Index))
            {
                var finishing = live.Stealing || live.Revealed.Count + 1 >= answers.Count;
                if (finishing)
                    app.Session.SurveyConfirm = key;
                else
                    Try(app, ev, game, edit => NameSomething.Reveal(game, edit, answer.Index));
            }

            ImGui.SameLine();
            ImGui.TextUnformatted(answer.Points + "   " + answer.Label);
        }
    }

    private static SurveyLive Bind(HorizonApp app, GameInstance game, GameProgress progress)
    {
        var live = NameSomething.View(progress);
        if (app.Session.SurveyFor != game.InstanceId)
        {
            app.Session.SurveyFor = game.InstanceId;
            app.Session.SurveyTeamA = live.TeamA;
            app.Session.SurveyTeamB = live.TeamB;
            app.Session.SurveyConfirm = null;
        }

        return live;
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
            app.Note("Announced in yell.");
        }
        catch (Exception ex)
        {
            app.Log.Error(ex, "Could not shout Name Something.");
            app.Fail(ex.Message);
        }
    }
}

using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class DeathrollPanel
{
    public static void Draw(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        game.Tournament ??= new TournamentBoard { Format = "SingleElimination", Seats = 2 };
        var board = game.Tournament;
        board.Seats = 2;
        board.Normalize();
        Chrome.Section("Deathroll");
        Chrome.Muted("Two players per match. Players register with a tell that includes " + TellSignup.Word(game) + ". Capitals and lowercase both count. Click the winner of each match. This does not roll the dice or hand out the prize.");

        if (progress.Winners.Count == 1 && !string.IsNullOrWhiteSpace(progress.Winners[0]))
            Champion(app, ev, game, progress.Winners[0]);

        if (board.Matches.Count == 0)
            Registration(app, ev, game, progress);
        else
            Bracket(app, ev, game, board, progress);
    }

    public static void Compact(GameProgress progress)
    {
        ImGui.TextDisabled("Deathroll");
        if (progress.Winners.Count == 1 && !string.IsNullOrWhiteSpace(progress.Winners[0]))
            ImGui.TextColored(ThemeHolder.Gold, "Champion: " + progress.Winners[0]);
        else
            ImGui.TextUnformatted(progress.Players.Count + (progress.Players.Count == 1 ? " player" : " players"));
    }

    private static void Champion(HorizonApp app, EventDocument ev, GameInstance game, string champion)
    {
        var prize = Prize(ev, game);
        ImGui.TextColored(ThemeHolder.Gold, "Champion");
        ImGui.TextUnformatted(champion);
        ImGui.TextDisabled("Prize");
        ImGui.SameLine();
        ImGui.TextUnformatted(prize);
        var line = Deathroll.Announcement(champion, prize);
        ImGui.TextWrapped(line);
        ChatCopy.Button(app, "deathroll-win-" + game.InstanceId, line, "Copy winner announcement", "The announcement is empty.");
        ImGui.Spacing();
    }

    private static void Registration(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress)
    {
        TellWordBox.Draw(game.TellWord, value => game.TellWord = value, () => app.Store.MarkEvent(ev.EventId));
        Chrome.Badge(progress.RegistrationOpen ? "Registration open" : "Registration closed", progress.RegistrationOpen ? ThemeHolder.Mint : ThemeHolder.Gold);
        ImGui.SameLine();
        ImGui.TextDisabled(progress.Players.Count + (progress.Players.Count == 1 ? " player" : " players"));

        if (!progress.RegistrationOpen && Chrome.Accent("Open registration"))
        {
            Edit(app, ev, game, edit => edit.RegistrationOpen = true);
            app.Note("Registration is open. A tell that includes " + TellSignup.Word(game) + " will add that character. Capitals and lowercase both count.");
        }
        else if (progress.RegistrationOpen && Chrome.Button("Close registration"))
        {
            Edit(app, ev, game, edit => edit.RegistrationOpen = false);
            app.Note("Deathroll registration is closed.");
        }

        TellWordBox.Shout(app, game);

        var name = app.Session.PlayerName;
        if (Chrome.Field("Character name", name, value => app.Session.PlayerName = value ?? ""))
            _ = name;
        var world = app.Session.UnoWorld;
        if (Chrome.Field("World", world, value => app.Session.UnoWorld = value ?? ""))
            _ = world;
        if (Chrome.Button("Add player") && !string.IsNullOrWhiteSpace(app.Session.PlayerName))
        {
            var person = app.Session.PlayerName;
            var home = app.Session.UnoWorld;
            var signup = UnoSignup.NeedsName;
            Edit(app, ev, game, edit => signup = UnoTournament.TryRegister(edit, person, home, fromTell: false, bracketExists: false));
            if (signup == UnoSignup.Added)
            {
                app.Session.PlayerName = "";
                app.Session.UnoWorld = "";
                app.Note(UnoTournament.Label(person, home) + " was added.");
            }
            else
            {
                app.Fail(UnoTournament.Explain(signup, game.Name));
            }
        }

        if (progress.Players.Count == 0)
            Chrome.Muted("No one is registered yet.");

        string? remove = null;
        foreach (var player in progress.Players)
        {
            ImGui.PushID(player.PlayerId);
            ImGui.TextUnformatted(UnoTournament.Label(player.Name, player.World));
            ImGui.SameLine();
            if (Chrome.Button("Remove"))
                remove = player.PlayerId;
            ImGui.PopID();
        }

        if (remove is not null)
            Edit(app, ev, game, edit => edit.Players.RemoveAll(player => player.PlayerId == remove));

        ImGui.Spacing();
        if (Chrome.Accent("Generate bracket"))
        {
            var playing = HostController.EditGame(app.Store.StateFor(ev.EventId), game.InstanceId);
            var message = HostController.BuildDuelBracket(game, playing);
            if (message is null)
            {
                app.Store.MarkEvent(ev.EventId);
                app.Store.MarkState(ev.EventId);
                app.Note("The Deathroll bracket is ready. Every match is two players. A bye moves that player ahead. Registration is closed.");
            }
            else
            {
                app.Fail(message);
            }
        }
    }

    private static void Bracket(HorizonApp app, EventDocument ev, GameInstance game, TournamentBoard board, GameProgress progress)
    {
        Chrome.Muted("Registration is closed. Click a name to record the winner. Click that name again to undo it. A bye moves that player ahead.");
        Chrome.Section("Standings");
        foreach (var row in UnoTournament.Standings(board, progress))
        {
            var color = row.Place == "Champion" ? ThemeHolder.Gold : row.Place == "Eliminated" ? ThemeHolder.Muted : ThemeHolder.Text;
            ImGui.TextColored(color, row.Place);
            ImGui.SameLine();
            ImGui.TextUnformatted(row.Name);
        }

        ImGui.Spacing();
        GameBoard.DrawBracket(app, ev, game, board, progress);
    }

    private static string Prize(EventDocument ev, GameInstance game)
    {
        PrizeEntry? prize = null;
        if (!string.IsNullOrWhiteSpace(game.PrizeId))
            prize = ev.Prizes.FirstOrDefault(item => item.PrizeId == game.PrizeId);
        prize ??= ev.Prizes.FirstOrDefault(item => string.Equals(item.GameInstanceId, game.InstanceId, StringComparison.Ordinal));
        if (prize is null)
            return "the prize";
        return Persistence.Labels.Reward(prize);
    }

    private static void Edit(HorizonApp app, EventDocument ev, GameInstance game, Action<GameProgress> change)
    {
        var progress = HostController.EditGame(app.Store.StateFor(ev.EventId), game.InstanceId);
        change(progress);
        app.Store.MarkState(ev.EventId);
    }
}

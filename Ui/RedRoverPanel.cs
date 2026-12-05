using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class RedRoverPanel
{
    public static void Draw(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress) =>
        Body(app, ev, game, progress, compact: false);

    public static void Compact(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress) =>
        Body(app, ev, game, progress, compact: true);

    private static void Body(HorizonApp app, EventDocument ev, GameInstance game, GameProgress progress, bool compact)
    {
        var live = RedRover.View(progress);
        if (!compact)
            Chrome.Section("Call");

        ImGui.TextWrapped(RedRover.Prompt);
        if (Chrome.Accent("Yell"))
            Yell(app, ev, game);
        Chrome.Beside("Copy");
        if (Chrome.Button("Copy##red-rover"))
        {
            ImGui.SetClipboardText(RedRover.YellLine);
            app.Note("Copied.");
        }

        if (!compact)
        {
            ImGui.Spacing();
            Chrome.Section("Rolls");
            Chrome.Muted("One roll from the person you sent, and one roll from the other team. Keep this game open while they roll.");
        }

        Slot("Sent over", live.Target, live.TargetRoll);
        Slot("Other team", live.Other, live.OtherRoll);
        if (Chrome.Button("Reset rolls"))
            Edit(app, ev, game, edit => RedRover.ResetRolls(edit));
    }

    private static void Slot(string label, string name, int? roll)
    {
        ImGui.Spacing();
        ImGui.TextDisabled(label);
        if (!string.IsNullOrWhiteSpace(name))
            ImGui.TextUnformatted(name.Trim());
        if (roll is int number)
            ImGui.TextColored(ThemeHolder.Gold, number.ToString());
        else
            Chrome.Muted("Waiting for their roll.");
    }

    private static void Yell(HorizonApp app, EventDocument ev, GameInstance game)
    {
        var name = app.TargetName?.Invoke();
        try
        {
            CrowdYell.SendYell(RedRover.YellLine);
            Edit(app, ev, game, edit => RedRover.Arm(edit, name));
            app.Note(string.IsNullOrWhiteSpace(name) ? "Yelled. Target someone so the two rolls can be sorted." : "Yelled for " + name.Trim() + ".");
        }
        catch (Exception ex)
        {
            app.Log.Error(ex, "Could not yell Red Rover.");
            app.Fail(ex.Message);
        }
    }

    private static void Edit(HorizonApp app, EventDocument ev, GameInstance game, Action<GameProgress> edit)
    {
        var progress = HostController.EditGame(app.Store.StateFor(ev.EventId), game.InstanceId);
        edit(progress);
        app.Store.MarkState(ev.EventId);
    }
}

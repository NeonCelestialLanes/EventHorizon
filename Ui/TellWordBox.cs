using EventHorizon.Hosting;
using EventHorizon.Models;

namespace EventHorizon.Ui;

internal static class TellWordBox
{
    public static void Shout(HorizonApp app, GameInstance game)
    {
        Chrome.Beside("Shout");
        if (!Chrome.Button("Shout##tell-" + game.InstanceId))
            return;

        var word = TellSignup.Word(game);
        if (word.Length == 0)
        {
            app.Fail("Enter a tell word first.");
            return;
        }

        var name = string.IsNullOrWhiteSpace(game.Name) ? "the game" : game.Name.Trim();
        var lines = new[]
        {
            "Come play " + name + " with us! /t me " + word + " and I'll add you to the list.",
            name + " is open! /t me " + word + " and jump in.",
            "Want a spot in " + name + "? /t me " + word + " and I'll save you a place.",
        };
        var index = app.Session.TellShout;
        var line = lines[Math.Abs(index % lines.Length)];
        app.Session.TellShout = index + 1;
        try
        {
            CrowdYell.Send(line);
            app.Note("Shouted the tell word.");
        }
        catch (Exception ex)
        {
            app.Log.Error(ex, "Could not shout the tell word.");
            app.Fail(ex.Message);
        }
    }

    public static void Draw(string? word, Action<string?> set, Action saved)
    {
        if (Chrome.Field("Tell word", word, value => set(string.IsNullOrWhiteSpace(value) ? null : value.Trim()), 32))
            saved();

        var shown = (word ?? "").Trim();
        Chrome.Muted(shown.Length == 0
            ? "The word a player includes in a /tell to register. Capitals and lowercase both count. Leave this blank on Uno to keep uno."
            : "Players register when a tell includes " + shown + ". Capitals and lowercase both count.");
    }
}

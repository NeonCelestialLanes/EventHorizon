using EventHorizon.Models;
using EventHorizon.Persistence;

namespace EventHorizon.Hosting;

internal static class TellSignup
{
    public static string Word(GameInstance game)
    {
        var written = (game.TellWord ?? "").Trim();
        if (written.Length > 0)
            return written;

        return UnoTournament.IsUno(game) ? "uno" : Deathroll.Is(game) ? "deathroll" : "";
    }

    public static bool Matches(GameInstance game, string? message) => ContainsWord(message, Word(game));

    public static bool ContainsWord(string? message, string? word)
    {
        var needle = (word ?? "").Trim();
        var text = message ?? "";
        if (needle.Length == 0 || text.Length < needle.Length)
            return false;

        var start = 0;
        while (start <= text.Length - needle.Length)
        {
            var found = text.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
                return false;

            var before = found == 0 || !char.IsLetterOrDigit(text[found - 1]);
            var end = found + needle.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after)
                return true;

            start = found + 1;
        }

        return false;
    }

    public static (EventDocument Event, GameInstance Game)? Find(HorizonStore store, string? message, bool registrationOpen)
    {
        var events = store.Events.Values.ToList();
        var selected = store.SelectedEvent();
        if (selected is not null)
        {
            events.Remove(selected);
            events.Insert(0, selected);
        }

        foreach (var ev in events)
        {
            var state = store.StateFor(ev.EventId);
            foreach (var game in ev.Games)
            {
                if (!Matches(game, message))
                    continue;

                var open = HostController.PeekGame(state, game.InstanceId).RegistrationOpen;
                if (open == registrationOpen)
                    return (ev, game);
            }
        }

        return null;
    }
}

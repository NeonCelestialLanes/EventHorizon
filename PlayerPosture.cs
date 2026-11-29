using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace EventHorizon;

internal static class PlayerPosture
{
    public static bool? Nearby(IObjectTable objects, string name, string? world)
    {
        var wanted = (name ?? "").Trim();
        if (wanted.Length == 0)
            return null;

        var home = string.IsNullOrWhiteSpace(world) ? null : world.Trim();
        bool? standing = null;
        foreach (var obj in objects)
        {
            if (obj is not IPlayerCharacter player)
                continue;
            var theirs = player.Name.TextValue?.Trim() ?? "";
            if (!wanted.Equals(theirs, StringComparison.OrdinalIgnoreCase))
                continue;
            if (home is not null && World(player) is { Length: > 0 } playerWorld && !home.Equals(playerWorld, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Sitting(player))
                return true;
            standing = false;
        }

        return standing;
    }

    private static unsafe bool Sitting(IPlayerCharacter player)
    {
        if (player.Address == nint.Zero)
            return false;

        var character = (Character*)player.Address;
        return character->Mode == CharacterModes.InPositionLoop;
    }

    private static string? World(IPlayerCharacter player)
    {
        try
        {
            if (!player.HomeWorld.IsValid)
                return null;
            var text = player.HomeWorld.Value.Name.ExtractText();
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }
}

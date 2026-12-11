using EventHorizon.Models;

namespace EventHorizon.Hosting;

internal static class ChatLines
{
    public const int YellLimit = 500;

    public const string Command = "/yell ";

    private static readonly string[] Commands = ["/shout", "/yell", "/sh"];

    public static string AsShout(string? line)
    {
        var body = Body(line);
        return body.Length == 0 ? "" : Command + body;
    }

    public static string Body(string? line)
    {
        var text = (line ?? "").Trim();
        foreach (var command in Commands)
        {
            if (text.Length < command.Length || !text.StartsWith(command, StringComparison.OrdinalIgnoreCase))
                continue;
            if (text.Length > command.Length && char.IsLetterOrDigit(text[command.Length]))
                continue;
            return text[command.Length..].Trim();
        }

        return text;
    }

    public static IReadOnlyList<string> Yells(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        var text = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var starts = new List<int>();
        var index = 0;
        while (index < text.Length)
        {
            var found = FindCommand(text, index);
            if (found < 0)
                break;
            starts.Add(found);
            index = found + 1;
        }

        if (starts.Count == 0)
        {
            var plain = Flatten(text);
            return plain.Length == 0 ? [] : [plain];
        }

        var pieces = new List<string>(starts.Count);
        for (var piece = 0; piece < starts.Count; piece++)
        {
            var end = piece + 1 < starts.Count ? starts[piece + 1] : text.Length;
            var body = AsShout(Flatten(text[starts[piece]..end]));
            if (body.Length > Command.Length)
                pieces.Add(body);
        }

        return pieces;
    }

    public static string SectionRoot(IReadOnlyList<ScriptDocument> scripts, string scriptId)
    {
        if (Follow(scriptId, out var root, out _) && scripts.Any(script => script.ScriptId == root))
            return root;
        return scriptId;
    }

    public static IReadOnlyList<string> Section(IReadOnlyList<ScriptDocument> scripts, string? scriptId)
    {
        if (string.IsNullOrWhiteSpace(scriptId))
            return [];

        var root = SectionRoot(scripts, scriptId);
        var members = new List<(int Order, string? Announcement)>();
        foreach (var script in scripts)
        {
            if (script.ScriptId == root)
            {
                members.Add((0, script.Announcement));
                continue;
            }

            if (Follow(script.ScriptId, out var parent, out var number) && parent == root)
                members.Add((number, script.Announcement));
        }

        var prompts = new List<string>();
        foreach (var member in members.OrderBy(item => item.Order))
            prompts.AddRange(Yells(member.Announcement));
        return prompts;
    }

    private static int FindCommand(string text, int index)
    {
        for (var at = index; at < text.Length; at++)
        {
            if (text[at] != '/')
                continue;
            if (at > 0 && !char.IsWhiteSpace(text[at - 1]))
                continue;
            foreach (var command in Commands)
            {
                if (at + command.Length > text.Length)
                    continue;
                if (!text.AsSpan(at, command.Length).Equals(command, StringComparison.OrdinalIgnoreCase))
                    continue;
                var after = at + command.Length;
                if (after < text.Length && char.IsLetterOrDigit(text[after]))
                    continue;
                return at;
            }
        }

        return -1;
    }

    public static bool Follow(string scriptId, out string root, out int number)
    {
        root = "";
        number = 0;
        const string mark = "-chat-";
        var at = scriptId.LastIndexOf(mark, StringComparison.Ordinal);
        if (at <= 0 || at + mark.Length >= scriptId.Length)
            return false;
        if (!int.TryParse(scriptId[(at + mark.Length)..], out number) || number < 1)
            return false;

        root = scriptId[..at];
        return true;
    }

    private static string Flatten(string raw)
    {
        var builder = new System.Text.StringBuilder();
        var space = false;
        foreach (var character in raw)
        {
            if (char.IsWhiteSpace(character))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
                builder.Append(' ');
            builder.Append(character);
            space = false;
        }

        return builder.ToString();
    }
}

using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace EventHorizon;

internal static class CrowdYell
{
    public static unsafe void Send(string line) => SendAs(line, "That shout is longer than chat allows.");

    private static unsafe void SendAs(string line, string tooLong)
    {
        var text = Hosting.ChatLines.AsShout(line);
        if (text.Length <= Hosting.ChatLines.Command.Length)
            throw new InvalidOperationException("There is nothing to announce.");
        if (text.Length > Hosting.ChatLines.YellLimit)
            throw new InvalidOperationException(tooLong);

        var ui = UIModule.Instance();
        if (ui == null)
            throw new InvalidOperationException("Log in before announcing.");

        using var message = new Utf8String();
        message.SetString(text);
        ui->ProcessChatBoxEntry(&message);
    }
}

using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;

namespace EventHorizon.Ui;

/// <summary>
/// Loads the plugin fonts from the Fonts folder.
/// Fonts/Body.ttf is normal text. Fonts/Heading.ttf is titles, and Body is used when it is missing.
/// </summary>
internal sealed class UiFonts : IDisposable
{
    private const float BodySize = 17f;
    private const float HeadingSize = 20f;
    private static readonly int[] DisplaySizes = [28, 32, 36, 42, 48];

    private readonly IFontHandle? body;
    private readonly IFontHandle? heading;
    private readonly IFontHandle[] display;
    private IFontHandle? displayPushed;

    public UiFonts(IDalamudPluginInterface plugin, string? directory)
    {
        Instance = this;
        this.BodyPath = Find(directory, "Body");
        var headingPath = Find(directory, "Heading") ?? this.BodyPath;
        this.body = Make(plugin, this.BodyPath, BodySize);
        this.heading = Make(plugin, headingPath, HeadingSize);
        this.display = headingPath is null ? [] : DisplaySizes.Select(size => Make(plugin, headingPath, size)!).ToArray();
    }

    public static UiFonts? Instance { get; private set; }

    public string? BodyPath { get; }

    public bool PushBody()
    {
        if (this.body is not { Available: true })
            return false;

        this.body.Push();
        return true;
    }

    public void PopBody() => this.body?.Pop();

    public bool PushHeading()
    {
        if (this.heading is not { Available: true })
            return false;

        this.heading.Push();
        return true;
    }

    public void PopHeading() => this.heading?.Pop();

    public bool PushDisplay(float uiScale)
    {
        this.PopDisplay();
        if (this.display.Length == 0)
            return false;

        var target = 32f * Math.Clamp(uiScale, 0.8f, 1.6f);
        var best = 0;
        var bestDistance = float.MaxValue;
        for (var index = 0; index < DisplaySizes.Length; index++)
        {
            var distance = MathF.Abs(DisplaySizes[index] - target);
            if (distance >= bestDistance)
                continue;
            best = index;
            bestDistance = distance;
        }

        var font = this.display[best];
        if (font is not { Available: true })
            return false;

        font.Push();
        this.displayPushed = font;
        return true;
    }

    public void PopDisplay()
    {
        this.displayPushed?.Pop();
        this.displayPushed = null;
    }

    public void Dispose()
    {
        this.PopDisplay();
        if (ReferenceEquals(Instance, this))
            Instance = null;
        this.body?.Dispose();
        this.heading?.Dispose();
        foreach (var font in this.display)
            font.Dispose();
    }

    private static string? Find(string? directory, string name)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return null;

        foreach (var extension in new[] { ".ttf", ".otf" })
        {
            var path = Path.Combine(directory, "Fonts", name + extension);
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    private static IFontHandle? Make(IDalamudPluginInterface plugin, string? path, float size)
    {
        if (path is null)
            return null;

        return plugin.UiBuilder.FontAtlas.NewDelegateFontHandle(builder => builder.OnPreBuild(toolkit =>
        {
            var config = new SafeFontConfig { SizePx = size };
            var face = toolkit.AddFontFromFile(path, config);
            config.MergeFont = face;
            toolkit.AddGameSymbol(config);
            toolkit.Font = face;
        }));
    }
}

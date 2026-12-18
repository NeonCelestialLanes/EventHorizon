using System.Numerics;
using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class GamePicker
{
    public static void Draw(HorizonApp app, MainWindow window)
    {
        if (Chrome.Button("Import game"))
            window.Pick("Import game", path => app.BeginImport("game", path));

        var ev = app.Store.SelectedEvent();
        if (ev is not null && app.Store.Games.Count > 0)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(260);
            if (ImGui.BeginCombo("##add-saved-game", "Add a saved game"))
            {
                foreach (var game in app.Store.Games.Values.OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    if (!ImGui.Selectable(game.Name + "##" + game.TemplateId))
                        continue;

                    app.Store.AddGameToEvent(ev, game);
                    app.Note("Added " + game.Name + " to " + ev.EventName + ".");
                }

                ImGui.EndCombo();
            }
        }

        ImGui.Spacing();
    }
}

internal static class EventScriptPanel
{
    public static void Draw(HorizonApp app, EventDocument ev)
    {
        if (ev.Scripts.Count == 0)
        {
            Chrome.Muted("This event has no scripts.");
            return;
        }

        var search = app.Session.ScriptSearch;
        ImGui.SetNextItemWidth(220);
        if (ImGui.InputText("Search##event-scripts", ref search, 80))
            app.Session.ScriptSearch = search;
        var scripts = ev.Scripts
            .Where(script => Matches(script.Title + " " + script.SpokenText + " " + script.Announcement, app.Session.ScriptSearch))
            .OrderBy(script => script.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (scripts.Count == 0)
        {
            Chrome.Muted("No scripts match.");
            return;
        }

        if (scripts.All(script => script.ScriptId != app.Session.EventScriptId))
            app.Session.EventScriptId = scripts[0].ScriptId;

        ImGui.BeginChild("script-list", new Vector2(240, 0), true);
        foreach (var script in scripts)
        {
            if (ImGui.Selectable(script.Title + "##" + script.ScriptId, app.Session.EventScriptId == script.ScriptId))
                app.Session.EventScriptId = script.ScriptId;
        }

        ImGui.EndChild();
        ImGui.SameLine();
        ImGui.BeginChild("script-reader", new Vector2(0, 0), false);
        Read(app, ev, scripts.First(script => script.ScriptId == app.Session.EventScriptId));
        ImGui.EndChild();
    }

    private static void Read(HorizonApp app, EventDocument ev, ScriptDocument script)
    {
        ImGui.TextUnformatted(script.Title);
        ImGui.SameLine();
        ImGui.TextDisabled(Persistence.Labels.Spaced(script.Category.ToString()));
        if (!string.IsNullOrWhiteSpace(script.StageDirections))
        {
            ImGui.TextColored(ThemeHolder.Gold, "Stage");
            ImGui.TextWrapped(script.StageDirections);
        }

        var scriptScale = app.Store.Config.UiScale;
        ImGui.SetWindowFontScale(1f);
        var scriptFont = app.ScriptFace?.Push(scriptScale, app.Store.Config.ScriptFontScale) == true;
        if (!scriptFont)
            ImGui.SetWindowFontScale(scriptScale);
        ImGui.TextWrapped(string.IsNullOrWhiteSpace(script.SpokenText) ? "This script has no spoken text." : script.SpokenText);
        if (scriptFont)
            app.ScriptFace?.Pop();
        ImGui.SetWindowFontScale(scriptScale);
        ImGui.Spacing();
        if (!string.IsNullOrWhiteSpace(script.HostNotes))
            Chrome.Muted(script.HostNotes);
        var prompts = ScriptSpeech.Paragraphs(ev.Scripts, script.ScriptId);
        if (prompts.Count == 0)
        {
            if (Chrome.Button("Copy announcement##" + script.ScriptId))
                app.Fail("This script has no chat announcement.");
        }
        else
        {
            for (var paragraphIndex = 0; paragraphIndex < prompts.Count; paragraphIndex++)
            {
                var paragraph = prompts[paragraphIndex];
                for (var part = 0; part < paragraph.Parts.Count; part++)
                {
                    var caption = prompts.Count == 1 && paragraph.Parts.Count == 1
                        ? "Copy announcement"
                        : "Copy " + (paragraphIndex + 1) + (paragraph.Parts.Count == 1 ? "" : " part " + (part + 1));
                    if (!Chrome.Button(caption + "##lib-" + script.ScriptId + "-" + paragraphIndex + "-" + part))
                        continue;
                    ImGui.SetClipboardText(paragraph.Parts[part]);
                    app.Note("Copied.");
                }
            }
        }

        ImGui.SameLine();
        var state = app.Store.StateFor(ev.EventId);
        var read = state.ReadScriptIds.Contains(script.ScriptId);
        if (Chrome.Button(read ? "Mark unread" : "Mark as read"))
        {
            if (read)
                state.ReadScriptIds.Remove(script.ScriptId);
            else
                state.ReadScriptIds.Add(script.ScriptId);
            app.Store.MarkState(ev.EventId);
        }

        if (read)
        {
            ImGui.SameLine();
            Chrome.Badge("Read", ThemeHolder.Mint);
        }
    }

    private static bool Matches(string haystack, string search) =>
        string.IsNullOrWhiteSpace(search) || haystack.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);
}

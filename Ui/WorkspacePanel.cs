using System.Numerics;
using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Persistence;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class WorkspacePanel
{
    private static readonly string[] Tabs = ["Overview", "Schedule", "DJs", "Scripts", "Contests", "Prizes", "Notes"];

    public static void Draw(HorizonApp app, MainWindow window, EventDocument ev)
    {
        Banners.Draw(app, ev);
        foreach (var tab in Tabs)
        {
            var width = Math.Max(78f, ImGui.CalcTextSize(tab).X + 18f);
            if (ImGui.Selectable(tab, app.Store.Config.WorkspaceTab == tab, ImGuiSelectableFlags.None, new Vector2(width, 26)))
            {
                app.Store.Config.WorkspaceTab = tab;
                app.Store.MarkConfig();
            }

            ImGui.SameLine();
        }

        ImGui.NewLine();
        ImGui.Spacing();
        switch (app.Store.Config.WorkspaceTab)
        {
            case "Schedule":
                SchedulePanel.Draw(app, ev);
                break;
            case "DJs":
                DjPanel.Draw(app, ev);
                break;
            case "Scripts":
                EventScriptPanel.Draw(app, ev);
                break;
            case "Contests":
                ContestPanel.Draw(app, ev);
                break;
            case "Prizes":
                PrizePanel.Draw(app, ev);
                break;
            case "Notes":
                NotesPanel.Draw(app, ev, generalToggle: false);
                break;
            default:
                Overview(app, window, ev);
                break;
        }
    }

    private static void Overview(HorizonApp app, MainWindow window, EventDocument ev)
    {
        Chrome.Section("Event");
        if (!string.IsNullOrWhiteSpace(ev.Description))
            ImGui.TextWrapped(ev.Description);
        Chrome.Line("Date", EventClock.FormatDate(ev.Date));
        Chrome.Line("Time", EventClock.FormatClock(ev.Date, ev.StartTime, ev.Timezone) + " – " + EventClock.FormatClock(ev.Date, ev.EndTime, ev.Timezone));
        Chrome.Line("Timezone", ev.Timezone);
        if (!EventClock.TryGetZone(ev.Timezone, out _))
            ImGui.TextColored(ThemeHolder.Gold, "That timezone was not found on this computer.");
        Chrome.Line("Organizer", ev.Organizer);
        Chrome.Section("Venue");
        Chrome.Line("Where", Labels.Location(ev));
        if (!string.IsNullOrWhiteSpace(ev.Venue.Notes))
            Chrome.Muted(ev.Venue.Notes);
        EventActions.TeleportButton(app, ev, "venue");
        Chrome.Section("Staff");
        if (ev.Staff.Count == 0)
            Chrome.Muted("No staff are listed on this event.");
        foreach (var staff in ev.Staff)
            ImGui.BulletText(staff.Name + (string.IsNullOrWhiteSpace(staff.Role) ? "" : "  ·  " + staff.Role));

        ImGui.Spacing();
        if (Chrome.Button("Open event folder"))
            app.OpenPath(app.Store.EventsDir);
        ImGui.SameLine();
        if (Chrome.Button("Reload from disk"))
            app.ReloadSelected();
        ImGui.SameLine();
        if (Chrome.Button("Export"))
        {
            var id = ev.EventId;
            window.SaveAs("Export event", id + ".json", path =>
            {
                app.Store.ExportEvent(id, path);
                app.Note("Exported the event.");
            });
        }

        ImGui.SameLine();
        EventActions.ResetButton(app, ev);
        ImGui.SameLine();
        EventActions.EndButton(app, ev);
        ImGui.SameLine();
        EventActions.ArchiveButton(app, ev);
        ImGui.SameLine();
        EventActions.DeleteButton(app, ev);
    }
}

internal static class EventActions
{
    public static void DeleteButton(HorizonApp app, EventDocument ev)
    {
        if (!Chrome.Tone("Delete event", ThemeHolder.Red))
            return;

        var id = ev.EventId;
        var name = ev.EventName;
        app.Ask("Delete " + name + "? The event file and its live progress are removed. A backup is kept.", () =>
        {
            app.Store.DeleteEvent(id);
            app.Note("Deleted " + name + ".");
        });
    }

    public static void TeleportButton(HorizonApp app, EventDocument ev, string scope)
    {
        if (!Chrome.Button("Teleport to venue##" + scope))
            return;

        if (app.Travel is null)
        {
            app.Fail("Teleport isn't available.");
            return;
        }

        app.Travel.Go(app, ev.Venue);
    }

    public static void ArchiveButton(HorizonApp app, EventDocument ev)
    {
        var archived = ev.Status == EventStatus.Archived;
        if (!Chrome.Button(archived ? "Unarchive" : "Archive party"))
            return;

        var id = ev.EventId;
        var name = ev.EventName;
        if (archived)
        {
            app.Store.Unarchive(id);
            app.Note(name + " is back with the other parties.");
            return;
        }

        app.Store.Archive(id);
        app.Session.DueCueId = null;
        app.Note("Archived " + name + ".");
    }

    public static void EndButton(HorizonApp app, EventDocument ev)
    {
        var state = app.Store.StateFor(ev.EventId);
        if (ev.Status == EventStatus.Completed && !state.Hosting)
            return;

        if (!Chrome.Tone("End party", ThemeHolder.Pink))
            return;

        var id = ev.EventId;
        var name = ev.EventName;
        app.Ask("End " + name + "? Hosting stops and the party is marked completed. The schedule, scores, and scripts stay.", () =>
        {
            app.Store.EndParty(id);
            app.Session.DueCueId = null;
            app.Note(name + " has ended.");
        });
    }

    public static void ResetButton(HorizonApp app, EventDocument ev)
    {
        if (!Chrome.Tone("Reset party", ThemeHolder.Gold))
            return;

        var id = ev.EventId;
        var name = ev.EventName;
        app.Ask("Start " + name + " over? The current activity, completed blocks, revealed answers, scores, winners, and clues go back to the beginning. The schedule, scripts, and games stay. A backup of this run is kept.", () =>
        {
            app.Store.ResetParty(id);
            app.Note(name + " is ready to host from the start.");
        });
    }
}

internal static class SchedulePanel
{
    public static void Draw(HorizonApp app, EventDocument ev)
    {
        var state = app.Store.StateFor(ev.EventId);
        var now = DateTimeOffset.Now;
        var suggested = ScheduleOrder.Suggested(ev, state, now);
        if (suggested is not null && suggested.ActivityId != state.CurrentActivityId)
            Chrome.Muted("Clock suggestion: " + suggested.Title + " looks current. Nothing is marked complete automatically.");

        var ordered = ScheduleOrder.Spoken(ev);
        for (var index = 0; index < ordered.Count; index++)
            Row(app, ev, state, ordered[index]);
    }

    private static void Row(HorizonApp app, EventDocument ev, LiveEventState state, ScheduleActivity activity)
    {
        var status = ScheduleOrder.StatusOf(activity, state);
        var color = ThemeService.Category(app.Theme.Current, activity.Category);
        ImGui.PushID(activity.ActivityId);
        var pulse = status == ActivityProgressStatus.Live && app.Store.Config.Animations
            ? 0.55f + (0.4f * (0.5f + (0.5f * MathF.Sin((float)ImGui.GetTime() * 2.4f))))
            : 0.85f;
        ImGui.PushStyleColor(ImGuiCol.Border, ThemeService.With(status == ActivityProgressStatus.Live ? ThemeHolder.Pink : color, pulse));
        var style = ImGui.GetStyle();
        var line = ImGui.GetTextLineHeightWithSpacing();
        var button = ImGui.GetTextLineHeight() + Math.Max(14f, style.FramePadding.Y * 2f);
        var notesHeight = string.IsNullOrWhiteSpace(activity.HostNotes)
            ? 0f
            : ImGui.CalcTextSize(activity.HostNotes, false, Math.Max(40f, ImGui.GetContentRegionAvail().X - 28f)).Y + style.ItemSpacing.Y;
        var height = (style.WindowPadding.Y * 2f) + (line * 2f) + notesHeight + button + 18f;
        if (ImGui.GetContentRegionAvail().X < 860f)
            height += button + style.ItemSpacing.Y;
        ImGui.BeginChild("act", new Vector2(0, height), true);
        var min = ImGui.GetWindowPos();
        ImGui.GetWindowDrawList().AddRectFilled(min, min + new Vector2(4, ImGui.GetWindowSize().Y), ImGui.GetColorU32(color));
        ImGui.Indent(10);
        ImGui.TextUnformatted(activity.Title);
        ImGui.SameLine();
        Chrome.Badge(Labels.Spaced(status.ToString()), ThemeService.Progress(app.Theme.Current, status));
        ImGui.SameLine();
        Chrome.Badge(Labels.Spaced(activity.Category.ToString()), color);
        var when = EventClock.FormatClock(ev.Date, activity.StartTime, ev.Timezone) + " – " + EventClock.FormatClock(ev.Date, activity.EndTime, ev.Timezone);
        if (state.Activities.TryGetValue(activity.ActivityId, out var progress) && progress.DelayMinutes > 0)
            when += "  ·  delayed " + progress.DelayMinutes + "m";
        ImGui.TextDisabled(when);
        if (!string.IsNullOrWhiteSpace(activity.HostNotes))
            Chrome.Muted(activity.HostNotes);

        if (Chrome.Tone("Start", ThemeHolder.Pink))
            Run(app, ev, () => HostController.StartActivity(ev, state, activity.ActivityId));
        ImGui.SameLine();
        if (Chrome.Button("Complete"))
            Run(app, ev, () => HostController.Complete(state, activity.ActivityId));
        ImGui.SameLine();
        if (Chrome.Button("Skip"))
            Run(app, ev, () => HostController.Skip(ev, state, activity.ActivityId));
        ImGui.SameLine();
        if (Chrome.Button("Delay 5m"))
            Run(app, ev, () => HostController.Delay(state, activity.ActivityId));
        ImGui.SameLine();
        if (Chrome.Button("Resume"))
            Run(app, ev, () => HostController.Resume(ev, state, activity.ActivityId));
        ImGui.Unindent(10);
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopID();
    }

    private static void Run(HorizonApp app, EventDocument ev, Action action)
    {
        action();
        app.Store.MarkState(ev.EventId);
    }
}

using System.Numerics;
using Dalamud.Bindings.ImGui;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Persistence;
using EventHorizon.Theme;

namespace EventHorizon.Ui;

internal static class DjPanel
{
    public static void Draw(HorizonApp app, EventDocument ev)
    {
        var now = DateTimeOffset.Now;
        var currentActivity = ScheduleOrder.Current(ev, app.Store.StateFor(ev.EventId));
        var stage = HostController.OnStage(ev, currentActivity, now);
        var nowPlaying = stage.Current;
        var upNext = stage.Upcoming;
        ImGui.TextDisabled("Now playing");
        ImGui.SameLine();
        ImGui.TextUnformatted(nowPlaying?.Name ?? "—");
        ImGui.SameLine();
        ImGui.TextDisabled("Up next");
        ImGui.SameLine();
        ImGui.TextUnformatted(upNext?.Name ?? "—");
        Chrome.Muted("Now playing follows the activity you are on. Before the show starts, it follows the clock. Links are never opened.");
        if (ev.Djs.Count == 0)
            Chrome.Muted("This event has no DJs.");

        foreach (var dj in ev.Djs)
        {
            ImGui.PushID(dj.DjId);
            Chrome.Section(dj.Name);
            if (!string.IsNullOrWhiteSpace(dj.StartTime))
                ImGui.TextDisabled(EventClock.FormatClock(ev.Date, dj.StartTime, ev.Timezone) + " – " + EventClock.FormatClock(ev.Date, dj.EndTime, ev.Timezone));
            Copy(dj.StreamUrl, "Copy URL");
            Copy(dj.IntroText, "Copy introduction");
            Copy(dj.TransitionText, "Copy transition");
            OpenScript(app, ev, dj.IntroScriptId, "Open introduction script");
            OpenScript(app, ev, dj.TransitionScriptId, "Open transition script");
            if (!string.IsNullOrWhiteSpace(dj.Notes))
                Chrome.Muted(dj.Notes);
            ImGui.PopID();
        }
    }

    private static void Copy(string? text, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        ImGui.TextWrapped(text);
        if (Chrome.Button(label))
            ImGui.SetClipboardText(text);
    }

    private static void OpenScript(HorizonApp app, EventDocument ev, string? scriptId, string label)
    {
        if (string.IsNullOrWhiteSpace(scriptId) || Chrome.Button(label) == false)
            return;

        app.Session.ScriptSearch = "";
        app.Session.EventScriptId = scriptId;
        app.Store.Config.WorkspaceTab = "Scripts";
        app.Store.MarkConfig();
        if (ev.Scripts.All(script => script.ScriptId != scriptId))
            app.Fail("That script id is not in this event.");
    }
}

internal static class ContestPanel
{
    public static void Draw(HorizonApp app, EventDocument ev)
    {
        var state = app.Store.StateFor(ev.EventId);
        Chrome.Muted("Clues stay hidden until you reveal them.");
        if (ev.Contests.Count == 0)
            Chrome.Muted("This event has no contests.");

        foreach (var contest in ev.Contests)
        {
            ImGui.PushID(contest.ContestId);
            Chrome.Section(string.IsNullOrWhiteSpace(contest.Title) ? "Contest" : contest.Title);
            Chrome.Line("Type", contest.ContestType);
            if (!string.IsNullOrWhiteSpace(contest.StartTime))
                Chrome.Line("Starts", EventClock.FormatClock(ev.Date, contest.StartTime, ev.Timezone));
            if (!string.IsNullOrWhiteSpace(contest.Deadline))
                Chrome.Line("Deadline", EventClock.FormatClock(ev.Date, contest.Deadline, ev.Timezone));
            Chrome.Line("How to enter", contest.SubmissionMethod);
            Chrome.Line("How a winner is chosen", contest.WinnerMethod);
            if (!string.IsNullOrWhiteSpace(contest.Rules))
                ImGui.TextWrapped(contest.Rules);
            if ((contest.ContestType ?? "").Contains("collect", StringComparison.OrdinalIgnoreCase))
                Chrome.Muted("A tell with every clue word counts. Capitalization and word order do not matter. Nothing is sent back.");
            if (!string.IsNullOrWhiteSpace(contest.Notes))
                Chrome.Muted(contest.Notes);
            var winner = HostController.ContestWinner(state, contest) ?? "";
            if (Chrome.Required("Winner", winner, value => state.ContestWinners[contest.ContestId] = value))
                app.Store.QueueState(ev.EventId);

            foreach (var clue in contest.Clues)
            {
                ImGui.PushID(clue.ClueId);
                var revealed = state.RevealedClueIds.Contains(clue.ClueId);
                ImGui.TextWrapped(revealed ? clue.Content : "Hidden until you reveal it");
                if (!string.IsNullOrWhiteSpace(clue.RevealTime))
                    ImGui.TextDisabled("Suggested reveal " + EventClock.FormatClock(ev.Date, clue.RevealTime, ev.Timezone));
                if (Chrome.Button(revealed ? "Hide clue" : "Reveal clue"))
                {
                    if (revealed)
                        HostController.HideClue(state, clue.ClueId);
                    else
                        HostController.RevealClue(state, clue.ClueId);
                    app.Store.MarkState(ev.EventId);
                }

                ImGui.PopID();
            }

            ImGui.PopID();
        }
    }
}

internal static class PrizePanel
{
    public static void Draw(HorizonApp app, EventDocument? ev)
    {
        if (ev is null)
        {
            Chrome.Muted("Select an event to track prizes.");
            return;
        }

        var state = app.Store.StateFor(ev.EventId);
        var rows = ev.Prizes.Select(prize => HostController.Prize(state, prize)).ToList();
        var awarded = rows.Count(row => row.Status == AwardStatus.Awarded);
        var pending = rows.Count(row => row.Status == AwardStatus.Pending);
        ImGui.TextUnformatted(ev.Prizes.Count + " prizes");
        ImGui.SameLine();
        Chrome.Badge(awarded + " awarded", ThemeHolder.Mint);
        ImGui.SameLine();
        Chrome.Badge(pending + " pending", ThemeHolder.Gold);
        ImGui.SameLine();
        Chrome.Badge((ev.Prizes.Count - awarded) + " outstanding", ThemeHolder.Pink);
        Chrome.Muted("Winners are saved with live progress, separate from the reusable event file. Nothing is traded or mailed in game.");
        foreach (var prize in ev.Prizes)
        {
            ImGui.PushID(prize.PrizeId);
            var progress = HostController.Prize(state, prize);
            ImGui.BeginChild("prize", new Vector2(0, 220), true);
            var gameName = GameName(ev, prize);
            if (gameName.Length > 0)
                ImGui.TextUnformatted(gameName);
            ImGui.TextUnformatted(Labels.Reward(prize));
            if (!string.IsNullOrWhiteSpace(prize.Notes))
                Chrome.Muted(prize.Notes);
            var status = progress.Status;
            if (Chrome.EnumBox("Award status", ref status))
            {
                var edit = HostController.EditPrize(state, prize);
                edit.Status = status;
                app.Store.MarkState(ev.EventId);
            }

            ImGui.TextDisabled("Winners");
            string? drop = null;
            foreach (var winner in progress.Winners)
            {
                ImGui.BulletText(winner);
                ImGui.SameLine();
                if (ImGui.SmallButton("Remove##" + winner))
                    drop = winner;
            }

            if (drop is not null)
            {
                var edit = HostController.EditPrize(state, prize);
                edit.Winners.Remove(drop);
                app.Store.MarkState(ev.EventId);
            }

            app.Session.Drafts.TryGetValue(prize.PrizeId, out var winnerDraft);
            winnerDraft ??= "";
            if (Chrome.Required("Add winner##name", winnerDraft, value => app.Session.Drafts[prize.PrizeId] = value, 80))
                _ = winnerDraft;
            ImGui.SameLine();
            if (Chrome.Button("Add") && app.Session.Drafts.TryGetValue(prize.PrizeId, out var typed) && !string.IsNullOrWhiteSpace(typed))
            {
                var edit = HostController.EditPrize(state, prize);
                if (!prize.AllowMultipleWinners)
                    edit.Winners.Clear();
                edit.Winners.Add(typed.Trim());
                if (edit.Status == AwardStatus.NotAwarded)
                    edit.Status = AwardStatus.Pending;
                app.Session.Drafts[prize.PrizeId] = "";
                app.Store.MarkState(ev.EventId);
            }

            ImGui.EndChild();
            ImGui.PopID();
        }

    }

    private static string GameName(EventDocument ev, PrizeEntry prize)
    {
        var game = ev.Games.FirstOrDefault(item =>
            string.Equals(item.InstanceId, prize.GameInstanceId, StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(item.PrizeId) && string.Equals(item.PrizeId, prize.PrizeId, StringComparison.Ordinal)));
        return string.IsNullOrWhiteSpace(game?.Name) ? "" : game.Name.Trim();
    }
}

internal static class NotesPanel
{
    public static void Draw(HorizonApp app, EventDocument? ev, bool generalToggle)
    {
        if (generalToggle)
        {
            if (ImGui.RadioButton("This event", app.Session.NotesMode == 0))
                app.Session.NotesMode = ev is null ? 1 : 0;
            ImGui.SameLine();
            if (ImGui.RadioButton("General", app.Session.NotesMode == 1))
                app.Session.NotesMode = 1;
        }

        var general = generalToggle && (app.Session.NotesMode == 1 || ev is null);
        if (general)
        {
            DrawLists(app.Store.Notes.Notes, app.Store.Notes.Checklists, null, app, () => app.Store.MarkNotes());
            return;
        }

        if (ev is null)
        {
            Chrome.Muted("Select an event, or switch to general notes.");
            return;
        }

        var state = app.Store.StateFor(ev.EventId);
        Chrome.Section("Notes");
        NoteList(ev.Notes, () => app.Store.MarkEvent(ev.EventId));
        if (Chrome.Button("Add note"))
        {
            ev.Notes.Add(new NoteEntry { NoteId = Ids.Unique("nte-", ev.Notes.Select(note => note.NoteId)), Title = "Note", Body = "" });
            app.Store.MarkEvent(ev.EventId);
        }

        Chrome.Section("Checklist");
        string? remove = null;
        foreach (var item in ev.Checklists)
        {
            ImGui.PushID(item.ItemId);
            var done = HostController.ChecklistDone(state, item);
            if (ImGui.Checkbox("##done", ref done))
            {
                item.Done = done;
                HostController.SetChecklist(state, item, done);
                app.Store.MarkEvent(ev.EventId);
                app.Store.MarkState(ev.EventId);
            }

            ImGui.SameLine();
            if (Chrome.Required("##text", item.Text, value => item.Text = value))
                app.Store.MarkEvent(ev.EventId);
            ImGui.SameLine();
            if (Chrome.Button("Remove"))
                remove = item.ItemId;
            ImGui.PopID();
        }

        if (remove is not null)
        {
            ev.Checklists.RemoveAll(item => item.ItemId == remove);
            app.Store.MarkEvent(ev.EventId);
        }

        if (Chrome.Button("Add checklist item"))
        {
            ev.Checklists.Add(new ChecklistItem { ItemId = Ids.Unique("chk-", ev.Checklists.Select(item => item.ItemId)), Text = "To do" });
            app.Store.MarkEvent(ev.EventId);
        }
    }

    private static void DrawLists(List<NoteEntry> notes, List<ChecklistItem> checks, LiveEventState? state, HorizonApp app, Action changed)
    {
        NoteList(notes, changed);
        if (Chrome.Button("Add note"))
        {
            notes.Add(new NoteEntry { NoteId = Ids.Unique("nte-", notes.Select(note => note.NoteId)), Title = "Note", Body = "" });
            changed();
        }

        Chrome.Section("Checklist");
        string? remove = null;
        foreach (var item in checks)
        {
            ImGui.PushID(item.ItemId);
            var done = item.Done;
            if (ImGui.Checkbox("##done", ref done))
            {
                item.Done = done;
                changed();
            }

            ImGui.SameLine();
            if (Chrome.Required("##text", item.Text, value => item.Text = value))
                changed();
            ImGui.SameLine();
            if (Chrome.Button("Remove"))
                remove = item.ItemId;
            ImGui.PopID();
        }

        if (remove is not null)
        {
            checks.RemoveAll(item => item.ItemId == remove);
            changed();
        }

        if (Chrome.Button("Add checklist item"))
        {
            checks.Add(new ChecklistItem { ItemId = Ids.Unique("chk-", checks.Select(item => item.ItemId)), Text = "To do" });
            changed();
        }

        _ = state;
        _ = app;
    }

    private static void NoteList(List<NoteEntry> notes, Action changed)
    {
        string? remove = null;
        foreach (var note in notes)
        {
            ImGui.PushID(note.NoteId);
            if (Chrome.Field("Title", note.Title, value => note.Title = value))
                changed();
            if (Chrome.Field("Category", note.Category, value => note.Category = value))
                changed();
            if (Chrome.RequiredArea("##body", note.Body, value => note.Body = value, 70))
                changed();
            if (Chrome.Button("Remove note"))
                remove = note.NoteId;
            ImGui.Separator();
            ImGui.PopID();
        }

        if (remove is not null)
        {
            notes.RemoveAll(note => note.NoteId == remove);
            changed();
        }
    }
}

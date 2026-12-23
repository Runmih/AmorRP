using System.Text.Json;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private sealed class SessionNoteDraft(PlaySessionNotes saved)
    {
        public PlaySessionNotes Saved = saved;
        public string Text = saved.Text;
        public DateTimeOffset SaveAfter;
        public string? Error;
        public bool Dirty => Text.Trim() != Saved.Text;
    }

    private readonly Dictionary<(Guid Room, bool Private), SessionNoteDraft> sessionNoteDrafts = [];

    private void CollectSessionNotes()
    {
        var hosted = playSession.Sessions.Where(room => room.Hosted).Select(room => room.Id).ToHashSet();
        foreach (var key in sessionNoteDrafts.Keys.Where(key => key.Private ? !playSession.Sessions.Any(s => s.Id == key.Room) : !hosted.Contains(key.Room)).ToArray()) sessionNoteDrafts.Remove(key);
        if (playSession.Current is not { PrivateHostNotes: { } privateNotes } room) return;
        if (hosted.Contains(room.Id)) UpdateSessionNote((room.Id, false), new(room.Notes, room.NotesVersion));
        UpdateSessionNote((room.Id, true), privateNotes);
    }

    private void UpdateSessionNote((Guid Room, bool Private) key, PlaySessionNotes saved)
    {
        if (!sessionNoteDrafts.TryGetValue(key, out var draft)) sessionNoteDrafts[key] = new(saved);
        else if (saved.Version > draft.Saved.Version)
        {
            if (!draft.Dirty) draft.Text = saved.Text;
            else if (draft.Text.Trim() != saved.Text) draft.Error = "The notes changed. Edit your draft to save it over the current notes.";
            draft.Saved = saved;
        }
    }

    private void DrawSessionNoteInput(Guid room, bool isPrivate, string label)
    {
        if (!sessionNoteDrafts.TryGetValue((room, isPrivate), out var draft)) return;
        ImGui.PushID(room.ToString());
        if (ImGui.InputTextMultiline(label, ref draft.Text, PlaySessionEdit.MaximumNotes * 4 + 1,
            new(-1, ImGui.GetTextLineHeightWithSpacing() * 3)))
        {
            draft.Error = null;
            draft.SaveAfter = DateTimeOffset.UtcNow.AddMilliseconds(800);
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) draft.SaveAfter = DateTimeOffset.UtcNow;
        if (draft.Error is { } error) Wrapped(error);
        else if (!ValidNote(draft.Text)) Wrapped("Use up to 500 characters of plain text.");
        else if (draft.Dirty) ImGui.TextDisabled("Saving…");
        ImGui.PopID();
    }

    private static bool ValidNote(string text) => text.Length <= PlaySessionEdit.MaximumNotes
        && PlainText.Error(text, PlaySessionEdit.MaximumNotes, multiline: true, required: false) == null;

    private void SaveSessionNotes(DateTimeOffset now)
    {
        if (!CanEditBoard) return;
        foreach (var (key, draft) in sessionNoteDrafts)
        {
            if (!draft.Dirty || draft.Error != null || draft.SaveAfter > now || !ValidNote(draft.Text)) continue;
            ChangePlaySession(new(key.Private ? "host_notes" : "notes", key.Room, Notes: draft.Text, NotesVersion: draft.Saved.Version),
                key.Private ? "Save private notes" : "Save session notes");
            return;
        }
    }

    private SessionNoteDraft? SessionNoteFor(CommandRequest request, out PlaySessionEdit? edit)
    {
        edit = request.Operation.Kind == CommandKind.EditPlaySession && request.AppliesToSeason(playSessionSeason)
            ? JsonSerializer.Deserialize<PlaySessionEdit>(request.Json!, FoundationClient.Json) : null;
        return edit is { Action: "notes" or "host_notes", SessionId: { } room }
            ? sessionNoteDrafts.GetValueOrDefault((room, edit.Action == "host_notes")) : null;
    }

    private void AcceptSessionNoteSave(CommandRequest request)
    {
        var draft = SessionNoteFor(request, out var edit);
        if (draft == null || edit is not { NotesVersion: { } version, Notes: { } value } || draft.Saved.Version != version) return;
        draft.Saved = new(value.Trim(), version + 1);
        draft.Error = null;
    }

    private void NoteSessionSaveFailure(CommandRequest request, string error)
    {
        if (SessionNoteFor(request, out _) is { } draft) draft.Error = error;
    }
}

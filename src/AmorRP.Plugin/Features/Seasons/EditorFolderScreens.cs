using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private sealed class FolderList
    {
        public BackgroundRefresh<EditorFolders> Refresh { get; } = new(TimeSpan.FromSeconds(15));
        public EditorFolders? Data { get; set; }
        public Guid? Selected { get; set; } = Guid.Empty;
        public string? Editing { get; set; }
        public string Name = "";

        public bool Includes(Guid id) => Selected == null || Selected == (Data?.Placements.GetValueOrDefault(id) ?? Guid.Empty);
    }

    private readonly Dictionary<string, FolderList> editorFolders = new(StringComparer.Ordinal);
    private string FolderPath(string list) => $"api/v2/seasons/{community!.Id}/editor-folders/{list}";

    private void ResetEditorFolders()
    {
        foreach (var list in editorFolders.Values) list.Refresh.Dispose();
        editorFolders.Clear();
    }

    private FolderList DrawEditorFolders(string list)
    {
        if (!editorFolders.TryGetValue(list, out var state)) editorFolders.Add(list, state = new());
        var now = DateTimeOffset.UtcNow;
        if (state.Refresh.TryCollect(now, dataGeneration, out var result))
            SetFolderData(state, result);
        if (community != null && session is { } actor && origin is { } uri)
        {
            var path = FolderPath(list);
            state.Refresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<EditorFolders>(uri, path, actor.AccessToken, ct));
        }
        DrawRefreshState(state.Refresh, "Shared folders");

        if (state.Data is not { } data) return state;
        ImGui.PushID(list);
        var beforeSelection = state.Selected;
        var selected = data.Folders.FirstOrDefault(folder => folder.Id == state.Selected);
        var label = selected?.Name ?? (state.Selected == Guid.Empty ? "Unfiled" : "All entries");
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 12);
        if (ImGui.BeginCombo("##SharedFolder", label))
        {
            if (ImGui.Selectable("All entries", state.Selected == null)) state.Selected = null;
            if (ImGui.Selectable("Unfiled", state.Selected == Guid.Empty)) state.Selected = Guid.Empty;
            foreach (var folder in OrderedFolders(data))
                if (ImGui.Selectable(FolderLabel(folder), state.Selected == folder.Id)) state.Selected = folder.Id;
            ImGui.EndCombo();
        }

        if (beforeSelection != state.Selected) state.Editing = null;
        if (Owner)
        {
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Shared folder. Right-click a saved entry to move it.");
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
            ImGui.SameLine();
            ImGui.BeginDisabled(data.Folders.Length >= EditorFolders.MaximumFolders);
            if (ImGui.SmallButton("+ Folder")) { state.Editing = "create"; state.Name = ""; }
            ImGui.EndDisabled();
            if (selected != null)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Rename")) { state.Editing = "rename"; state.Name = selected.Name; }
                ImGui.SameLine();
                if (ImGui.SmallButton("Remove"))
                    ChangeFolder(list, state, new(data.Version, "delete", selected.Id));
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove the folder and move its entries to Unfiled.");
            }
            if (state.Editing == "rename" && selected == null) state.Editing = null;
            if (state.Editing is { } action)
            {
                LimitedInput("##EditorFolderName", ref state.Name, EditorFolders.MaximumName);
                ImGui.BeginDisabled(PlainText.Error(state.Name, EditorFolders.MaximumName) != null);
                if (ImGui.SmallButton("Save folder"))
                    ChangeFolder(list, state, new(data.Version, action, action == "create" ? Guid.NewGuid() : selected?.Id, state.Name));
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.SmallButton("Cancel")) state.Editing = null;
            }
            ImGui.EndDisabled();
        }
        ImGui.PopID();
        return state;
    }

    private void DrawFolderPlacement(string list, FolderList state, Guid item, bool saved = true)
    {
        if (!Owner || !saved || state.Data is not { Folders.Length: > 0 } data
            || !ImGui.BeginPopupContextItem($"MoveFolder##{item}")) return;
        var current = data.Placements.GetValueOrDefault(item);
        ImGui.TextDisabled("Move to folder");
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        if (ImGui.MenuItem("Unfiled", "", current == Guid.Empty, current != Guid.Empty))
            ChangeFolder(list, state, new(data.Version, "move", null, ItemId: item));
        foreach (var folder in OrderedFolders(data))
            if (ImGui.MenuItem(FolderLabel(folder), "", current == folder.Id, current != folder.Id))
                ChangeFolder(list, state, new(data.Version, "move", folder.Id, ItemId: item));
        ImGui.EndDisabled();
        ImGui.EndPopup();
    }

    private void ChangeFolder(string list, FolderList state, EditorFolderEdit edit)
    {
        Mutate("PUT", FolderPath(list), edit);
        state.Editing = null;
    }

    private void AcceptEditorFolders(CommandRequest request, CommandResponse response)
    {
        var list = request.Path[(request.Path.LastIndexOf('/') + 1)..];
        if (!editorFolders.TryGetValue(list, out var state)) return;
        SetFolderData(state, ReadCommand<EditorFolders>(response.Json));
        state.Refresh.Invalidate();
    }

    private static void SetFolderData(FolderList state, EditorFolders result)
    {
        if (state.Data?.Version > result.Version) return;
        state.Data = result;
        if (state.Selected is { } id && id != Guid.Empty && !result.Folders.Any(folder => folder.Id == id))
            state.Selected = Guid.Empty;
    }

    private static IEnumerable<EditorFolder> OrderedFolders(EditorFolders data) =>
        data.Folders.OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase);

    private static string FolderLabel(EditorFolder folder) => folder.Name.Replace("##", "# #") + "###EditorFolder" + folder.Id;
}

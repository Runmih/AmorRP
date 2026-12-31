using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private FolderTreeView? folderView;
    private FolderTreeView FolderView => folderView ??= new(
        () => community?.Id,
        state => state != spawnFolders && state != classBrowserFolders && CanEditFolders(state),
        (state, edit) => Mutate("PUT", FolderPath(state.Key), edit),
        item => renameEditorEntry = item,
        (state, folder) =>
        {
            if (state.Key == "terrain" && ImGui.MenuItem("New terrain", "", false, terrain.CanAdd))
                AddTerrain(folder);
        });

    private readonly Dictionary<string, FolderList> editorFolders = new(StringComparer.Ordinal);
    private Guid? renameEditorEntry;

    private string FolderPath(string list) => $"api/v2/seasons/{community!.Id}/editor-folders/{list}";
    private bool CanEditFolders(FolderList state) => !WriteBlocked && !SeasonReadOnly &&
        (Owner || SeasonCapabilities.MayOrganize(state.Key, CanEdit));

    private void ResetEditorFolders()
    {
        foreach (var list in editorFolders.Values) list.Refresh.Dispose();
        editorFolders.Clear();
        ResetCreator();
        renameEditorEntry = null;
    }

    private FolderList BeginEditorFolderTree(string list, string root)
    {
        if (!editorFolders.TryGetValue(list, out var state))
        {
            var limit = list == "creator" ? EditorFolders.CreatorLimit : EditorFolders.MaximumFolders;
            state = new(list, root, limit, expandAll: list == "shop");
            editorFolders.Add(list, state);
        }
        var now = DateTimeOffset.UtcNow;
        if (state.Refresh.TryCollect(now, dataGeneration, out var result)) state.Apply(result);
        if (community != null && session is { } actor && origin is { } uri)
        {
            var path = FolderPath(list);
            state.Refresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<EditorFolders>(uri, path, actor.AccessToken, ct));
        }

        FolderTreeView.Begin(state);
        DrawRefreshState(state.Refresh, "Shared folders");
        return state;
    }

    private void FocusTreeEntryName(Guid? item)
    {
        if (renameEditorEntry == null || item != renameEditorEntry) return;
        ImGui.SetKeyboardFocusHere();
        renameEditorEntry = null;
    }

    private void AcceptEditorFolders(CommandRequest request, CommandResponse response)
    {
        var list = request.Path[(request.Path.LastIndexOf('/') + 1)..];
        if (!editorFolders.TryGetValue(list, out var state)) return;
        var result = ReadCommand<EditorFolders>(response.Json);
        state.Refresh.Invalidate();
        if (!state.Apply(result)) return;
        var edit = System.Text.Json.JsonSerializer.Deserialize<EditorFolderEdit>(request.Json!, FoundationClient.Json);
        var folder = edit?.Action is "create" or "move-folder" ? edit.ParentId : edit?.Action == "move" ? edit.FolderId : null;
        for (var index = 0; index < result.Folders.Length && folder is { } id; index++)
        {
            state.Expanded.Add(id);
            folder = Array.Find(result.Folders, row => row.Id == id)?.ParentId;
        }
    }
}

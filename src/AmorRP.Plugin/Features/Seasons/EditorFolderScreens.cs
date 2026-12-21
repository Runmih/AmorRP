using System.Numerics;
using System.Runtime.InteropServices;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private sealed class FolderList(string key, string root)
    {
        public string Key { get; } = key;
        public string Root { get; } = root;
        public string PayloadType { get; } = "AmorRP_Editor_" + key;
        public BackgroundRefresh<EditorFolders> Refresh { get; } = new(TimeSpan.FromSeconds(15));
        public EditorFolders? Data;
        public HashSet<Guid> Expanded { get; } = [];
        public Guid? SelectedFolder;
        public Guid? SelectedEntry;
        public string? SelectedEntryName;
        public bool HasSelection;
        public EditorFolderEdit? Draft;
        public string Name = "";
        public Guid? Destination;

        public void SelectFolder(Guid? folder)
        {
            HasSelection = true;
            SelectedFolder = folder;
            SelectedEntry = null;
            SelectedEntryName = null;
        }
    }

    private readonly record struct FolderDrag(Guid SeasonId, int Version, Guid Id, bool Folder);
    private readonly Dictionary<string, FolderList> editorFolders = new(StringComparer.Ordinal);
    private Guid? renameEditorEntry;

    private string FolderPath(string list) => $"api/v2/seasons/{community!.Id}/editor-folders/{list}";
    private bool CanEditFolders => Owner && !WriteBlocked && !SeasonReadOnly;

    private void ResetEditorFolders()
    {
        foreach (var list in editorFolders.Values) list.Refresh.Dispose();
        editorFolders.Clear();
        renameEditorEntry = null;
    }

    private FolderList BeginEditorFolderTree(string list, string root)
    {
        if (!editorFolders.TryGetValue(list, out var state)) editorFolders.Add(list, state = new(list, root));
        var now = DateTimeOffset.UtcNow;
        if (state.Refresh.TryCollect(now, dataGeneration, out var result)) SetFolderData(state, result);
        if (community != null && session is { } actor && origin is { } uri)
        {
            var path = FolderPath(list);
            state.Refresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<EditorFolders>(uri, path, actor.AccessToken, ct));
        }

        ImGui.PushID(list);
        var footer = ImGui.GetFrameHeightWithSpacing() * (state.Draft == null ? 1 : 2);
        ImGui.BeginChild("EditorTree", new(0, -footer));
        DrawRefreshState(state.Refresh, "Shared folders");
        return state;
    }

    private void EndEditorFolderTree(FolderList state)
    {
        ImGui.EndChild();
        if (state.Data is { } data)
        {
            DrawFolderEdit(state, data);
            if (Owner)
            {
                var fullLabel = "+ New folder";
                var footerWidth = ImGui.CalcTextSize(fullLabel).X + ImGui.CalcTextSize(state.Root).X
                    + ImGui.GetStyle().FramePadding.X * 4 + ImGui.GetStyle().ItemSpacing.X;
                var label = ImGui.GetContentRegionAvail().X >= footerWidth ? fullLabel : "+ Folder";
                ImGui.BeginDisabled(!CanEditFolders || data.Folders.Length >= EditorFolders.MaximumFolders);
                if (ImGui.SmallButton(label + "###NewEditorFolder")) BeginFolderNameEdit(state, data, null, state.SelectedFolder);
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            if (ImGui.SmallButton(state.Root + "###EditorFolderRoot")) state.SelectFolder(null);
            AcceptFolderDrop(state, data, null);

            var path = FolderNames(data, state.SelectedFolder);
            if (state.SelectedEntryName != null) path += " › " + state.SelectedEntryName;
            if (path.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(path);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(state.Root + path);
            }
        }
        ImGui.PopID();
    }

    private void DrawEditorFolderRows<T>(FolderList state, IEnumerable<T> entries, Func<T, Guid> id,
        Action<T, IReadOnlyList<bool>> drawEntry)
    {
        var data = state.Data;
        var folders = (data?.Folders ?? []).OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase)
            .ToLookup(folder => folder.ParentId ?? Guid.Empty);
        var filed = entries.ToLookup(entry => data?.Placements.GetValueOrDefault(id(entry)) ?? Guid.Empty);
        if (state.SelectedEntry is { } selected && !filed[state.SelectedFolder ?? Guid.Empty].Any(entry => id(entry) == selected))
            state.SelectFolder(state.SelectedFolder);
        var branches = new List<bool>();
        DrawBranch(Guid.Empty);

        void DrawBranch(Guid parent)
        {
            var childFolders = folders[parent].ToArray();
            var childEntries = filed[parent].ToArray();
            var rowsLeft = childFolders.Length + childEntries.Length;
            var nested = parent != Guid.Empty;
            if (nested) branches.Add(false);
            foreach (var folder in childFolders)
            {
                if (nested) branches[^1] = --rowsLeft > 0;
                if (DrawEditorFolderRow(state, data!, folder, branches)) DrawBranch(folder.Id);
            }
            foreach (var entry in childEntries)
            {
                if (nested) branches[^1] = --rowsLeft > 0;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                drawEntry(entry, branches);
            }
            if (nested) branches.RemoveAt(branches.Count - 1);
        }
    }

    private bool DrawEditorFolderRow(FolderList state, EditorFolders data, EditorFolder folder, IReadOnlyList<bool> branches)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        var indent = DrawFolderBranches(branches);
        var flags = ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.OpenOnArrow
            | ImGuiTreeNodeFlags.OpenOnDoubleClick | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.FramePadding;
        if (folder.Id == state.SelectedFolder && state.SelectedEntry == null) flags |= ImGuiTreeNodeFlags.Selected;
        ImGui.SetNextItemOpen(state.Expanded.Contains(folder.Id));
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        var open = ImGui.TreeNodeEx(FolderLabel(folder), flags);
        ImGui.PopStyleColor();
        if (open) state.Expanded.Add(folder.Id);
        else state.Expanded.Remove(folder.Id);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left) || ImGui.IsItemClicked(ImGuiMouseButton.Right))
            state.SelectFolder(folder.Id);

        AcceptFolderDrop(state, data, folder.Id);
        DrawFolderDrag(state, data, folder.Id, true, folder.Name);
        if (Owner && ImGui.BeginPopupContextItem($"EditorFolderMenu##{folder.Id:N}"))
        {
            ImGui.BeginDisabled(!CanEditFolders);
            if (ImGui.MenuItem("New subfolder", "", false, data.Folders.Length < EditorFolders.MaximumFolders))
                BeginFolderNameEdit(state, data, null, folder.Id);
            if (ImGui.MenuItem("Rename")) BeginFolderNameEdit(state, data, folder, folder.ParentId);
            if (ImGui.MenuItem("Move to…")) BeginFolderMove(state, data, folder.Id, true);
            if (ImGui.MenuItem("Remove folder"))
                ChangeFolder(state, new(data.Version, "delete", folder.Id));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Move the contents up one level.");
            ImGui.EndDisabled();
            ImGui.EndPopup();
        }
        if (indent > 0) ImGui.Unindent(indent);
        return open;
    }

    private bool SelectEditorTreeEntry(FolderList state, IReadOnlyList<bool> branches, Guid item, string label, bool selected, bool saved = true, bool canRename = true)
    {
        var indent = DrawFolderBranches(branches);
        var picked = SelectListRow("• " + label, state.SelectedEntry == item || (!state.HasSelection && selected));
        var rightClick = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var name = label.Split("###", 2)[0];
        if (picked || rightClick)
        {
            state.HasSelection = true;
            var parent = state.Data?.Placements.GetValueOrDefault(item) ?? Guid.Empty;
            state.SelectedFolder = parent == Guid.Empty ? null : parent;
            state.SelectedEntry = item;
        }
        if (state.SelectedEntry == item) state.SelectedEntryName = name;
        if (saved && state.Data is { } data)
        {
            DrawFolderDrag(state, data, item, false, name);
            if (Owner && ImGui.BeginPopupContextItem($"EditorEntryMenu##{item:N}"))
            {
                ImGui.BeginDisabled(!CanEditFolders);
                if (canRename && ImGui.MenuItem("Rename")) { renameEditorEntry = item; picked = true; }
                if (ImGui.MenuItem("Move to…", "", false, data.Folders.Length > 0))
                    BeginFolderMove(state, data, item, false);
                ImGui.EndDisabled();
                ImGui.EndPopup();
            }
        }
        if (indent > 0) ImGui.Unindent(indent);
        return picked;
    }

    private void FocusTreeEntryName(Guid? item)
    {
        if (renameEditorEntry == null || item != renameEditorEntry) return;
        ImGui.SetKeyboardFocusHere();
        renameEditorEntry = null;
    }

    private static float DrawFolderBranches(IReadOnlyList<bool> branches)
    {
        var origin = ImGui.GetCursorScreenPos();
        var style = ImGui.GetStyle();
        var step = Math.Min(style.IndentSpacing, ImGui.GetContentRegionAvail().X / 9);
        if (step <= 0 || branches.Count == 0) return 0;
        var depth = Math.Min(branches.Count, 6);
        var top = origin.Y - style.CellPadding.Y;
        var middle = origin.Y + ImGui.GetFrameHeight() / 2;
        var bottom = origin.Y + ImGui.GetFrameHeight() + style.CellPadding.Y;
        var draw = ImGui.GetWindowDrawList();
        var color = ImGui.GetColorU32(new Vector4(InventoryGold.X, InventoryGold.Y, InventoryGold.Z, .45f));
        for (var level = 0; level < depth; level++)
        {
            var x = origin.X + (level + .35f) * step;
            var last = level == depth - 1;
            var continues = branches[branches.Count - depth + level];
            if (last || continues) draw.AddLine(new(x, top), new(x, continues ? bottom : middle), color);
            if (last) draw.AddLine(new(x, middle), new(origin.X + depth * step - 2, middle), color);
        }
        var indent = depth * step;
        ImGui.Indent(indent);
        return indent;
    }

    private void DrawFolderDrag(FolderList state, EditorFolders data, Guid id, bool folder, string name)
    {
        if (!CanEditFolders || community == null || !ImGui.BeginDragDropSource()) return;
        var payload = new FolderDrag(community.Id, data.Version, id, folder);
        ImGui.SetDragDropPayload(state.PayloadType, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref payload, 1)));
        ImGui.TextUnformatted(name);
        ImGui.EndDragDropSource();
    }

    private unsafe void AcceptFolderDrop(FolderList state, EditorFolders data, Guid? destination)
    {
        if (!CanEditFolders) return;
        var active = ImGui.GetDragDropPayload();
        if (active.IsNull || !active.IsDataType(state.PayloadType) || active.DataSize != sizeof(FolderDrag)) return;
        var drag = *(FolderDrag*)active.Data;
        if (drag.SeasonId != community?.Id || drag.Version != data.Version || !CanMoveFolderEntry(data, drag.Id, drag.Folder, destination)
            || !ImGui.BeginDragDropTarget()) return;
        var payload = ImGui.AcceptDragDropPayload(state.PayloadType);
        if (!payload.IsNull && payload.IsDelivery())
            ChangeFolder(state, FolderMove(data, drag.Id, drag.Folder, destination));
        ImGui.EndDragDropTarget();
    }

    private static bool CanMoveFolderEntry(EditorFolders data, Guid item, bool folder, Guid? parent)
    {
        if (!folder) return data.Placements.GetValueOrDefault(item) != (parent ?? Guid.Empty);
        var source = Array.Find(data.Folders, entry => entry.Id == item);
        return source != null && source.ParentId != parent && data.CanNest(item, parent);
    }

    private static EditorFolderEdit FolderMove(EditorFolders data, Guid item, bool folder, Guid? parent) =>
        folder ? new(data.Version, "move-folder", item, ParentId: parent) : new(data.Version, "move", parent, ItemId: item);

    private static void BeginFolderNameEdit(FolderList state, EditorFolders data, EditorFolder? folder, Guid? parent)
    {
        state.Draft = folder == null
            ? new(data.Version, "create", Guid.NewGuid(), ParentId: parent)
            : new(data.Version, "rename", folder.Id);
        state.Name = folder?.Name ?? "";
    }

    private static void BeginFolderMove(FolderList state, EditorFolders data, Guid item, bool folder)
    {
        var parent = folder ? Array.Find(data.Folders, entry => entry.Id == item)?.ParentId
            : data.Placements.TryGetValue(item, out var assigned) ? assigned : (Guid?)null;
        state.Draft = FolderMove(data, item, folder, parent);
        state.Destination = parent;
    }

    private void DrawFolderEdit(FolderList state, EditorFolders data)
    {
        if (state.Draft is not { } edit) return;
        var stale = edit.Version != data.Version;
        var width = Math.Max(ImGui.GetFontSize() * 4, ImGui.GetContentRegionAvail().X - ImGui.GetFontSize() * 10);
        ImGui.SetNextItemWidth(width);
        var valid = true;
        string action;
        if (edit.Action is "move" or "move-folder")
        {
            var folder = edit.Action == "move-folder";
            var item = (folder ? edit.FolderId : edit.ItemId)!.Value;
            if (ImGui.BeginCombo("##EditorFolderDestination", state.Root + FolderNames(data, state.Destination)))
            {
                if (ImGui.Selectable(state.Root, state.Destination == null)) state.Destination = null;
                foreach (var target in data.Folders.Where(target => !folder || data.CanNest(item, target.Id))
                    .OrderBy(target => FolderNames(data, target.Id), StringComparer.OrdinalIgnoreCase))
                {
                    var label = state.Root + FolderNames(data, target.Id);
                    if (ImGui.Selectable(label.Replace("##", "# #") + "###FolderDestination" + target.Id, state.Destination == target.Id))
                        state.Destination = target.Id;
                }
                ImGui.EndCombo();
            }
            valid = CanMoveFolderEntry(data, item, folder, state.Destination);
            edit = FolderMove(data, item, folder, state.Destination);
            action = "Move";
        }
        else
        {
            LimitedInput("##EditorFolderName", ref state.Name, EditorFolders.MaximumName, hint: "Folder name");
            valid = PlainText.Error(state.Name, EditorFolders.MaximumName) == null;
            edit = edit with { Name = state.Name, Version = data.Version };
            action = edit.Action == "create" ? "Create" : "Rename";
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(!CanEditFolders || !valid || stale);
        if (ImGui.SmallButton(action)) ChangeFolder(state, edit);
        if (stale && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Folders changed. Reopen this action to continue.");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.SmallButton("Cancel")) state.Draft = null;
    }

    private void ChangeFolder(FolderList state, EditorFolderEdit edit)
    {
        Mutate("PUT", FolderPath(state.Key), edit);
        state.Draft = null;
    }

    private void AcceptEditorFolders(CommandRequest request, CommandResponse response)
    {
        var list = request.Path[(request.Path.LastIndexOf('/') + 1)..];
        if (!editorFolders.TryGetValue(list, out var state)) return;
        var result = ReadCommand<EditorFolders>(response.Json);
        SetFolderData(state, result);
        var edit = System.Text.Json.JsonSerializer.Deserialize<EditorFolderEdit>(request.Json!, FoundationClient.Json);
        if (edit?.Action == "create") state.SelectFolder(edit.FolderId);
        var folder = edit?.Action is "create" or "move-folder" ? edit.ParentId : edit?.Action == "move" ? edit.FolderId : null;
        for (var index = 0; index < result.Folders.Length && folder is { } id; index++)
        {
            state.Expanded.Add(id);
            folder = Array.Find(result.Folders, row => row.Id == id)?.ParentId;
        }
        state.Refresh.Invalidate();
    }

    private static void SetFolderData(FolderList state, EditorFolders result)
    {
        if (state.Data?.Version > result.Version) return;
        if (state.Data == null)
            state.Expanded.UnionWith(result.Folders.Where(folder => folder.ParentId == null).Select(folder => folder.Id));
        var previous = state.Data;
        state.Data = result;
        if (state.SelectedEntry is { } entry)
            state.SelectedFolder = result.Placements.TryGetValue(entry, out var parent) ? parent : null;
        else if (state.SelectedFolder.HasValue && !result.Folders.Any(folder => folder.Id == state.SelectedFolder))
            state.SelectFolder(previous?.Folders.FirstOrDefault(folder => folder.Id == state.SelectedFolder)?.ParentId);
    }

    private static string FolderNames(EditorFolders data, Guid? id)
    {
        var names = new Stack<string>();
        for (var index = 0; index < data.Folders.Length && id.HasValue; index++)
        {
            var folder = Array.Find(data.Folders, row => row.Id == id);
            if (folder == null) break;
            names.Push(folder.Name);
            id = folder.ParentId;
        }
        return names.Count == 0 ? "" : " › " + string.Join(" › ", names);
    }

    private static string FolderLabel(EditorFolder folder) => folder.Name.Replace("##", "# #") + "###EditorFolder" + folder.Id;
}

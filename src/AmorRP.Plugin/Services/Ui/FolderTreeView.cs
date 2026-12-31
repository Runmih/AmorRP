using System.Numerics;
using System.Runtime.InteropServices;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal sealed class FolderTreeView(
    Func<Guid?> scope,
    Func<FolderList, bool> canEdit,
    Action<FolderList, EditorFolderEdit> submit,
    Action<Guid> requestRename,
    Action<FolderList, Guid>? extraMenu = null)
{
    public static void Begin(FolderList state)
    {
        ImGui.PushID(state.Key);
        var footer = ImGui.GetFrameHeightWithSpacing() * (state.Draft == null ? 1 : 2);
        ImGui.BeginChild("EditorTree", new(0, -footer));
    }

    public void End(FolderList state)
    {
        ImGui.EndChild();
        if (state.Data is { } data)
        {
            DrawFolderEdit(state, data);
            if (canEdit(state))
            {
                var fullLabel = "+ New folder";
                var footerWidth = ImGui.CalcTextSize(fullLabel).X + ImGui.CalcTextSize(state.Root).X
                    + ImGui.GetStyle().FramePadding.X * 4 + ImGui.GetStyle().ItemSpacing.X;
                var label = ImGui.GetContentRegionAvail().X >= footerWidth ? fullLabel : "+ Folder";
                ImGui.BeginDisabled(!canEdit(state) || data.Folders.Length >= state.Limit);
                if (ImGui.SmallButton(label + "###NewEditorFolder")) BeginFolderNameEdit(state, data, null, null);
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(PluginTheme.Accent, state.Root);
            AcceptFolderDrop(state, data, null);
            if (canEdit(state) && ImGui.IsItemHovered()) ImGui.SetTooltip("Drop here to move to the top level.");

            var path = FolderNames(data, ParentOfSelectedEntry(state));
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

    public void DrawRows<T>(FolderList state, IEnumerable<T> entries, Func<T, Guid> id,
        Action<T, IReadOnlyList<bool>> drawEntry, bool searching = false)
    {
        var data = state.Data;
        var tree = new FolderTree<T>(data, entries, id);
        if (!searching && state.SelectedEntry is { } selected && !tree.Contains(selected))
        {
            state.SelectedEntry = null;
            state.SelectedEntryName = null;
        }
        tree.Visit(searching,
            (folder, branches) => DrawEditorFolderRow(state, data!, folder, branches, searching),
            (entry, branches) =>
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                drawEntry(entry, branches);
            });
    }

    private bool DrawEditorFolderRow(FolderList state, EditorFolders data, EditorFolder folder, IReadOnlyList<bool> branches, bool searching)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        var indent = DrawFolderBranches(branches);
        var flags = ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.FramePadding;
        ImGui.SetNextItemOpen(searching || state.Expanded.Contains(folder.Id));
        ImGui.PushStyleColor(ImGuiCol.Text, PluginTheme.Accent);
        var open = ImGui.TreeNodeEx(FolderLabel(folder), flags);
        ImGui.PopStyleColor();
        if (!searching)
        {
            if (open) state.Expanded.Add(folder.Id);
            else state.Expanded.Remove(folder.Id);
        }

        AcceptFolderDrop(state, data, folder.Id);
        DrawFolderDrag(state, data, folder.Id, true, folder.Name);
        if (canEdit(state) && ImGui.BeginPopupContextItem($"EditorFolderMenu##{folder.Id:N}"))
        {
            ImGui.BeginDisabled(!canEdit(state));
            extraMenu?.Invoke(state, folder.Id);
            if (ImGui.MenuItem("New subfolder", "", false, data.Folders.Length < state.Limit))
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
        return searching || open;
    }

    public bool SelectEntry(FolderList state, IReadOnlyList<bool> branches, Guid item, string label, bool selected,
        bool saved = true, bool canRename = true, bool fullWidth = false)
    {
        var indent = DrawFolderBranches(branches);
        var picked = UiListRows.SelectListRow("• " + label, state.SelectedEntry.HasValue ? state.SelectedEntry == item : selected, fullWidth);
        var rightClick = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var name = label.Split("###", 2)[0];
        if (picked || rightClick)
            state.SelectedEntry = item;
        if (state.SelectedEntry == item) state.SelectedEntryName = name;
        if (saved && state.Data is { } data)
        {
            DrawFolderDrag(state, data, item, false, name);
            if (canEdit(state) && ImGui.BeginPopupContextItem($"EditorEntryMenu##{item:N}"))
            {
                ImGui.BeginDisabled(!canEdit(state));
                if (canRename && ImGui.MenuItem("Rename")) { requestRename(item); picked = true; }
                if (ImGui.MenuItem("Move to…", "", false, data.Folders.Length > 0))
                    BeginFolderMove(state, data, item, false);
                ImGui.EndDisabled();
                ImGui.EndPopup();
            }
        }
        if (indent > 0) ImGui.Unindent(indent);
        return picked;
    }

    public static float DrawFolderBranches(IReadOnlyList<bool> branches)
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
        var color = ImGui.GetColorU32(new Vector4(PluginTheme.Accent.X, PluginTheme.Accent.Y, PluginTheme.Accent.Z, .45f));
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
        if (!canEdit(state) || scope() is not { } scopeId || !ImGui.BeginDragDropSource()) return;
        var payload = new FolderDrag(scopeId, data.Version, id, folder);
        ImGui.SetDragDropPayload(state.PayloadType, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref payload, 1)));
        ImGui.TextUnformatted(name);
        ImGui.EndDragDropSource();
    }

    private unsafe void AcceptFolderDrop(FolderList state, EditorFolders data, Guid? destination)
    {
        if (!canEdit(state)) return;
        var active = ImGui.GetDragDropPayload();
        if (active.IsNull || !active.IsDataType(state.PayloadType) || active.DataSize != sizeof(FolderDrag)) return;
        var drag = *(FolderDrag*)active.Data;
        if (drag.Drop(scope(), data, destination) is not { } edit
            || !ImGui.BeginDragDropTarget()) return;
        var payload = ImGui.AcceptDragDropPayload(state.PayloadType);
        if (!payload.IsNull && payload.IsDelivery())
            ChangeFolder(state, edit);
        ImGui.EndDragDropTarget();
    }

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
        state.Draft = FolderMove.Draft(data, item, folder, parent);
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
            var move = FolderMove.Create(data, item, folder, state.Destination);
            valid = move != null;
            edit = move ?? edit;
            action = "Move";
        }
        else
        {
            UiTextInput.LimitedInput("##EditorFolderName", ref state.Name, EditorFolders.MaximumName, hint: "Folder name");
            valid = PlainText.Error(state.Name, EditorFolders.MaximumName) == null;
            edit = edit with { Name = state.Name, Version = data.Version };
            action = edit.Action == "create" ? "Create" : "Rename";
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(!canEdit(state) || !valid || stale);
        if (ImGui.SmallButton(action)) ChangeFolder(state, edit);
        if (stale && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Folders changed. Reopen this action to continue.");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.SmallButton("Cancel")) state.Draft = null;
    }

    private void ChangeFolder(FolderList state, EditorFolderEdit edit)
    {
        submit(state, edit);
        state.Draft = null;
    }

    private static Guid? ParentOfSelectedEntry(FolderList state) =>
        state.SelectedEntry is { } entry && state.Data is { } data && data.Placements.TryGetValue(entry, out var parent) ? parent : null;

    public static string FolderNames(EditorFolders data, Guid? id)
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

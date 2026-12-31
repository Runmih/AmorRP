using AmorRP.Contracts.Seasons;

namespace AmorRP.Plugin.Services.Ui;

internal static class FolderMove
{
    // The initial dialog draft points to the current parent until a destination is chosen.
    public static EditorFolderEdit Draft(EditorFolders data, Guid item, bool folder, Guid? parent) =>
        folder ? new(data.Version, "move-folder", item, ParentId: parent) : new(data.Version, "move", parent, ItemId: item);

    public static EditorFolderEdit? Create(EditorFolders data, Guid item, bool folder, Guid? parent)
    {
        if (folder)
        {
            var source = Array.Find(data.Folders, entry => entry.Id == item);
            if (source == null || source.ParentId == parent || !data.CanNest(item, parent)) return null;
        }
        else
        {
            if (parent.HasValue && !Array.Exists(data.Folders, entry => entry.Id == parent)) return null;
            if (data.Placements.GetValueOrDefault(item) == (parent ?? Guid.Empty)) return null;
        }
        return Draft(data, item, folder, parent);
    }
}

internal readonly record struct FolderDrag(Guid ScopeId, int Version, Guid Id, bool Folder)
{
    public EditorFolderEdit? Drop(Guid? scope, EditorFolders data, Guid? destination) =>
        ScopeId == scope && Version == data.Version ? FolderMove.Create(data, Id, Folder, destination) : null;
}

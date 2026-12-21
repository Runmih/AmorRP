using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Seasons;

public sealed record EditorFolder(Guid Id, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentId = null);

public sealed record EditorFolders(int Version, EditorFolder[] Folders, Dictionary<Guid, Guid> Placements)
{
    public const int MaximumFolders = 32;
    public const int MaximumName = 40;

    public bool CanNest(Guid folderId, Guid? parentId)
    {
        for (var remaining = Folders.Length; parentId.HasValue; remaining--)
        {
            if (parentId == folderId || remaining == 0) return false;
            var parent = Array.Find(Folders, folder => folder.Id == parentId);
            if (parent == null) return false;
            parentId = parent.ParentId;
        }
        return true;
    }
}

public sealed record EditorFolderEdit(int Version, string Action, Guid? FolderId, string? Name = null, Guid? ItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentId = null);

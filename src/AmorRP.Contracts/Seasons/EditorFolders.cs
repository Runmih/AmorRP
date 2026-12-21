namespace AmorRP.Contracts.Seasons;

public sealed record EditorFolder(Guid Id, string Name);

public sealed record EditorFolders(int Version, EditorFolder[] Folders, Dictionary<Guid, Guid> Placements)
{
    public const int MaximumFolders = 32;
    public const int MaximumName = 40;
}

public sealed record EditorFolderEdit(int Version, string Action, Guid? FolderId, string? Name = null, Guid? ItemId = null);

using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Seasons;

public sealed record EditorFolder(Guid Id, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentId = null);

public sealed record EditorFolders(int Version, EditorFolder[] Folders, Dictionary<Guid, Guid> Placements)
{
    public static readonly Guid ResetPotionKey = CreatorKey("shop.reset-potion", Guid.Empty);

    public static EditorFolders ShopDefaults()
    {
        var special = CreatorKey("shop.special", Guid.Empty);
        var character = CreatorKey("shop.character", Guid.Empty);
        return new(0, [new(special, "Special items"), new(character, "Character", special)], new() { [ResetPotionKey] = character });
    }

    public const int MaximumFolders = 32;
    public const int CreatorLimit = 512;

    // Local IDs can repeat between libraries, especially numeric terrain keys.
    public static Guid CreatorKey(string list, Guid id) =>
        new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{list}/{id:N}")).AsSpan(0, 16));

    public static EditorFolders Combine(Dictionary<string, EditorFolders> lists)
    {
        var folders = new List<EditorFolder>();
        var placements = new Dictionary<Guid, Guid>();
        foreach (var (list, tree) in lists.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (list == "shop" || tree.Folders.Length == 0) continue;
            var root = CreatorKey(list, Guid.Empty);
            folders.Add(new(root, char.ToUpperInvariant(list[0]) + list[1..]));
            foreach (var f in tree.Folders)
                folders.Add(new(CreatorKey(list, f.Id), f.Name, CreatorKey(list, f.ParentId ?? Guid.Empty)));
            foreach (var (item, folder) in tree.Placements)
                placements[CreatorKey(list, item)] = CreatorKey(list, folder);
        }
        return new(0, folders.ToArray(), placements);
    }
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

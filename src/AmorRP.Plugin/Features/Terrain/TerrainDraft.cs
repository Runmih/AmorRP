using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;

namespace AmorRP.Plugin.Features.Terrain;

// Palette positions are persisted on boards. Index zero is the erase tile.
internal sealed class TerrainDraft
{
    private TerrainLibrary? library;
    private int savedCount;

    public bool Loaded => library != null;
    public int Index { get; private set; } = 1;
    public Guid SelectedId => TerrainTile.FolderKey(Index);
    public bool CanAdd => library != null && library.Tiles.Length == savedCount && savedCount < 32;
    public TerrainTile Current => library!.Tiles[Index];

    public IEnumerable<(Guid Id, string Name, bool Saved)> Entries()
    {
        if (library == null) yield break;
        for (var i = 1; i < library.Tiles.Length; i++)
            yield return (TerrainTile.FolderKey(i), library.Tiles[i].Name, i < savedCount);
    }

    public IEnumerable<string> UsesOf(Guid effectId)
    {
        bool Contains(StatusEffectReference[]? links) => links?.Any(link => link.Id == effectId) == true;
        foreach (var tile in library?.Tiles ?? [])
            if (Contains(tile.Always) || Contains(tile.TurnStart) || Contains(tile.Manual))
                yield return tile.Name;
    }

    public void Adopt(TerrainLibrary saved)
    {
        library = Copy(saved);
        savedCount = saved.Tiles.Length;
        Index = Math.Clamp(Index, 1, savedCount - 1);
    }

    public void Clear(bool keepSelection = false)
    {
        library = null;
        savedCount = 0;
        if (!keepSelection) Index = 1;
    }

    public bool Select(Guid id)
    {
        if (library == null) return false;
        for (var i = 1; i < library.Tiles.Length; i++)
        {
            if (TerrainTile.FolderKey(i) != id) continue;
            Index = i;
            return true;
        }
        return false;
    }

    public bool Add(Guid? folder)
    {
        if (!CanAdd || library == null) return false;
        Index = library.Tiles.Length;
        library = library with { Tiles = [.. library.Tiles, new("New terrain", "Star", "655431", "")], NewFolder = folder };
        return true;
    }

    public void Update(TerrainTile tile)
    {
        library!.Tiles[Index] = tile.Mode switch
        {
            "normal" => new(tile.Name, tile.Icon, tile.Color, tile.Description),
            "automatic" => tile with { Manual = null, Hidden = false, Damage = null },
            "trap" => tile with { Always = null, TurnStart = null },
            _ => throw new ArgumentException("Unknown terrain mode.", nameof(tile))
        };
    }

    public bool CanSave => library != null && IsComplete(Current);

    private static bool IsComplete(TerrainTile tile) =>
        !string.IsNullOrWhiteSpace(tile.Name) && tile.Mode switch
        {
            "normal" => true,
            "automatic" => tile.Always?.Length > 0 || tile.TurnStart?.Length > 0,
            "trap" => tile.Damage?.IsValid ?? tile.Manual?.Length > 0,
            _ => false
        };

    public TerrainLibrary Snapshot() => Copy(library ?? throw new InvalidOperationException("No terrain loaded."));

    private static TerrainLibrary Copy(TerrainLibrary source) => source with
    {
        Tiles = source.Tiles.Select(tile => tile with
        {
            Always = tile.Always?.ToArray(),
            TurnStart = tile.TurnStart?.ToArray(),
            Manual = tile.Manual?.ToArray()
        }).ToArray()
    };
}

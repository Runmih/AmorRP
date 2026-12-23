namespace AmorRP.Contracts.Roleplay;

public sealed record EnemyLibrary(int Version, EnemyDesign[] Entries);
public sealed record EnemyDesign(Guid Id, bool Enabled, PlaySessionEnemyStats Stats, PlaySessionDice Hit, PlaySessionDice Damage, int[]? Pattern = null);
public sealed record Inspection(string[] Classes, string[] Gear);

public static class AttackPattern
{
    public const int Width = 7, Origin = 24;
    public static bool Valid(int[]? cells) => cells == null || cells.Length is > 0 and <= 49 &&
        cells.All(i => i is >= 0 and < 49) && cells.Distinct().Count() == cells.Length;

    public static int Facing(int source, int target, int columns)
    {
        var dx = target % columns - source % columns;
        var dy = target / columns - source / columns;
        return Math.Abs(dx) > Math.Abs(dy) ? dx > 0 ? 1 : 3 : dy > 0 ? 2 : 0;
    }

    public static bool Covers(int[] cells, int center, int index, int columns, int rotation)
    {
        int x = index % columns - center % columns, y = index / columns - center / columns;
        if (Math.Abs(x) > 3 || Math.Abs(y) > 3 || rotation is < 0 or > 3) return false;
        for (var i = 0; i < rotation; i++) (x, y) = (y, -x);
        return cells.Contains(Origin + x + y * Width);
    }

    public static PlaySessionFigurine[] Players(PlaySessionFigurine[] figures, int columns, int center, int[] cells, int rotation) =>
        figures.Where(f => f.OwnerId.HasValue && Covers(cells, center, f.Index, columns, rotation)).OrderBy(f => f.Index).ToArray();
}

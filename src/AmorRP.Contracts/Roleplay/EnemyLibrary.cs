namespace AmorRP.Contracts.Roleplay;

public sealed record EnemyLibrary(int Version, EnemyDesign[] Entries);
public sealed record EnemyDesign(Guid Id, bool Enabled, PlaySessionEnemyStats Stats, PlaySessionDice Hit, PlaySessionDice Damage, int[]? Pattern = null, Guid[]? SkillIds = null, string WeaponType = "Other");
public sealed record Inspection(string[] Classes, string[] Gear);

public static class AttackPattern
{
    public const int Width = 7, Origin = 24;
    public static bool Valid(int[]? cells, int size = 0)
    {
        var width = size == 0 ? Width : size;
        return width is 7 or 9 or 11 or 15 && (cells == null || cells.Length > 0 && cells.Length <= width * width &&
            cells.All(i => i >= 0 && i < width * width) && cells.Distinct().Count() == cells.Length);
    }

    public static int Facing(int source, int target, int columns)
    {
        var dx = target % columns - source % columns;
        var dy = target / columns - source / columns;
        return Math.Abs(dx) > Math.Abs(dy) ? dx > 0 ? 1 : 3 : dy > 0 ? 2 : 0;
    }

    public static bool Covers(int[] cells, int center, int index, int columns, int rotation, int size = 0)
    {
        var width = size == 0 ? Width : size;
        int x = index % columns - center % columns, y = index / columns - center / columns;
        if (Math.Abs(x) > width / 2 || Math.Abs(y) > width / 2 || rotation is < 0 or > 3) return false;
        for (var i = 0; i < rotation; i++) (x, y) = (y, -x);
        return cells.Contains(width * width / 2 + x + y * width);
    }
}

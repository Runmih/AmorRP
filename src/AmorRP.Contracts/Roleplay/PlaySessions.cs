using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Roleplay;

public sealed record PlaySessionInvite(Guid Id, string Title, string Host);
public sealed record PlaySessionListing(Guid Id, string Title, bool Hosted);
public sealed record PlaySessionDistance(Guid CharacterId, float Distance);
public sealed record WorldNearbyCharacter(string Name, string HomeWorldId, float Distance);
public sealed record WorldProximityReport(uint CurrentWorldId, uint TerritoryId, WorldNearbyCharacter[] Nearby);
public sealed record PlaySessionPresence(Guid? SessionId, PlaySessionDistance[] Nearby,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorldProximityReport? World = null)
{
    public const int MaximumParticipants = 24;
}
public sealed record PlaySessionPlayer(Guid Id, string Name, string WorldId, bool Online, bool Invited,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CharacterVitals? Vitals = null, int[]? Scores = null, int? ArmorClass = null);
public sealed record BoardTemplate(PlaySessionBoardLayout Layout, PlaySessionCell[] Cells, string[] Labels,
    TerrainTile[]? Palette = null, MapEnemy[]? Enemies = null, string? Notes = null);
public sealed record MapEnemy(int Index, string Label, PlaySessionEnemyStats Stats, EnemyDesign? Design);
public sealed record TerrainTile(string Name, string Icon, string Color, string Description, string Mode = "normal",
    StatusEffectReference[]? Always = null, StatusEffectReference[]? TurnStart = null,
    StatusEffectReference[]? Manual = null, bool Hidden = false, PlaySessionDice? Damage = null)
{
    public static Guid FolderKey(int index) => new(index, 0, 0, new byte[8]);
    public static bool Allowed(StatusEffect e, bool continuous) => e.Proximity == null && (continuous
        ? e.DurationSeconds > 0 && e.Modifier is "ac" or "attack" or "check" or "stat"
        : e.Modifier is "damage" or "dot" or "recover" or "ac" or "stat" or "check" or "attack" or StatusEffect.Stun);
}
public sealed record TerrainLibrary(int Version, TerrainTile[] Tiles, Guid? NewFolder = null)
{
    public static readonly string[] Icons = ["Floor", "Wall", "Water", "Bridge", "Forest", "Fire", "Trap", "Stairs", "Door", "Skull", "Star", "Camp"];
    public static TerrainLibrary Default => new(0, [
        new("Floor", "Floor", "30353E", "Open stone floor"),
        new("Wall", "Wall", "55515A", "Blocks passage"),
        new("Water", "Water", "225674", "Deep water"),
        new("Bridge", "Bridge", "81552F", "Wooden crossing"),
        new("Thicket", "Forest", "315A44", "Dense cover"),
        new("Lava", "Fire", "AA4724", "Extreme heat"),
        new("Trap", "Trap", "883B36", "Pressure plate"),
        new("Stairs", "Stairs", "614C83", "Passage to another floor")]);
}
public sealed record PlaySessionCell(int Index, int Color, string Text, bool? Revealed = null, int? LastRoll = null);
public sealed record TrapAction(int Index, string Command, Guid? Pawn = null, bool Effects = false);
public sealed record PlaySessionBoardLayout(int GridSize, int CellSize, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Rows = null)
{
    [JsonIgnore] public int Columns => GridSize;
    [JsonIgnore] public int RowCount => Rows ?? Columns;
    [JsonIgnore] public int CellCount => Columns * RowCount;
}
public sealed record PlaySessionEnemyStats(string Name, int HitPoints = 10, int MaxHitPoints = 10, int Movement = 6, int ArmorClass = 10);
public sealed record PlaySessionEnemyEffect(StatusEffect Definition, DateTimeOffset ExpiresAt, int? ArmorPoints = null);
public sealed record PlaySessionFigurine(Guid Id, int Index, Guid? OwnerId, string Label, int Version = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionEnemyStats? Enemy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionEnemyEffect[]? Effects = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EnemyDesign? Design = null);
public sealed record PlaySessionFigurineEdit(Guid? Id = null, int? Index = null, string Label = "", bool Enemy = false, int? Version = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionEnemyStats? Stats = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? DesignId = null);
public sealed record PlaySessionNotes(string Text, int Version = 1);
public sealed record PlaySessionDice(int Count, int Sides, int Bonus)
{
    [JsonIgnore]
    public bool IsValid => Count is >= 1 and <= 20 && Sides is >= 1 and <= 200 && Bonus is >= -100 and <= 100;
    [JsonIgnore]
    public bool IsD20 => Count == 1 && Sides == 20;
    public override string ToString() => $"{Count}d{Sides}{(Bonus == 0 ? "" : $" {Bonus:+0;-0}")}";
}
public sealed record PlaySessionEnemyAttack(Guid AttackerId, PlaySessionDice ToHit, PlaySessionDice Damage,
    Guid? PlayerId = null, Guid? EnemyId = null, int[]? Pattern = null, int? Center = null, int Rotation = 0, Guid[]? Preview = null, Guid? SkillId = null, int? LibraryVersion = null);
public sealed record PlaySessionRoll(Guid Id, string Roller, string Action, CombatRoll? Roll, string Detail, DateTimeOffset At);
public sealed record SessionMoodle(MoodleEffect Effect, DateTimeOffset? ExpiresAt = null, int? Turns = null);
public sealed record PlaySessionView(Guid Id, string Title, Guid? HostId, int BoardVersion,
    PlaySessionPlayer[] Players, PlaySessionCell[] Cells, PlaySessionRoll[] Rolls, PlaySessionFigurine[]? Figurines = null, string Notes = "", int NotesVersion = 1,
    int GridSize = PlaySessionEdit.DefaultGridSize, int CellSize = PlaySessionEdit.DefaultCellSize,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionNotes? PrivateHostNotes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SkillLibraryVersion = null,
    CombatSkill[]? Skills = null, CombatAttackProfile? Attack = null, bool CanAct = false, int? Rows = null,
    int AbilityPoints = CharacterVitals.DefaultAbilityPoints,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ProximityEnabled = false, SessionEncounter? Encounter = null, string[]? TerrainLabels = null, string? InviteCode = null, TerrainTile[]? Palette = null, CombatSkill[]? EnemySkills = null,
    Holding?[]? Potions = null, Dictionary<Guid, SessionMoodle[]>? Moodles = null)
{
    [JsonIgnore] public PlaySessionBoardLayout Layout => new(GridSize, CellSize, Rows ?? GridSize);
}
public sealed record PlaySessionState(PlaySessionView? Current, PlaySessionInvite[] Invites, PlaySessionListing[] Sessions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool WorldProximityEnabled = false);
public sealed record PlaySessionEdit(string Action, Guid? SessionId = null, Guid? PlayerId = null,
    string Title = "", PlaySessionCell? Cell = null, int? BoardVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionFigurineEdit? Figurine = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NotesVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionBoardLayout? Layout = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionEnemyAttack? EnemyAttack = null, Guid? TurnId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BoardTemplate? Template = null, PlaySessionCell[]? Paint = null, TrapAction? Trap = null)
{
    public const int ActiveSessionLimit = 5;
    public const int MaximumNotes = 500;
    public const int DefaultGridSize = 8;
    public const int MinimumGridSize = 4;
    public const int MaximumGridSize = 16;
    public const int DefaultCellSize = 40;
    public const int MinimumCellSize = 20;
    public const int MaximumCellSize = 80;
    public const int ColorCount = 8;
    public const int MaximumCellText = 100;
    public const int MaximumFigurineLabel = 5;
    public const int MaximumEnemyName = 60;
    public const int MaximumEnemyHitPoints = 9999;
    public const int MaximumEnemyMovement = 99;
    public const int MaximumEnemyArmorClass = 99;
}

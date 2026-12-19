using AmorRP.Contracts.Combat;
using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Roleplay;

public sealed record PlaySessionInvite(Guid Id, string Title, string Host);
public sealed record PlaySessionListing(Guid Id, string Title, bool Hosted);
public sealed record PlaySessionPlayer(Guid Id, string Name, string WorldId, bool Online, bool Invited,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CharacterVitals? Vitals = null);
public sealed record PlaySessionCell(int Index, int Color, string Text);
public sealed record PlaySessionBoardLayout(int GridSize, int CellSize);
public sealed record PlaySessionFigurine(Guid Id, int Index, Guid? OwnerId, string Label, int Version = 1);
public sealed record PlaySessionFigurineEdit(Guid? Id = null, int? Index = null, string Label = "", bool Enemy = false, int? Version = null);
public sealed record PlaySessionRoll(Guid Id, string Roller, string Action, CombatRoll? Roll, string Detail, DateTimeOffset At);
public sealed record PlaySessionView(Guid Id, string Title, Guid? HostId, int BoardVersion,
    PlaySessionPlayer[] Players, PlaySessionCell[] Cells, PlaySessionRoll[] Rolls, PlaySessionFigurine[]? Figurines = null, string Notes = "", int NotesVersion = 1,
    int GridSize = PlaySessionEdit.DefaultGridSize, int CellSize = PlaySessionEdit.DefaultCellSize);
public sealed record PlaySessionState(PlaySessionView? Current, PlaySessionInvite[] Invites, PlaySessionListing[] Sessions);
public sealed record PlaySessionEdit(string Action, Guid? SessionId = null, Guid? PlayerId = null,
    string Title = "", PlaySessionCell? Cell = null, int? BoardVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionFigurineEdit? Figurine = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NotesVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionBoardLayout? Layout = null)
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
}

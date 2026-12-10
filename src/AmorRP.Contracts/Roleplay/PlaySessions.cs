using AmorRP.Contracts.Combat;
using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Roleplay;

public sealed record PlaySessionInvite(Guid Id, string Title, string Host);
public sealed record PlaySessionPlayer(Guid Id, string Name, string WorldId, bool Online, bool Invited);
public sealed record PlaySessionCell(int Index, int Color, string Text);
public sealed record PlaySessionFigurine(Guid Id, int Index, Guid? OwnerId, string Label, int Version = 1);
public sealed record PlaySessionFigurineEdit(Guid? Id = null, int? Index = null, string Label = "", bool Enemy = false, int? Version = null);
public sealed record PlaySessionRoll(Guid Id, string Roller, string Action, CombatRoll? Roll, string Detail, DateTimeOffset At);
public sealed record PlaySessionView(Guid Id, string Title, Guid? HostId, int BoardVersion,
    PlaySessionPlayer[] Players, PlaySessionCell[] Cells, PlaySessionRoll[] Rolls, PlaySessionFigurine[]? Figurines = null);
public sealed record PlaySessionState(PlaySessionView? Current, PlaySessionInvite[] Invites);
public sealed record PlaySessionEdit(string Action, Guid? SessionId = null, Guid? PlayerId = null,
    string Title = "", PlaySessionCell? Cell = null, int? BoardVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlaySessionFigurineEdit? Figurine = null)
{
    public const int BoardSide = 8;
    public const int ColorCount = 8;
    public const int MaximumCellText = 100;
    public const int MaximumFigurineLabel = 5;
}

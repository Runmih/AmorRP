namespace AmorRP.Server.Infrastructure.Persistence;

public sealed class DefinitionRevisionRow
{
    public string? GearJson { get; set; }
    public int? MaxStackSize { get; set; }
    public int StatPoints { get; set; }
    public string? TomeUnlockJson { get; set; }
    public Guid? TomeSkillId { get; set; }
    public string? TomeSkillName { get; set; }
    public string? StatusEffectJson { get; set; }
    public bool AppliesWhileCarried { get; set; }
    public Guid CommunityId { get; set; }
    public Guid DefinitionId { get; set; }
    public int Revision { get; set; }
    public int TypeDataVersion { get; set; } = 1;
    public string Name { get; set; } = "";
    public Guid CategoryId { get; set; }
    public string Description { get; set; } = "";
    public bool Enabled { get; set; }
    public int CreationCost { get; set; }
    public int BonusPoints { get; set; }
    public string? UseTarget { get; set; }
    public string UseMessage { get; set; } = "";
}

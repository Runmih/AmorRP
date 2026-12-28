namespace AmorRP.Contracts.Seasons;

public sealed record SeasonSummary(Guid Id, string Name, string State, int Version);
public sealed record SeasonContext(bool IsAdministrator, Guid? ActiveSeasonId, SeasonSummary[] Seasons, string[] MyCapabilities);
public sealed record SeasonTransition(string ConfirmName);
public sealed record SeasonCreationPermission(AmorRP.Contracts.Auth.Character Character, bool CanCreate, bool IsAdministrator, int Version, string Etag);
public sealed record SeasonCreationPermissionPage(SeasonCreationPermission[] Items, string? NextCursor);
public sealed record SeasonCreationPermissionEdit(bool CanCreate, string Reason);

public static class SeasonCapabilities
{
    public const string Create = "seasons.create";
    public static readonly string[] FormerModeration = ["season.profile", "badges.manage", "currency.settings", "combat.health"];
    public static readonly string[] Editors = ["classes.edit", "effects.edit", "skills.edit", "spells.edit", "enemies.edit", "terrain.edit"];
    public static readonly string[] Additional = [.. FormerModeration, .. Editors, "tomes.edit", "other.edit", "crafting.bonuses"];

    public static bool Includes(string[] grants, string key) => grants.Contains(key)
        || (grants.Contains("season.moderate") && FormerModeration.Contains(key))
        || (key == "crafting.bonuses" && grants.Contains("members.gameplay.manage"));

    public static bool MayOrganize(string list, Func<string, bool> hasPermission) => list switch
    {
        "abilities" => hasPermission("skills.edit") && hasPermission("spells.edit"),
        "classes" or "effects" or "terrain" or "enemies" => hasPermission(list + ".edit"),
        _ => false
    };
    public const string PreviewDraft = "season.draft.preview";
}

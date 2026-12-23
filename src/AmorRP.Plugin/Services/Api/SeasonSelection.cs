using AmorRP.Contracts.Seasons;

namespace AmorRP.Plugin.Services.Api;

internal static class SeasonSelection
{
    public static bool CanCreate(SeasonContext? context) => context?.MyCapabilities?.Contains(SeasonCapabilities.Create) == true;
    // Discovery and the membership list are separate reads. Prefer the active state
    // from the list we can actually display so a rollover between reads is not lost.
    public static Guid? ObservedActive(IReadOnlyList<Season> seasons, Guid? discovered) =>
        seasons.FirstOrDefault(x => x.SeasonState == "active")?.Id ?? discovered;

    public static Season? Choose(IReadOnlyList<Season> seasons, Guid? selected, Guid? active, Guid? previouslyActive, bool observed, bool canBrowse)
    {
        var chosen = seasons.FirstOrDefault(x => x.Id == selected);
        if (chosen?.SeasonState == "draft") return chosen;
        if (!canBrowse)
            return seasons.FirstOrDefault(x => x.Id == active && x.SeasonState == "active");
        if (active.HasValue && (!observed || active != previouslyActive))
            return seasons.FirstOrDefault(x => x.Id == active) ?? chosen ?? seasons.FirstOrDefault();
        return chosen ?? seasons.FirstOrDefault(x => x.Id == active) ?? seasons.FirstOrDefault();
    }

    public static bool CanSubmit(Season? season, CommandRequest command) =>
        season == null || IsLive(season) || !command.Path.StartsWith("api/v2/seasons/", StringComparison.Ordinal)
        || command.Operation.Kind is CommandKind.ActivateSeason or CommandKind.ArchiveSeason or CommandKind.SetSeasonCreationPermission
        || season.SeasonState == "draft" && IsDraftEdit(command.Operation.Kind);

    public static bool IsLive(Season? season) => season?.SeasonState == "active";
    public static bool ReadOnly(Season? season) => season?.SeasonState == "archived";

    private static bool IsDraftEdit(CommandKind kind) => kind is
        CommandKind.EditSeason or CommandKind.SetSeasonLogo or CommandKind.RemoveSeasonLogo
        or CommandKind.EditSeasonWorld or CommandKind.SetSeasonWorldImage or CommandKind.RemoveSeasonWorldImage
        or CommandKind.EditCurrency or CommandKind.SetCurrencyIcon or CommandKind.RemoveCurrencyIcon or CommandKind.EditPolicy
        or CommandKind.EditBillingPolicy or CommandKind.SetDiscordPolicy or CommandKind.EditPermitPolicy
        or CommandKind.EditCombatPolicy or CommandKind.SaveEnemies or CommandKind.SaveTerrain or CommandKind.SaveSkillLibrary or CommandKind.EditResetPotion or CommandKind.EditClassPolicy or CommandKind.SetClassImage or CommandKind.RemoveClassImage
        or CommandKind.SaveGatheringSettings or CommandKind.SaveHuntingSettings or CommandKind.EditOwnershipEffect
        or CommandKind.SaveStatusEffect or CommandKind.DeleteStatusEffect or CommandKind.EditEditorFolders
        or CommandKind.CreateRecipe or CommandKind.EditRecipe or CommandKind.RetireRecipe or CommandKind.SaveShopProduct or CommandKind.DeleteShopProduct
        or CommandKind.EditMemberPermissions or CommandKind.EditMemberCraftingLimits or CommandKind.EditTradingPermission or CommandKind.PublishAnnouncement
        or CommandKind.CreateGroup or CommandKind.EditGroup or CommandKind.DeleteGroup or CommandKind.SetGroupLogo or CommandKind.RemoveGroupLogo
        or CommandKind.EditGroupFeatures or CommandKind.EditGroupStaff or CommandKind.EditGroupBilling or CommandKind.RemoveGroupMember
        or CommandKind.SaveGroupNotice or CommandKind.DeleteGroupNotice or CommandKind.PublishGroupAnnouncement
        or CommandKind.CreateGroupEvent or CommandKind.EditGroupEvent or CommandKind.DeleteGroupEvent;
}

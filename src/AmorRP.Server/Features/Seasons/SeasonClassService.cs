using AmorRP.Server.Features.Catalog;
using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Combat;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Seasons;

public sealed partial class SeasonClassService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands)
{
    internal static SeasonClass[] Classes(CommunityRow season) =>
        JsonSerializer.Deserialize<SeasonClass[]>(season.ClassCatalog) ?? [];

    internal static IEnumerable<SeasonClass> Selected(CommunityRow season, MembershipRow member) =>
        member.ClassIds.Length == 0 ? [] : Classes(season).Where(c => member.ClassIds.Contains(c.Id));

    internal static int PotionCapacity(CommunityRow season, MembershipRow member) =>
        Selected(season, member).Select(c => c.PotionSlots).DefaultIfEmpty().Max();

    private static int PotionCapacity(SeasonClass[] classes, Guid[] selected) =>
        classes.Where(c => selected.Contains(c.Id)).Select(c => c.PotionSlots).DefaultIfEmpty().Max();

    internal static int CraftingAllowance(CommunityRow season, MembershipRow member, string kind)
    {
        if (member.ClassIds.Length == 0) return 0;
        var grant = kind switch
        {
            "potion_points" => "items.potion.create",
            "cooking_points" => "items.cooking.create",
            "gathering_points" => CraftingTypes.GatherPermission,
            CombatRules.BlacksmithingQuota => CraftingTypes.BlacksmithPermission,
            _ => null
        };
        if (grant == null || !SeasonAccess.HasAction(season, member, grant)) return 0;
        return Selected(season, member).Where(c => c.Grants.Contains(grant))
            .Select(c => c.Crafting is { } bonus ? kind switch
            {
                "potion_points" => bonus.Alchemy,
                "cooking_points" => bonus.Cooking,
                "gathering_points" => bonus.Gathering,
                _ => bonus.Blacksmithing
            } : 0).DefaultIfEmpty().Max();
    }

    private static bool ValidBonus(int bonus, SeasonClass c, int grantIndex) =>
        bonus is >= 0 and <= 100000 && (bonus == 0 || c.Grants.Contains(CraftingTypes.ClassGameplayGrants[grantIndex]));

    private static ClassPolicy Policy(CommunityRow season) =>
        new(season.ClassSlots, season.ClassResetPrice, Classes(season), season.GroupRecipeLimit);

    private static bool NeedsCorrection(ClassPolicy policy, MembershipRow member) =>
        member.ClassIds.Length > policy.Slots || member.ClassIds.Except(policy.Classes.Select(c => c.Id)).Any();

    private async Task<ClassSelection> ViewAsync(CommunityRow season, MembershipRow member, CancellationToken ct)
    {
        var policy = Policy(season);
        var groups = await ClassGroupsAsync(season.Id, member.CharacterId, ct);
        var available = policy.Classes.Where(entry => CanSelect(entry, member, groups)).ToArray();
        var availablePolicy = policy with { Classes = available };
        var visible = SeasonAccess.HasAction(season, member, "classes.edit") ? policy : availablePolicy;
        if (SeasonAccess.HasAction(season, member, "tomes.edit") && visible != policy)
            visible = policy with { Classes = policy.Classes.Where(c => c.Visibility == "private" || available.Contains(c)).ToArray() };
        var publishedIds = visible.Classes.SelectMany(c => c.SkillIds ?? []).ToHashSet();
        var abilities = CombatService.Library(season).Skills.Where(skill => publishedIds.Contains(skill.Id)).ToArray();
        return new(visible, season.ClassPolicyVersion, member.ClassIds, member.ClassSelectionVersion, NeedsCorrection(availablePolicy, member),
            abilities, available.Select(entry => entry.Id).ToArray());
    }

    private static void ApplyGrants(ClassPolicy policy, MembershipRow member) =>
        member.ClassCapabilities = policy.Classes.Where(c => member.ClassIds.Contains(c.Id)).SelectMany(c => c.Grants).Distinct().ToArray();

    public async Task<IResult> ReadAsync(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        return Results.Json(await ViewAsync(season, member, ct));
    }

    public async Task<IResult> PolicyAsync(HttpContext h, Guid id, ClassPolicyEdit edit, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id], ct);
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(season, member, "classes.edit");
        var replay = await commands.ReplayAsync(h, scope, edit, ct);
        if (replay != null) return commands.Replay(replay);
        ApiFault.Require(edit.ExpectedVersion == season.ClassPolicyVersion, 409, "class_policy_changed", "Reload the class settings.");
        var policy = edit.Policy;
        ApiFault.Require(policy != null && policy.Slots is >= 1 and <= 8 &&
            policy.GroupRecipeLimit is >= 0 and <= 100 && policy.Classes is { Length: <= 32 }, 422, "invalid_class_policy", "Choose valid class slots and recipe limits.");
        ApiFault.Require(season.OwnerCharacterId == actor ||
            policy!.Slots == season.ClassSlots && policy.GroupRecipeLimit == season.GroupRecipeLimit,
            403, "owner_required", "Only the owner can change class slots and group recipe limits.");
        var previousClasses = Classes(season);
        var seen = new HashSet<Guid>();
        var groupIds = await db.Groups.Where(group => group.CommunityId == id && !group.Deleted).Select(group => group.Id).ToArrayAsync(ct);
        var skillIds = CombatService.Library(season).Skills.Select(skill => skill.Id).ToHashSet();
        foreach (var c in policy!.Classes)
            ApiFault.Require(c != null && c.Id != Guid.Empty && seen.Add(c.Id) &&
                c.IconId is >= 0 and <= 999999 && PlainText.Error(c.Name, 80) == null && PlainText.Error(c.Description, 300, multiline: true, required: false) == null &&
                c.Grants != null && c.Grants.Distinct().Count() == c.Grants.Length && c.Grants.All(CraftingTypes.ClassGameplayGrants.Contains)
                && (c.SkillIds == null || (c.SkillIds.Distinct().Count() == c.SkillIds.Length && c.SkillIds.All(skillIds.Contains)
                    && (c.SkillIds.Length <= SeasonClass.MaximumSkills
                        || previousClasses.Any(previous => previous.Id == c.Id && c.SkillIds.All(skill => previous.SkillIds?.Contains(skill) == true)))))
                && (c.WeaponProficiencies == null || (c.WeaponProficiencies.Length <= CombatRules.WeaponTypes.Count
                    && c.WeaponProficiencies.Distinct().Count() == c.WeaponProficiencies.Length
                    && c.WeaponProficiencies.All(CombatRules.WeaponTypes.Contains)))
                && (c.Visibility == "group" ? c.GroupId is { } groupId
                    && (groupIds.Contains(groupId) || previousClasses.Any(previous => previous.Id == c.Id && previous.GroupId == groupId))
                    : c.GroupId == null && c.Visibility is null or "global" or "private")
                && c.DownedBehavior is "normal" or "stay_standing"
                && c.PotionSlots is >= 0 and <= CombatEquip.MaximumPotionSlots
                && c.MovementModifier is >= -SeasonClass.MovementModifierLimit and <= SeasonClass.MovementModifierLimit
                && (c.Crafting is not { } bonus || (ValidBonus(bonus.Alchemy, c, 0) && ValidBonus(bonus.Cooking, c, 1)
                    && ValidBonus(bonus.Gathering, c, 2) && ValidBonus(bonus.Blacksmithing, c, 3))),
                422, "invalid_class", "Choose valid class grants, crafting allowances, potion slots, movement modifiers, weapon proficiencies and up to five abilities.");

        // Only the validated image endpoint may change artwork references.
        policy = policy with { Classes = policy.Classes.Select(c => c with
            { ArtworkId = previousClasses.FirstOrDefault(old => old.Id == c.Id)?.ArtworkId }).ToArray() };
        foreach (var removed in previousClasses.Where(old => !seen.Contains(old.Id)))
            await Media.MediaAssets.RemoveAsync(db, id, removed.ArtworkId, ArtworkPurpose, ct);
        season.ClassSlots = policy.Slots;
        season.GroupRecipeLimit = policy.GroupRecipeLimit;
        season.ClassCatalog = JsonSerializer.Serialize(policy.Classes);
        season.ClassPolicyVersion++;
        season.InventoryVersion++;
        var members = await db.Memberships.Where(m => m.CommunityId == id && m.ClassIds.Length > 0).ToArrayAsync(ct);
        var changedCapacity = new Dictionary<Guid, int>();
        var scopes = await db.GroupMemberships.Where(link => link.CommunityId == id && groupIds.Contains(link.GroupId))
            .Select(link => new { link.CharacterId, link.GroupId }).ToArrayAsync(ct);
        var byCharacter = scopes.ToLookup(link => link.CharacterId, link => link.GroupId);
        var byClass = policy.Classes.ToDictionary(entry => entry.Id);
        foreach (var chosen in members)
        {
            var previousCapacity = PotionCapacity(previousClasses, chosen.ClassIds);
            var groups = byCharacter[chosen.CharacterId].ToHashSet();
            var allowed = chosen.ClassIds.Where(classId => !byClass.TryGetValue(classId, out var entry)
                || CanSelect(entry, chosen, groups)).ToArray();
            if (allowed.Length != chosen.ClassIds.Length)
            {
                chosen.ClassIds = allowed;
                chosen.ClassSelectionVersion++;
            }
            ApplyGrants(policy, chosen);
            await Equipment.RecheckAsync(db, season, chosen, ct);
            var capacity = PotionCapacity(policy.Classes, chosen.ClassIds);
            if (previousCapacity != capacity) changedCapacity.Add(chosen.CharacterId, Math.Min(previousCapacity, capacity));
        }
        if (changedCapacity.Count > 0)
        {
            var affected = changedCapacity.Keys.ToArray();
            var sheets = await db.CombatSheets.Where(sheet => sheet.CommunityId == id && affected.Contains(sheet.CharacterId)).ToArrayAsync(ct);
            foreach (var sheet in sheets) CombatService.TrimPotionSlots(sheet, changedCapacity[sheet.CharacterId]);
        }
        var op = commands.New(h, scope, edit, actor, id, "classes.configure");
        op.Summary = "Updated classes and recipe limits.";
        var result = await commands.SaveAsync(h, op, new CommandResult<ClassSelection>(op.Id, await ViewAsync(season, member, ct)), ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<IResult> SelectAsync(HttpContext h, Guid id, ClassSelectionEdit edit, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id], ct);
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        var replay = await commands.ReplayAsync(h, scope, edit, ct);
        if (replay != null) return commands.Replay(replay);
        ApiFault.Require(edit.PolicyVersion == season.ClassPolicyVersion && edit.SelectionVersion == member.ClassSelectionVersion,
            409, "class_selection_changed", "Reload the available classes and your current selection.");
        var policy = Policy(season);
        var groups = await ClassGroupsAsync(id, actor, ct);
        policy = policy with { Classes = policy.Classes.Where(entry => CanSelect(entry, member, groups)).ToArray() };
        ApiFault.Require(edit.Selected != null && edit.Selected.Length <= policy.Slots &&
            edit.Selected.Distinct().Count() == edit.Selected.Length && edit.Selected.All(i => policy.Classes.Any(c => c.Id == i)),
            422, "invalid_class_selection", "Choose distinct available classes within your slot limit.");
        var selected = edit.Selected!;
        ApiFault.Require(!member.ClassIds.ToHashSet().SetEquals(selected), 422, "class_selection_unchanged", "Choose a different set of classes.");
        // An owner policy change permits the smallest correction needed to fit the new choices.
        var retained = member.ClassIds.Intersect(policy.Classes.Select(c => c.Id)).ToArray();
        ApiFault.Require(selected.Intersect(retained).Count() >= Math.Min(policy.Slots, retained.Length), 409,
            "reset_potion_required", "Use a Character Reset Potion before replacing chosen classes.");
        var previousCapacity = PotionCapacity(policy.Classes, member.ClassIds);
        var capacity = PotionCapacity(policy.Classes, selected);
        if (previousCapacity != capacity && await db.CombatSheets.FindAsync([id, actor], ct) is { } sheet)
            CombatService.TrimPotionSlots(sheet, Math.Min(previousCapacity, capacity));
        member.ClassIds = selected;
        member.ClassSelectionVersion++;
        ApplyGrants(policy, member);
        await Equipment.RecheckAsync(db, season, member, ct);
        season.InventoryVersion++;
        var op = commands.New(h, scope, edit, actor, id, "classes.select");
        op.SubjectCharacterId = actor;
        op.Summary = "Updated class selection.";
        var result = await commands.SaveAsync(h, op, new CommandResult<ClassSelection>(op.Id, await ViewAsync(season, member, ct)), ct);
        await tx.CommitAsync(ct);
        return result;
    }
    private async Task<HashSet<Guid>> ClassGroupsAsync(Guid season, Guid character, CancellationToken ct) =>
        (await GroupRecipes.Memberships(db, season, character).ToArrayAsync(ct)).ToHashSet();

    internal static bool CanSelect(SeasonClass entry, MembershipRow member, HashSet<Guid> groups) => entry.Visibility switch
    {
        "private" => member.LearnedClassIds.Contains(entry.Id),
        "group" => entry.GroupId is { } group && groups.Contains(group),
        _ => true
    };

    internal static async Task RevokeGroupClassesAsync(AmorDbContext db, Guid seasonId, Guid groupId, Guid? character, CancellationToken ct)
    {
        var season = await db.Seasons.SingleAsync(row => row.Id == seasonId, ct);
        var policy = Policy(season);
        var revoked = policy.Classes.Where(entry => entry.Visibility == "group" && entry.GroupId == groupId).Select(entry => entry.Id).ToHashSet();
        if (revoked.Count == 0) return;
        var selected = await db.Memberships.Where(row => row.CommunityId == seasonId
            && (!character.HasValue || row.CharacterId == character.Value) && row.ClassIds.Length > 0).ToArrayAsync(ct);
        foreach (var member in selected)
        {
            var retained = member.ClassIds.Where(id => !revoked.Contains(id)).ToArray();
            if (retained.Length == member.ClassIds.Length) continue;
            var oldCapacity = PotionCapacity(policy.Classes, member.ClassIds);
            member.ClassIds = retained;
            member.ClassSelectionVersion++;
            ApplyGrants(policy, member);
            await Equipment.RecheckAsync(db, season, member, ct);
            var newCapacity = PotionCapacity(policy.Classes, retained);
            if (newCapacity < oldCapacity && await db.CombatSheets.FindAsync([seasonId, member.CharacterId], ct) is { } sheet)
                CombatService.TrimPotionSlots(sheet, newCapacity);
        }
        season.InventoryVersion++;
    }

}

using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Features.Moodles;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using AmorRP.Server.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AmorRP.Server.Features.Catalog;

public sealed class CatalogService(AmorDbContext db, SessionAccess sessions, SeasonAccess communities,
    CommandStore commands, PageCursor cursors, IOptions<ServicePolicyOptions> policy, StatusEffectService effects)
{
    public static Category View(CategoryRow row) => new(row.Id, row.CommunityId, row.Name, row.AllowedTypeIds, row.Retired, row.Version);
    public static Definition View(DefinitionRow row, DefinitionRevisionRow rev) => new(row.Id, row.CommunityId, row.TypeId,
        rev.Revision, rev.TypeDataVersion, rev.Name, rev.CategoryId, rev.Description, rev.Enabled, row.Retired, new(rev.CreationCost, rev.UseMessage, rev.UseTarget), rev.BonusPoints, row.GroupId, StatusEffectService.Decode(rev.StatusEffectJson), CombatService.Gear(rev.GearJson), rev.StatPoints, rev.MaxStackSize,
        rev.TomeUnlockJson != null ? JsonSerializer.Deserialize<TomeLesson>(rev.TomeUnlockJson)
            : rev.TomeSkillId is { } skill ? new(skill, rev.TomeSkillName ?? rev.Name) : null, row.Private,
        CanCraft: !CraftingTypes.IsRewardItem(row.TypeId), AppliesWhileCarried: rev.AppliesWhileCarried);
    public static void Seed(AmorDbContext db, Guid communityId)
    {
        db.Categories.AddRange(new CategoryRow { CommunityId = communityId, Name = "Alchemy", AllowedTypeIds = CraftingTypes.Alchemy },
            new CategoryRow { CommunityId = communityId, Name = "Cooking", AllowedTypeIds = CraftingTypes.Cooking },
            new CategoryRow { CommunityId = communityId, Name = "Blacksmithing", AllowedTypeIds = ["weapon", "armor", "shield"] },
            new CategoryRow { CommunityId = communityId, Name = "Temp Armor", AllowedTypeIds = [CraftingTypes.TempArmor] },
            new CategoryRow { CommunityId = communityId, Name = "Books", AllowedTypeIds = ["book", "letter", "note"] },
            new CategoryRow { CommunityId = communityId, Name = "Tomes", AllowedTypeIds = [CraftingTypes.Tome] },
            new CategoryRow { CommunityId = communityId, Name = "Other", AllowedTypeIds = [CraftingTypes.OtherItem] },
            new CategoryRow { CommunityId = communityId, Name = "Supply", AllowedTypeIds = [CraftingTypes.RewardSupply] });
    }
    public async Task<CategoryRow> RequireCategoryAsync(Guid communityId, Guid id, string type, CancellationToken ct)
    {
        var row = await db.Categories.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.Id == id, ct);
        ApiFault.Require(row != null && !row.Retired && row.AllowedTypeIds.Contains(type), 422, "invalid_category", "Choose an active category that accepts this item type.");
        return row!;
    }
    public async Task<IResult> CategoriesAsync(HttpContext h, Guid communityId, Guid? id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId; var (community, _) = await communities.RequireAsync(communityId, actor, ct);
        if (id.HasValue)
        {
            var row = await db.Categories.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.Id == id, ct);
            ApiFault.Require(row != null, 404, "not_found", "Category not found."); h.Response.Headers.ETag = CommandStore.ETag("category", row!.Id, row.Version); return Results.Json(View(row));
        }
        var scope = $"categories:{communityId}:{actor}"; var (limit, after) = cursors.Read(h, scope);
        var query = db.Categories.Where(x => x.CommunityId == communityId);
        if (after.HasValue) query = query.Where(x => x.Id.CompareTo(after.Value) > 0);
        var rows = await query.OrderBy(x => x.Id).Take(limit + 1).ToArrayAsync(ct);
        return Results.Json(new CategoryPage(rows.Take(limit).Select(View).ToArray(), rows.Length > limit ? cursors.Write(rows[limit - 1].Id, scope) : null, community.InventoryVersion.ToString()));
    }
    public async Task<IResult> CategoryCommandAsync(HttpContext h, Guid communityId, Guid? id, CategoryEdit? body, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId; await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, ["character:" + actor, "season:" + communityId], ct);
        var (community, _) = await communities.RequireAsync(communityId, actor, ct); SeasonAccess.Owner(community, actor);
        var scope = "character:" + actor; var replay = await commands.ReplayAsync(h, scope, body, ct); if (replay != null) return commands.Replay(replay);
        ApiFault.Require(await db.Categories.CountAsync(x => x.CommunityId == communityId, ct) < policy.Value.MaxCategoriesPerCommunity || id.HasValue, 409, "catalog_full", "Category limit reached.");
        var row = id.HasValue ? await db.Categories.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.Id == id, ct) : new CategoryRow { CommunityId = communityId };
        ApiFault.Require(row != null, 404, "not_found", "Category not found.");
        if (id.HasValue) CommandStore.Match(h, CommandStore.ETag("category", row!.Id, row.Version));
        if (body != null)
        {
            ApiFault.Text(body.Name, 80); ApiFault.Require(body.AllowedTypeIds is { Length: > 0 } && body.AllowedTypeIds.Length <= CraftingTypes.All.Length && body.AllowedTypeIds.All(x => CraftingTypes.All.Contains(x)) && body.AllowedTypeIds.Distinct().Count() == body.AllowedTypeIds.Length, 422, "invalid_request", "Select supported item types.");
            ApiFault.Require(!row!.Retired, 409, "category_retired", "Retired categories cannot be edited.");
            row.Name = body.Name.Trim(); row.AllowedTypeIds = body.AllowedTypeIds;
        }
        else row!.Retired = true;
        if (id.HasValue) row!.Version++; else db.Categories.Add(row!);
        community.InventoryVersion++;
        var op = commands.New(h, scope, body, actor, communityId, id == null ? "category.create" : body == null ? "category.retire" : "category.edit");
        op.Summary = $"{op.Kind}: {row!.Name}."; h.Response.Headers.ETag = CommandStore.ETag("category", row.Id, row.Version);
        var result = await commands.SaveAsync(h, op, new CommandResult<Category>(op.Id, View(row)), ct); await tx.CommitAsync(ct); return result;
    }
    public async Task<IResult> DefinitionsAsync(HttpContext h, Guid communityId, Guid? id, int? revision, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (community, member) = await communities.RequireAsync(communityId, actor, ct);
        var groupIds = await GroupRecipes.Memberships(db, communityId, actor).ToArrayAsync(ct);
        var canSeeAll = SeasonAccess.HasAction(community, member, ItemReward.Permission);
        var otherEditor = SeasonAccess.HasAction(community, member, "other.edit");
        var tomeEditor = SeasonAccess.HasAction(community, member, "tomes.edit");
        bool CanCraft(DefinitionRow row) => !CraftingTypes.IsRewardItem(row.TypeId)
            && (!row.Private || member.LearnedRecipeIds.Contains(row.Id))
            && (row.GroupId == null || groupIds.Contains(row.GroupId.Value));
        var visibleTypes = CraftingTypes.All.Where(CraftingTypes.IsRecipe).Where(type =>
            type == CraftingTypes.Tome || SeasonAccess.HasAction(community, member, CraftingTypes.CraftPermission(type)) ||
            SeasonAccess.HasAction(community, member, CraftingTypes.RecipePermission(type))).ToArray();
        var lessonTypes = CraftingTypes.All.Where(CraftingTypes.IsRecipe).ToArray();
        var query = db.Definitions.Where(x => x.CommunityId == communityId &&
            (canSeeAll || (tomeEditor && x.Private && lessonTypes.Contains(x.TypeId)) || (otherEditor && CraftingTypes.RewardItems.Contains(x.TypeId)) || (tomeEditor && x.TypeId == CraftingTypes.Tome) || (!CraftingTypes.RewardItems.Contains(x.TypeId) && (!x.Private || member.LearnedRecipeIds.Contains(x.Id))
                && (x.GroupId == null || (groupIds.Contains(x.GroupId.Value) && visibleTypes.Contains(x.TypeId))))));
        if (id.HasValue)
        {
            var row = await query.SingleOrDefaultAsync(x => x.Id == id, ct);
            ApiFault.Require(row != null, 404, "not_found", "Definition not found.");
            var rev = await db.DefinitionRevisions.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.DefinitionId == id && x.Revision == (revision ?? row!.Revision), ct);
            ApiFault.Require(rev != null, 404, "not_found", "Definition revision not found.");
            h.Response.Headers.ETag = CommandStore.ETag("definition", row!.Id, row.Revision); return Results.Json(View(row, rev!) with { CanCraft = CanCraft(row) });
        }
        var scope = $"definitions:{communityId}:{actor}"; var (limit, after) = cursors.Read(h, scope);
        if (after.HasValue) query = query.Where(x => x.Id.CompareTo(after.Value) > 0);
        var rows = await query.OrderBy(x => x.Id).Take(limit + 1).ToArrayAsync(ct); var items = new List<Definition>();
        foreach (var row in rows.Take(limit)) items.Add(View(row, await db.DefinitionRevisions.SingleAsync(x => x.CommunityId == communityId && x.DefinitionId == row.Id && x.Revision == row.Revision, ct)) with { CanCraft = CanCraft(row) });
        return Results.Json(new DefinitionPage(items.ToArray(), rows.Length > limit ? cursors.Write(rows[limit - 1].Id, scope) : null, community.InventoryVersion.ToString()));
    }
    public async Task<IResult> DefinitionCommandAsync(HttpContext h, Guid communityId, Guid? id, DefinitionWrite? body, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId; await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, ["character:" + actor, "season:" + communityId], ct);
        var (community, member) = await communities.RequireAsync(communityId, actor, ct);
        var row = id.HasValue ? await db.Definitions.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.Id == id, ct) : new DefinitionRow { CommunityId = communityId };
        ApiFault.Require(row != null, 404, "not_found", "Definition not found.");
        var type = id.HasValue ? row!.TypeId : body?.TypeId ?? "potion";
        var rewardItem = CraftingTypes.IsRewardItem(type);
        if (rewardItem)
        {
            SeasonAccess.Action(community, member, "other.edit");
            ApiFault.Require(body?.GroupId == null, 422, "reward_item_scope", "Reward items are private to the season.");
        }
        var groupId = id.HasValue ? row!.GroupId : body?.GroupId;
        await GroupRecipes.RequireAsync(db, communityId, actor, groupId, ct);
        if (!rewardItem && type != CraftingTypes.Tome && (row!.Private || body?.Private == true)) SeasonAccess.Owner(community, actor);
        if (body != null && id.HasValue && body.GroupId != row!.GroupId)
            SeasonAccess.Owner(community, actor);
        ApiFault.Require(body is not { Private: true, GroupId: not null }, 422, "recipe_scope", "Choose either private or group recipe access.");
        if (body != null && body.GroupId != groupId)
            await GroupRecipes.RequireAsync(db, communityId, actor, body.GroupId, ct);
        ApiFault.Require(row == null || !CraftingTypes.IsSupply(row.TypeId), 422, "invalid_type", "Use Gathering settings for supply packages.");
        if (type == CraftingTypes.Tome) SeasonAccess.Action(community, member, "tomes.edit");
        else if (!rewardItem) SeasonAccess.Action(community, member, CraftingTypes.RecipePermission(type));
        var scope = "character:" + actor; var replay = await commands.ReplayAsync(h, scope, body, ct); if (replay != null) return commands.Replay(replay);
        ApiFault.Require(id.HasValue || await db.Definitions.CountAsync(x => x.CommunityId == communityId, ct) < policy.Value.MaxDefinitionsPerCommunity, 409, "catalog_full", "Definition limit reached.");
        if (id.HasValue) CommandStore.Match(h, CommandStore.ETag("definition", row!.Id, row.Revision));
        ApiFault.Require(!row!.Retired, 409, "definition_retired", "Definition is retired.");
        DefinitionRevisionRow rev;
        if (body != null)
        {
            ApiFault.Require((rewardItem || CraftingTypes.IsRecipe(body.TypeId)) && body.TypeId == type
                && body.Potion != null && (rewardItem || body.Potion.CreationCost > 0),
                422, "invalid_request", "Choose an item type and a positive point cost for craftable items.");
            ApiFault.Require(rewardItem || !body.AppliesWhileCarried, 422, "invalid_item_effect", "Only reward items can apply effects while carried.");
            var nameError = AmorRP.Core.Items.PlainText.Error(body.Name, policy.Value.DefinitionNameTextElements);
            ApiFault.Require(!string.Equals(body.Name?.Trim(), "Character Reset Potion", StringComparison.OrdinalIgnoreCase),
                422, "reserved_item_name", "Character Reset Potion is a built-in shop product.");
            var descriptionError = AmorRP.Core.Items.PlainText.Error(body.Description, policy.Value.DefinitionDescriptionTextElements, multiline: true, required: false);
            ApiFault.Require(nameError == null && descriptionError == null, 422, "invalid_request", nameError != null ? "Item name: " + nameError : "Item description: " + descriptionError);
            var optionalMessage = CraftingTypes.IsGear(body.TypeId) || body.AppliesWhileCarried
                || (rewardItem || body.TypeId == CraftingTypes.Tome) && string.IsNullOrWhiteSpace(body.Potion!.UseMessage);
            var messageError = optionalMessage ? null : LiteralChatText.Error(body.Potion!.UseMessage, policy.Value.ChatMessageTextElements);
            ApiFault.Require(messageError == null, 422, "invalid_message", messageError ?? "Invalid potion message.");
            ApiFault.Require(body.MaxStackSize == null || (CraftingTypes.HasStackLimit(body.TypeId) && body.MaxStackSize is >= 1 and <= 9999),
                422, "invalid_stack_size", "Alchemy and Temp Armor stack sizes must be between 1 and 9,999.");
            var gear = CombatService.EncodeGear(body.TypeId, body.Gear);
            if (body.Gear != null) await Equipment.ValidateAsync(community, body.Gear, effects, ct);
            var previous = id.HasValue ? await db.DefinitionRevisions.SingleAsync(x => x.CommunityId == communityId
                && x.DefinitionId == row.Id && x.Revision == row.Revision, ct) : null;
            ApiFault.Require(body.StatPoints == 0 || body.StatPoints == previous?.StatPoints,
                422, "invalid_stat_effect", "Use a permanent upgrade effect for new stat grants.");
            var tome = body.TypeId == CraftingTypes.Tome;
            var lesson = await ResolveTomeLessonAsync(community, row.Id, body, tome, ct);
            ApiFault.Require(!CraftingTypes.IsGear(body.TypeId) || body.StatusEffect == null, 422,
                "invalid_gear_effect", "Only consumable recipes can apply a status effect.");
            var previousStackSize = CraftingTypes.HasStackLimit(body.TypeId) ? previous?.MaxStackSize : null;
            if (body.TypeId == CraftingTypes.TempArmor) previousStackSize ??= 1;
            var effect = await effects.FindAsync(communityId, body.StatusEffect, ct, allowDelivery: true);
            ApiFault.Require(body.AppliesWhileCarried || effect == null || effect.Supports(EffectUse.Consumable),
                422, "invalid_consumable_effect", "Choose a consumable effect.");
            var targeting = body.Potion!.Target;
            ApiFault.Require(targeting == null || targeting is "other" or "either" &&
                (CraftingTypes.Alchemy.Contains(body.TypeId) || rewardItem) && !body.AppliesWhileCarried && effect != null,
                422, "invalid_target", "Targeting requires an Alchemy or Other consumable with an effect.");
            ApiFault.Require(effect?.Modifier != StatusEffect.Resurrection || targeting == "other",
                422, "invalid_target", "Resurrection items must target another character.");
            ApiFault.Require(!rewardItem || effect != null, 422, "reward_effect_required", "Choose a status effect for this item.");
            ApiFault.Require(!body.AppliesWhileCarried || effect?.Supports(EffectUse.Carried) == true,
                422, "invalid_carried_effect", "Choose an ongoing modifier for an item that applies while carried.");
            await RequireCategoryAsync(communityId, body.CategoryId, body.TypeId, ct);
            if ((!id.HasValue || row.GroupId != body.GroupId) && body.GroupId is { } group)
                ApiFault.Require(await db.Definitions.CountAsync(x => x.CommunityId == communityId && x.GroupId == group && !x.Retired, ct) < community.GroupRecipeLimit,
                    409, "group_recipe_limit", "This group has reached its recipe limit.");
            row.GroupId = body.GroupId;
            row.Private = rewardItem || body.Private;
            row.TypeId = body.TypeId;
            if (id.HasValue) row.Revision++;
            rev = new() { CommunityId = communityId, DefinitionId = row.Id, Revision = row.Revision, Name = body.Name!.Trim(), CategoryId = body.CategoryId, Description = body.Description ?? "", Enabled = body.Enabled, CreationCost = rewardItem ? 1 : body.Potion!.CreationCost, UseTarget = targeting, UseMessage = optionalMessage ? "" : body.Potion!.UseMessage, StatusEffectJson = effect == null ? null : StatusEffectService.Encode(effect), AppliesWhileCarried = body.AppliesWhileCarried, GearJson = gear, StatPoints = body.StatPoints, MaxStackSize = body.MaxStackSize ?? previousStackSize, TomeSkillId = body.TomeSkillId, TomeSkillName = body.TomeSkillId == null ? null : lesson?.Name, TomeUnlockJson = lesson != null && body.TomeSkillId == null ? JsonSerializer.Serialize(lesson) : null };
            db.DefinitionRevisions.Add(rev); if (!id.HasValue) db.Definitions.Add(row);
            else await Equipment.ReviseAsync(db, community, rev, ct);
        }
        else
        {
            var previous = await db.DefinitionRevisions.SingleAsync(x => x.CommunityId == communityId && x.DefinitionId == row.Id && x.Revision == row.Revision, ct);
            row.Retired = true; row.Revision++;
            rev = new() { CommunityId = communityId, DefinitionId = row.Id, Revision = row.Revision, Name = previous.Name, CategoryId = previous.CategoryId, Description = previous.Description, Enabled = false, CreationCost = previous.CreationCost, UseTarget = previous.UseTarget, UseMessage = previous.UseMessage, StatusEffectJson = previous.StatusEffectJson, AppliesWhileCarried = previous.AppliesWhileCarried, GearJson = previous.GearJson, StatPoints = previous.StatPoints, MaxStackSize = previous.MaxStackSize, TomeSkillId = previous.TomeSkillId, TomeSkillName = previous.TomeSkillName, TomeUnlockJson = previous.TomeUnlockJson };
            db.DefinitionRevisions.Add(rev);
        }
        community.InventoryVersion++;
        var op = commands.New(h, scope, body, actor, communityId, id == null ? "definition.create" : body == null ? "definition.retire" : "definition.revise");
        op.Summary = row.GroupId != null ? $"{op.Kind}: group recipe, revision {rev.Revision}." : $"{op.Kind}: {rev.Name}, revision {rev.Revision}."; h.Response.Headers.ETag = CommandStore.ETag("definition", row.Id, row.Revision);
        var result = await commands.SaveAsync(h, op, new CommandResult<Definition>(op.Id, View(row, rev)), ct); await tx.CommitAsync(ct); return result;
    }
    private async Task<TomeLesson?> ResolveTomeLessonAsync(CommunityRow season, Guid selfId, DefinitionWrite body, bool tome, CancellationToken ct)
    {
        var count = (body.TomeSkillId.HasValue ? 1 : 0) + (body.TomeClassId.HasValue ? 1 : 0) + (body.TomeRecipeId.HasValue ? 1 : 0);
        ApiFault.Require(tome ? count == 1 && body.StatusEffect == null : count == 0,
            422, "invalid_tome_lesson", "Choose one skill, spell, private class or private recipe for the tome.");
        if (!tome) return null;
        if (body.TomeSkillId is { } skillId && CombatService.Library(season).Skills.FirstOrDefault(skill => skill.Id == skillId) is { } skill)
            return new(skill.Id, skill.Name);
        if (body.TomeClassId is { } classId && SeasonClassService.Classes(season).FirstOrDefault(c => c.Id == classId && c.Visibility == "private") is { } characterClass)
            return new(Guid.Empty, characterClass.Name, ClassId: classId);
        if (body.TomeRecipeId is { } recipeId && recipeId != selfId)
        {
            var name = await (from definition in db.Definitions
                join revision in db.DefinitionRevisions on new { definition.CommunityId, DefinitionId = definition.Id, definition.Revision }
                    equals new { revision.CommunityId, revision.DefinitionId, revision.Revision }
                where definition.CommunityId == season.Id && definition.Id == recipeId && definition.Private && !definition.Retired
                    && !CraftingTypes.RewardItems.Contains(definition.TypeId)
                select revision.Name).SingleOrDefaultAsync(ct);
            if (name != null) return new(Guid.Empty, name, RecipeId: recipeId);
        }
        throw new ApiFault(422, "invalid_tome_lesson", "The chosen lesson is unavailable in this season.");
    }

}

using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Seasons;

internal static class SeasonCarryOver
{
    public static async Task CopyAsync(AmorDbContext db, CommunityRow source, CommunityRow draft, bool copyInventory, CancellationToken ct)
    {
        // The caller holds the source season lock and has created the draft and its memberships in this transaction.
        // Catalog IDs are scoped to the season. Keeping them preserves links embedded in classes, effects, and recipes.
        var from = source.Id;
        var to = draft.Id;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO media_assets ("CommunityId", "Id", "Purpose", "Png", "ContentHash", "Width", "Height")
            SELECT {to}, "Id", "Purpose", "Png", "ContentHash", "Width", "Height" FROM media_assets WHERE "CommunityId" = {from};

            INSERT INTO groups ("CommunityId", "Id", "Name", "Description", "OwnerCharacterId", "JoinMode", "PasswordHash",
                "Deleted", "EnabledFeatures", "LogoAssetId", "LogoVersion", "CommissionPercent", "RequireClockIn",
                "Version", "TreasuryOwned", "TreasuryVersion", "BillingSettingsVersion")
            SELECT {to}, "Id", "Name", "Description", "OwnerCharacterId", "JoinMode", "PasswordHash",
                "Deleted", "EnabledFeatures", "LogoAssetId", "LogoVersion", "CommissionPercent", "RequireClockIn", 1, 0, 1, 1
            FROM groups WHERE "CommunityId" = {from};

            INSERT INTO group_memberships ("CommunityId", "GroupId", "CharacterId", "Capabilities", "CommissionPercent")
            SELECT {to}, m."GroupId", m."CharacterId", m."Capabilities", m."CommissionPercent"
            FROM group_memberships m JOIN groups g ON g."CommunityId" = m."CommunityId" AND g."Id" = m."GroupId"
            WHERE m."CommunityId" = {from} AND NOT g."Deleted";

            INSERT INTO categories ("CommunityId", "Id", "Name", "AllowedTypeIds", "Retired", "Version")
            SELECT {to}, "Id", "Name", "AllowedTypeIds", "Retired", "Version" FROM categories WHERE "CommunityId" = {from};

            INSERT INTO status_effect_revisions ("CommunityId", "Id", "Revision", "Retired", "EffectJson")
            SELECT {to}, "Id", "Revision", "Retired", "EffectJson" FROM status_effect_revisions WHERE "CommunityId" = {from};

            INSERT INTO item_definitions ("CommunityId", "Id", "Private", "GroupId", "TypeId", "Revision", "Retired")
            SELECT {to}, "Id", "Private", "GroupId", "TypeId", "Revision", "Retired" FROM item_definitions WHERE "CommunityId" = {from};

            INSERT INTO definition_revisions ("CommunityId", "DefinitionId", "Revision", "TypeDataVersion", "Name", "CategoryId",
                "Description", "Enabled", "CreationCost", "BonusPoints", "UseTarget", "UseMessage", "GearJson", "MaxStackSize", "StatPoints",
                "TomeUnlockJson", "TomeSkillId", "TomeSkillName", "StatusEffectJson", "AppliesWhileCarried")
            SELECT {to}, "DefinitionId", "Revision", "TypeDataVersion", "Name", "CategoryId",
                "Description", "Enabled", "CreationCost", "BonusPoints", "UseTarget", "UseMessage", "GearJson", "MaxStackSize", "StatPoints",
                "TomeUnlockJson", "TomeSkillId", "TomeSkillName", "StatusEffectJson", "AppliesWhileCarried"
            FROM definition_revisions WHERE "CommunityId" = {from};

            INSERT INTO shop_products ("CommunityId", "Id", "DefinitionId", "DefinitionRevision", "Price", "Buyer", "Stock", "BuyerLimit", "Listed", "Deleted", "Version")
            SELECT {to}, "Id", "DefinitionId", "DefinitionRevision", "Price", "Buyer", "Stock", "BuyerLimit", "Listed", false, 1
            FROM shop_products WHERE "CommunityId" = {from} AND NOT "Deleted";

            INSERT INTO discord_reward_policies ("CommunityId", "Enabled", "CoinsPerPost", "MinimumCharacters", "CooldownSeconds", "WeeklyLimit", "SeasonWeeklyBudget", "BalanceCeiling")
            SELECT {to}, "Enabled", "CoinsPerPost", "MinimumCharacters", "CooldownSeconds", "WeeklyLimit", "SeasonWeeklyBudget", "BalanceCeiling"
            FROM discord_reward_policies WHERE "CommunityId" = {from};
            """, ct);
        if (copyInventory) await CopyInventoryAsync(db, from, to, ct);
        CopySettings(source, draft);
    }

    private static Task CopyInventoryAsync(AmorDbContext db, Guid from, Guid to, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT INTO letters ("CommunityId", "Id", "AuthorCharacterId", "CategoryId", "TypeId", "Title", "Body", "Version", "FirstTradedAt")
        SELECT {to}, l."Id", l."AuthorCharacterId", l."CategoryId", l."TypeId", l."Title", l."Body", l."Version", l."FirstTradedAt"
        FROM letters l JOIN holdings h ON h."CommunityId" = l."CommunityId" AND h."LetterId" = l."Id"
        WHERE l."CommunityId" = {from} AND h."Quantity" > 0;

        INSERT INTO holdings ("CommunityId", "Id", "CharacterId", "TypeId", "Name", "CategoryId", "Quantity", "Reserved",
            "Version", "DefinitionId", "DefinitionRevision", "LetterId", "ArmorPoints")
        SELECT {to}, "Id", "CharacterId", "TypeId", "Name", "CategoryId", "Quantity", 0,
            1, "DefinitionId", "DefinitionRevision", "LetterId", "ArmorPoints" FROM holdings WHERE "CommunityId" = {from} AND "Quantity" > 0;

        INSERT INTO group_stock ("CommunityId", "GroupId", "Id", "DefinitionId", "Revision", "Quantity", "Version")
        SELECT {to}, s."GroupId", s."Id", s."DefinitionId", s."Revision", s."Quantity", 1
        FROM group_stock s JOIN groups g ON g."CommunityId" = s."CommunityId" AND g."Id" = s."GroupId"
        WHERE s."CommunityId" = {from} AND NOT g."Deleted";
        """, ct);

    private static void CopySettings(CommunityRow source, CommunityRow draft)
    {
        draft.Description = source.Description;
        draft.DiscordInviteUrl = source.DiscordInviteUrl;
        draft.LogoAssetId = source.LogoAssetId;
        draft.CurrencyName = source.CurrencyName;
        draft.CurrencySymbol = source.CurrencySymbol;
        draft.CurrencyIconAssetId = source.CurrencyIconAssetId;
        draft.WorldGuideJson = source.WorldGuideJson;
        draft.WorldImageAssetId = source.WorldImageAssetId;
        draft.TerrainLibraryJson = source.TerrainLibraryJson;
        draft.EnemyLibraryJson = source.EnemyLibraryJson;
        draft.EditorFoldersJson = source.EditorFoldersJson;
        draft.ClassSlots = source.ClassSlots;
        draft.ClassCatalog = source.ClassCatalog;
        draft.SkillCatalog = source.SkillCatalog;
        draft.GroupRecipeLimit = source.GroupRecipeLimit;
        draft.BaseMovement = source.BaseMovement;
        draft.StatPointAllowance = source.StatPointAllowance;
        draft.BlacksmithingPoints = source.BlacksmithingPoints;
        draft.DeathPolicyJson = source.DeathPolicyJson;
        draft.DownedEffectJson = source.DownedEffectJson;
        draft.OwnershipEffectJson = source.OwnershipEffectJson;
        draft.ResetPotionName = source.ResetPotionName;
        draft.ResetPotionDescription = source.ResetPotionDescription;
        draft.ResetPotionHidden = source.ResetPotionHidden;
        draft.ResetPotionLimit = source.ResetPotionLimit;
        draft.ClassResetPrice = source.ClassResetPrice;
        draft.PermitEnabled = source.PermitEnabled;
        draft.PermitPrice = source.PermitPrice;
        draft.AllowDebt = source.AllowDebt;
        draft.BillingTaxPercent = source.BillingTaxPercent;
        draft.GatheringVersion = source.GatheringVersion;
        draft.HuntingVersion = source.HuntingVersion;
        draft.HuntingPolicyJson = source.HuntingPolicyJson;
        draft.CurrentLetters = draft.NextLetters = source.NextLetters;
        draft.CurrentPotionPoints = draft.NextPotionPoints = source.NextPotionPoints;
        draft.CurrentGatheringPoints = draft.NextGatheringPoints = source.NextGatheringPoints;
        draft.CurrentCookingPoints = draft.NextCookingPoints = source.NextCookingPoints;
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Inventory;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Gathering;

public sealed partial class GatheringService
{
    private static HuntingPolicy? HuntingPolicyOf(CommunityRow season) =>
        season.HuntingPolicyJson is { } json ? JsonSerializer.Deserialize<HuntingPolicy>(json) : null;

    private async Task<int> RiskAsync(Guid season, Guid actor, HuntingPolicy policy, CancellationToken ct) =>
        Math.Clamp(policy.Risk + await effects.ModifierAsync(season, actor, "hunting-risk", ct), 0, 100);

    private async Task<HuntingSettings> ViewHuntingAsync(CommunityRow season, MembershipRow actor, CancellationToken ct)
    {
        var rules = HuntingPolicyOf(season);
        return new(season.HuntingVersion, season.OwnerCharacterId == actor.CharacterId ? rules : null,
            rules == null ? null : await RiskAsync(season.Id, actor.CharacterId, rules, ct), rules?.Cost);
    }

    public async Task<IResult> ReadHuntingAsync(HttpContext h, Guid seasonId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(seasonId, actor, ct);
        SeasonAccess.Action(season, member, CraftingTypes.GatherPermission);
        return Results.Json(await ViewHuntingAsync(season, member, ct));
    }

    public Task<IResult> WriteHuntingAsync(HttpContext h, Guid seasonId, HuntingSettingsEdit body, CancellationToken ct) =>
        RunAsync(h, seasonId, body, "hunting.policy", async (season, member, op) =>
        {
            SeasonAccess.Owner(season, member.CharacterId);
            RequireHuntingVersion(season, body.ExpectedVersion);
            var rules = body.Policy;
            ApiFault.Require(rules != null && rules.Risk is >= 0 and <= 100 && rules.Cost > 0
                && rules.Cost <= limits.Value.MaxWeeklyPotionPoints && rules.FailureDamage is >= 0 and <= 999
                && rules.FailureEffects is { Length: <= 5 } && rules.FailureEffects.All(effect => effect != null)
                && rules.FailureEffects.Select(effect => effect.Id).Distinct().Count() == rules.FailureEffects.Length
                && rules.Rewards is { Length: > 0 and <= 50 }
                && rules.Rewards.All(reward => reward != null && reward.Quantity > 0
                    && reward.Quantity <= limits.Value.MaxCreationQuantity && reward.Weight is >= 1 and <= 10000),
                422, "invalid_hunt_policy", "Choose a risk of 0–100, a positive point cost, and at least one weighted reward.");
            foreach (var status in rules!.FailureEffects) await InjuryEffectAsync(seasonId, status, ct);
            var ids = rules.Rewards.Select(reward => reward.DefinitionId).Distinct().ToArray();
            var itemCount = await db.Definitions.CountAsync(item => item.CommunityId == seasonId && !item.Retired && ids.Contains(item.Id), ct);
            ApiFault.Require(itemCount == ids.Length, 422, "invalid_hunt_reward", "Choose saved, active items from this season.");
            season.HuntingPolicyJson = JsonSerializer.Serialize(rules);
            season.HuntingVersion++;
            op.Summary = "Updated Gathering and Hunting rules.";
            return await ViewHuntingAsync(season, member, ct);
        }, ct);

    public Task<IResult> HuntAsync(HttpContext h, Guid seasonId, HuntStart body, CancellationToken ct) =>
        RunAsync(h, seasonId, body, "hunting.run", async (season, member, op) =>
        {
            SeasonAccess.Action(season, member, CraftingTypes.GatherPermission);
            RequireHuntingVersion(season, body.ExpectedVersion);
            var rules = HuntingPolicyOf(season);
            ApiFault.Require(rules != null, 409, "hunt_unavailable", "The season has no hunt configured.");
            var ids = rules!.Rewards.Select(reward => reward.DefinitionId).Distinct().ToArray();
            var definitions = await db.Definitions.Where(item => item.CommunityId == seasonId && !item.Retired && ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, ct);
            var pool = rules.Rewards.Where(reward => definitions.ContainsKey(reward.DefinitionId)).ToArray();
            ApiFault.Require(pool.Length > 0, 409, "hunt_unavailable", "No hunt rewards are currently available.");
            var injuries = new List<StatusEffect>();
            foreach (var status in rules.FailureEffects) injuries.Add(await InjuryEffectAsync(seasonId, status, ct));

            var quota = await inventory.SpendAsync(season, member, QuotaKind, rules.Cost, ct);
            var success = RandomNumberGenerator.GetInt32(100) >= await RiskAsync(seasonId, member.CharacterId, rules, ct);
            op.SubjectCharacterId = member.CharacterId;
            if (success)
            {
                var draw = RandomNumberGenerator.GetInt32(pool.Sum(reward => reward.Weight));
                var index = 0;
                while (draw >= pool[index].Weight)
                    draw -= pool[index++].Weight;
                var selected = pool[index];
                var definition = definitions[selected.DefinitionId];
                var revision = await db.DefinitionRevisions.SingleAsync(row => row.CommunityId == seasonId
                    && row.DefinitionId == definition.Id && row.Revision == definition.Revision, ct);
                var holding = await delivery.AddAsync(seasonId, member.CharacterId, definition, revision, selected.Quantity, ct);
                season.InventoryVersion++;
                op.Summary = $"Hunt succeeded. Found {selected.Quantity} × {revision.Name}.";
                return new HuntOutcome(true, InventoryService.View(holding), quota, 0, []);
            }

            var hp = await combat.HuntInjuryAsync(season, member, rules.FailureDamage, ct);
            var applied = new List<string>();
            foreach (var injury in injuries)
                if ((await effects.ApplyAsync(seasonId, member.CharacterId, injury, ct)).Applied) applied.Add(injury.Name);
            op.Summary = hp == 0 ? "Hunt failed." : $"Hunt failed. Lost {hp} HP.";
            return new HuntOutcome(false, null, quota, hp, applied.ToArray());
        }, ct);

    private static void RequireHuntingVersion(CommunityRow season, int expected) =>
        ApiFault.Require(season.HuntingVersion == expected, 409, "hunting_policy_changed", "Review the updated hunt settings.");

    private async Task<StatusEffect> InjuryEffectAsync(Guid season, StatusEffectReference reference, CancellationToken ct)
    {
        var effect = await effects.FindAsync(season, reference, ct);
        ApiFault.Require(effect is { DurationSeconds: > 0 }, 422, "invalid_hunt_injury", "Choose a timed status effect for hunt injuries.");
        return effect!;
    }
}

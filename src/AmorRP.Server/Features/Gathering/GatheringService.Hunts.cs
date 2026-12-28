using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Currency;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Gathering;

public sealed partial class GatheringService
{
    private sealed record SavedSingleStageHunt(int Risk, int Cost, int FailureDamage,
        StatusEffectReference[] FailureEffects, HuntingReward[] Rewards);

    private static HuntingPolicy? HuntingPolicyOf(CommunityRow season)
    {
        if (season.HuntingPolicyJson is not { } json) return null;
        if (JsonSerializer.Deserialize<HuntingPolicy>(json) is { Stages: not null } current) return current;

        // Preserve weights, costs and the injury from stored single-stage settings.
        var saved = JsonSerializer.Deserialize<SavedSingleStageHunt>(json)!;
        HuntingInjury[] injuries = saved.FailureDamage > 0 || saved.FailureEffects.Length > 0
            ? [new(saved.FailureDamage, saved.FailureEffects, 1)] : [];
        return new([new("Risk 1", saved.Cost, saved.Risk, saved.Rewards, injuries)]);
    }

    private static int InjuryChance(HuntingStage stage, int modifier) =>
        stage.Injuries.Length == 0 ? 0 : Math.Clamp(stage.InjuryChance + modifier, 0, 100);

    private async Task<HuntingSettings> ViewHuntingAsync(CommunityRow season, MembershipRow actor, CancellationToken ct)
    {
        var rules = HuntingPolicyOf(season);
        var routes = new List<HuntingRoute>();
        if (rules != null)
        {
            var modifier = await effects.ModifierAsync(season.Id, actor.CharacterId, "hunting-risk", ct);
            var uninjured = 1m;
            foreach (var stage in rules.Stages)
            {
                uninjured *= 1 - InjuryChance(stage, modifier) / 100m;
                routes.Add(new(routes.Count + 1, stage.Name, stage.Cost, (1 - uninjured) * 100));
            }
        }
        return new(season.HuntingVersion, season.OwnerCharacterId == actor.CharacterId ? rules : null, routes.ToArray());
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
            ApiFault.Require(rules?.Stages is { Length: >= 1 and <= HuntingPolicy.MaximumStages }
                && rules.Stages.All(ValidHuntingStage), 422, "invalid_hunt_policy",
                "Each stage needs a name, a positive point cost, and a weighted reward pool. Set up injuries for stages that can cause injury.");
            foreach (var reference in rules!.Stages.SelectMany(stage => stage.Injuries).SelectMany(injury => injury.Effects).Distinct())
                await InjuryEffectAsync(seasonId, reference, ct);
            var ids = RewardDefinitionIds(rules.Stages);
            var itemCount = await db.Definitions.CountAsync(item => item.CommunityId == seasonId && !item.Retired
                && ids.Contains(item.Id) && item.TypeId != CraftingTypes.AlchemySupplies && item.TypeId != CraftingTypes.CookingSupplies, ct);
            ApiFault.Require(itemCount == ids.Length, 422, "invalid_hunt_reward", "Choose saved, active items from this season.");
            season.HuntingPolicyJson = JsonSerializer.Serialize(rules with
            {
                Stages = rules.Stages.Select(stage => stage with { Name = stage.Name.Trim() }).ToArray()
            });
            season.HuntingVersion++;
            op.Summary = "Updated hunting routes.";
            return await ViewHuntingAsync(season, member, ct);
        }, ct);

    private bool ValidHuntingStage(HuntingStage stage) =>
        stage != null && PlainText.Error(stage.Name, HuntingPolicy.MaximumNameLength) == null
        && stage.Cost > 0 && stage.Cost <= limits.Value.MaxWeeklyPotionPoints && stage.InjuryChance is >= 0 and <= 100
        && stage.Rewards is { Length: >= 1 and <= HuntingPolicy.MaximumRewards }
        && stage.Rewards.All(reward => reward != null && reward.Weight is >= 1 and <= HuntingPolicy.MaximumWeight
            && (reward.DefinitionId == Guid.Empty ? reward.CurrencyAmount > 0 : reward.CurrencyAmount == 0))
        && stage.Injuries is { Length: <= HuntingPolicy.MaximumInjuries }
        && (stage.InjuryChance == 0 || stage.Injuries.Length > 0)
        && stage.Injuries.All(injury => injury != null && injury.HpLoss is >= 0 and <= 999
            && injury.Weight is >= 1 and <= HuntingPolicy.MaximumWeight
            && injury.Effects is { Length: <= HuntingPolicy.MaximumInjuryEffects }
            && (injury.HpLoss > 0 || injury.Effects.Length > 0)
            && injury.Effects.All(effect => effect != null)
            && injury.Effects.Select(effect => effect.Id).Distinct().Count() == injury.Effects.Length);

    public Task<IResult> HuntAsync(HttpContext h, Guid seasonId, HuntStart body, CancellationToken ct) =>
        RunAsync(h, seasonId, body, "hunting.run", async (season, member, op) =>
        {
            SeasonAccess.Action(season, member, CraftingTypes.GatherPermission);
            RequireHuntingVersion(season, body.ExpectedVersion);
            var rules = HuntingPolicyOf(season);
            ApiFault.Require(rules != null, 409, "hunt_unavailable", "The season has no hunt configured.");
            ApiFault.Require(body.StageCount >= 1 && body.StageCount <= rules!.Stages.Length, 422,
                "invalid_hunting_route", "Choose an available hunting route.");
            var stages = rules!.Stages[..body.StageCount];
            var ids = RewardDefinitionIds(stages);
            var definitions = await db.Definitions.Where(item => item.CommunityId == seasonId && !item.Retired && ids.Contains(item.Id)
                && item.TypeId != CraftingTypes.AlchemySupplies && item.TypeId != CraftingTypes.CookingSupplies).ToDictionaryAsync(item => item.Id, ct);
            var pools = stages.Select(stage => stage.Rewards.Where(reward => reward.CurrencyAmount > 0
                || definitions.ContainsKey(reward.DefinitionId)).ToArray()).ToArray();
            ApiFault.Require(pools.All(pool => pool.Length > 0), 409, "hunt_unavailable", "A reward pool on this route is empty.");
            var modifier = await effects.ModifierAsync(season.Id, member.CharacterId, "hunting-risk", ct);
            var quota = await inventory.SpendAsync(season, member, QuotaKind, stages[^1].Cost, ct);
            var rewards = new List<HuntRewardReceived>(stages.Length);
            var applied = new List<string>();
            var hp = 0;
            int? injuredAt = null;
            for (var index = 0; index < stages.Length; index++)
            {
                // The second delivery's stack and capacity checks must see the first,
                // while both awards and the point spend remain in the same transaction.
                if (index > 0) await db.SaveChangesAsync(ct);
                var selected = PickWeighted(pools[index], reward => reward.Weight);
                if (selected.CurrencyAmount > 0) rewards.Add(new(Guid.Empty, season.CurrencyName, selected.CurrencyAmount));
                else
                {
                    var definition = definitions[selected.DefinitionId];
                    var revision = await db.DefinitionRevisions.SingleAsync(row => row.CommunityId == seasonId
                        && row.DefinitionId == definition.Id && row.Revision == definition.Revision, ct);
                    await delivery.AddAsync(seasonId, member.CharacterId, definition, revision, 1, ct);
                    rewards.Add(new(definition.Id, revision.Name));
                }

                var stage = stages[index];
                if (RandomNumberGenerator.GetInt32(100) >= InjuryChance(stage, modifier)) continue;
                var injury = PickWeighted(stage.Injuries, entry => entry.Weight);
                injuredAt = index + 1;
                hp = await combat.HuntInjuryAsync(season, member, injury.HpLoss, ct);
                foreach (var reference in injury.Effects)
                {
                    var injuryEffect = await InjuryEffectAsync(seasonId, reference, ct);
                    if ((await effects.ApplyAsync(seasonId, member.CharacterId, injuryEffect, ct)).Applied) applied.Add(injuryEffect.Name);
                }
                break;
            }

            if (rewards.Any(reward => reward.DefinitionId != Guid.Empty)) season.InventoryVersion++;
            op.SubjectCharacterId = member.CharacterId;
            var currency = rewards.Sum(reward => (long)reward.CurrencyAmount);
            if (currency > 0)
            {
                op.Delta = currency;
                op.BeforeBalance = member.Owned;
                CurrencyAccounts.Apply(member, currency);
                await settlement.CollectAsync(member, "hunting.run", op.Id, ct);
                op.AfterBalance = member.Owned;
            }
            var summary = $"Found {string.Join(", ", rewards.Select(reward => reward.CurrencyAmount > 0
                ? $"{reward.CurrencyAmount} {reward.Name}" : reward.Name))}";
            if (injuredAt is { } stageNumber) summary += $" and was injured at stage {stageNumber}";
            if (hp > 0) summary += $" (lost {hp} HP)";
            op.Summary = summary + ".";
            return new HuntOutcome(rewards.ToArray(), quota, hp, applied.ToArray(), injuredAt);
        }, ct);

    private static Guid[] RewardDefinitionIds(HuntingStage[] stages) =>
        stages.SelectMany(stage => stage.Rewards).Where(reward => reward.DefinitionId != Guid.Empty)
            .Select(reward => reward.DefinitionId).Distinct().ToArray();

    private static T PickWeighted<T>(T[] pool, Func<T, int> weight)
    {
        var draw = RandomNumberGenerator.GetInt32(pool.Sum(weight));
        var index = 0;
        while (draw >= weight(pool[index])) draw -= weight(pool[index++]);
        return pool[index];
    }

    private static void RequireHuntingVersion(CommunityRow season, int expected) =>
        ApiFault.Require(season.HuntingVersion == expected, 409, "hunting_policy_changed", "Review the updated hunt settings.");

    private async Task<StatusEffect> InjuryEffectAsync(Guid season, StatusEffectReference reference, CancellationToken ct)
    {
        var effect = await effects.FindAsync(season, reference, ct);
        ApiFault.Require(effect?.Supports(EffectUse.HuntingInjury) == true, 422, "invalid_hunt_injury", "Choose a timed status effect for hunt injuries.");
        return effect!;
    }
}

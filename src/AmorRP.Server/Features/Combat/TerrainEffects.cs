using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService
{
    internal async Task ValidateTerrain(Guid season, TerrainTile[] tiles, CancellationToken ct)
    {
        var checkedLinks = new HashSet<(StatusEffectReference, bool)>();
        foreach (var tile in tiles)
        {
            var passive = tile.Always ?? [];
            var start = tile.TurnStart ?? [];
            var manual = tile.Manual ?? [];
            ApiFault.Require(tile.Mode is "normal" or "automatic" or "trap" &&
                (tile.Mode == "automatic") == (passive.Length + start.Length > 0) &&
                (tile.Mode == "trap") == (manual.Length > 0 || tile.Damage != null) &&
                (tile.Mode == "trap" || !tile.Hidden) && (tile.Damage == null || tile.Damage.IsValid)
                && (tile != tiles[0] || tile.Mode == "normal"), 422, "invalid_tile", "Check terrain triggers and dice.");
            foreach (var list in new[] { passive, start, manual })
            {
                ApiFault.Require(list.Length <= 12 && list.All(x => x != null) && list.DistinctBy(x => x.Id).Count() == list.Length,
                    422, "invalid_effects", "Choose up to 12 distinct terrain effects per trigger.");
                foreach (var link in list)
                {
                    var continuous = list == passive;
                    if (!checkedLinks.Add((link, continuous))) continue;
                    var effect = await effects.FindAsync(season, link, ct);
                    ApiFault.Require(effect != null && TerrainTile.Allowed(effect, continuous) &&
                        (effect.Modifier != "recover" || effect.Resource is ProgressionRules.Health or ProgressionRules.AbilityPoints),
                        422, "invalid_effect", "Choose a compatible terrain effect.");
                }
            }
        }
    }

    internal async Task<string> TerrainImpact(CommunityRow season, PlaySessionRow room, PlaySessionFigurine pawn,
        int damage, StatusEffectReference[] links, DateTimeOffset now, CancellationToken ct)
    {
        var character = pawn.OwnerId;
        var member = character.HasValue ? await seasons.TargetAsync(season.Id, character.Value, true, ct) : null;
        var sheet = member == null ? null : await SheetAsync(season.Id, member.CharacterId, false, ct);
        var enemy = sheet == null ? new SessionEnemy(room, pawn, now) : null;
        int Hp() => sheet?.HitPoints ?? enemy!.Stats.HitPoints;
        var before = Hp();
        if (before <= 0 || sheet?.DeadUntil != null) return "Already downed.";
        var messages = new List<string>();
        var absorbed = 0;
        if (damage > 0)
        {
            var armor = enemy != null ? enemy.Damage(damage) :
                (await ApplyDamageAsync(season, member!, sheet!, damage, ct)).Armor;
            absorbed = armor?.Absorbed ?? 0;
        }
        foreach (var link in links)
        {
            if (Hp() <= 0) break;
            var effect = (await effects.FindAsync(season.Id, link, ct))!;
            if (effect.Modifier == "dot" && room.Encounter == null)
            {
                messages.Add($"{effect.Name} requires combat");
                continue;
            }
            if (enemy != null && effect.Modifier == "recover")
            {
                if (effect.Resource == ProgressionRules.Health)
                    enemy.AdjustHealth(effect.RestoreFull ? enemy.Stats.MaxHitPoints : effect.Amount);
                else { messages.Add("Enemies have no AP"); continue; }
                messages.Add(effect.Name);
                continue;
            }
            var outcome = enemy != null ? enemy.Apply(effect) : await effects.ApplyAsync(season.Id, character!.Value, effect, ct);
            messages.Add(outcome.Message ?? (outcome.Applied ? effect.Name : $"{effect.Name} not applied"));
        }
        enemy?.Save();
        if (absorbed > 0) messages.Add($"{absorbed} Armor HP lost");
        if (before != Hp()) messages.Add($"HP {before} → {Hp()}");
        return string.Join(" · ", messages);
    }
}

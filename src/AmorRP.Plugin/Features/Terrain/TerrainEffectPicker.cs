using AmorRP.Contracts.Inventory;

namespace AmorRP.Plugin.Features.Terrain;

internal static class TerrainEffectPicker
{
    public static bool CanAdd(StatusEffect candidate, EffectUse trigger, StatusEffectReference[] assigned) =>
        trigger is EffectUse.TerrainAlways or EffectUse.TerrainTurnStart or EffectUse.TerrainTrap &&
        candidate.Supports(trigger) && assigned.All(link => link.Id != candidate.Id);
}

using AmorRP.Contracts.Inventory;
using Xunit;

namespace AmorRP.Contracts.Tests;

public class EffectCompatibilityTests
{
    private static StatusEffect Sample(string modifier) =>
        new(Guid.NewGuid(), 1, "Sample", 60, modifier, 0, null, null);

    [Fact]
    public void Every_kind_has_a_unique_editor_entry_and_unknown_ids_fail_closed()
    {
        var choices = EffectCompatibility.Choices;
        Assert.Equal(Enum.GetValues<EffectKind>().Length, choices.Count);
        Assert.Equal(choices.Count, choices.DistinctBy(x => x.Modifier).Count());
        foreach (var use in Enum.GetValues<EffectUse>())
            Assert.False(Sample("future").Supports(use));
    }

    [Theory]
    [InlineData(EffectUse.TerrainAlways, "display ac attack check stat")]
    [InlineData(EffectUse.TerrainTurnStart, "ac attack check stat recover stun damage dot")]
    [InlineData(EffectUse.TerrainTrap, "display ac attack check stat recover stun damage dot")]
    [InlineData(EffectUse.Equipment, "display ac attack check stat hunting-risk")]
    [InlineData(EffectUse.AuraBearer, "display ac attack check stat hunting-risk")]
    [InlineData(EffectUse.Carried, "ac attack check stat hunting-risk")]
    [InlineData(EffectUse.WeaponHit, "display ac attack check stat dispel hunting-risk armor-hp stun damage dot")]
    [InlineData(EffectUse.OnKill, "display ac attack check stat dispel recover hunting-risk armor-hp stun damage")]
    [InlineData(EffectUse.Skill, "display ac attack check stat dispel recover hunting-risk armor-hp on-kill stun resurrection damage dot")]
    [InlineData(EffectUse.Consumable, "display ac attack check stat dispel upgrade recover hunting-risk armor-hp on-kill stun resurrection damage dot")]
    [InlineData(EffectUse.HuntingInjury, "display ac attack check stat hunting-risk armor-hp on-kill stun")]
    [InlineData(EffectUse.DispelTarget, "display ac attack check stat hunting-risk armor-hp on-kill stun dot")]
    [InlineData(EffectUse.Proximity, "ac attack check stat hunting-risk")]
    public void Allowed_modifiers_for_direct_effects(EffectUse use, string ids)
    {
        var allowed = EffectCompatibility.Choices.Select(x => x.Modifier)
            .Where(id => (Sample(id) with { Resource = id == "recover" ? "hp" : null }).Supports(use));
        Assert.Equal(ids.Split(' ').Order(), allowed.Order());
    }

    [Fact]
    public void Terrain_respects_duration_proximity_and_recovery_resource()
    {
        var untimed = Sample("display") with { DurationSeconds = 0 };
        Assert.False(untimed.Supports(EffectUse.TerrainAlways));
        var aura = Sample("ac") with { Proximity = new("aura", Guid.NewGuid(), null, 1, 1) };
        Assert.False(aura.Supports(EffectUse.TerrainAlways));
        foreach (var use in new[] { EffectUse.TerrainTurnStart, EffectUse.TerrainTrap })
        {
            Assert.False(aura.Supports(use));
            Assert.False((Sample("recover") with { Resource = "other" }).Supports(use));
            Assert.True((Sample("recover") with { Resource = "ap" }).Supports(use));
        }
    }
}

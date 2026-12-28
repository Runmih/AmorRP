using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Features.Seasons;
using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Features.Terrain;
using Xunit;

namespace AmorRP.Plugin.Tests;

public class TerrainEffectPickerTests
{
    [Fact]
    public void Moodle_only_is_selectable_once_for_occupancy()
    {
        var wet = new StatusEffect(Guid.NewGuid(), 2, "Wet", 60, "display", 0, null,
            new("Wet", "", 200002, 60, true));
        Assert.True(TerrainEffectPicker.CanAdd(wet, EffectUse.TerrainAlways, []));
        Assert.False(TerrainEffectPicker.CanAdd(wet, EffectUse.TerrainAlways, [new(wet.Id, 1)]));
        Assert.False(TerrainEffectPicker.CanAdd(wet, EffectUse.TerrainTurnStart, []));
        Assert.False(TerrainEffectPicker.CanAdd(wet, EffectUse.TerrainTrap, []));
    }

    [Fact]
    public void Library_keys_resolve_only_for_the_current_source_and_trigger()
    {
        var wet = new StatusEffect(Guid.NewGuid(), 3, "Wet", 60, "display", 0, null,
            new("Wet", "", 200002, 60, true));
        var effects = new[] { wet };
        CreatorLinkOptions Options(EffectUse use) => new("effects",
            effects.Where(e => TerrainEffectPicker.CanAdd(e, use, [])).Select(e => e.Id));
        var key = EditorFolders.CreatorKey("effects", wet.Id);
        var always = Options(EffectUse.TerrainAlways);
        Assert.True(always.Contains(key));
        Assert.True(always.TryResolve(key, out var selected));
        Assert.Equal(wet.Id, selected);
        Assert.False(always.TryResolve(EditorFolders.CreatorKey("abilities", wet.Id), out _));
        Assert.False(Options(EffectUse.TerrainTurnStart).TryResolve(key, out _));
        Assert.False(Options(EffectUse.TerrainTrap).TryResolve(key, out _));
    }
}

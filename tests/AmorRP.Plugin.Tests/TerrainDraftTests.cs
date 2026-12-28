using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Features.Terrain;
using Xunit;

namespace AmorRP.Plugin.Tests;

public class TerrainDraftTests
{
    [Fact]
    public void Terrain_picker_matches_every_registered_effect_and_rejects_duplicate_revisions()
    {
        foreach (var choice in EffectCompatibility.Choices)
        foreach (var trigger in new[] { EffectUse.TerrainAlways, EffectUse.TerrainTurnStart, EffectUse.TerrainTrap })
        {
            var effect = new StatusEffect(Guid.NewGuid(), 2, "Sample", 60, choice.Modifier, 0, null, null,
                Resource: choice.Modifier == "recover" ? "hp" : null);
            Assert.Equal(effect.Supports(trigger), TerrainEffectPicker.CanAdd(effect, trigger, []));
            Assert.False(TerrainEffectPicker.CanAdd(effect, trigger, [new(effect.Id, 1)]));
        }
    }

    [Fact]
    public void Creator_preserves_folder_and_draft_when_switching_entries()
    {
        var draft = new TerrainDraft();
        var source = TerrainLibrary.Default;
        draft.Adopt(source);
        var folder = Guid.NewGuid();
        Assert.False(draft.Select(TerrainTile.FolderKey(0)));
        Assert.True(draft.Add(folder));
        Assert.False(draft.Add(null));
        var created = draft.SelectedId;
        draft.Update(draft.Current with { Name = "Swamp" });
        Assert.True(draft.Select(TerrainTile.FolderKey(1)));
        Assert.Equal(source.Tiles[1], draft.Current);
        Assert.True(draft.Select(created));
        Assert.Equal("Swamp", draft.Current.Name);
        Assert.Equal((created, "Swamp", false), draft.Entries().Last());
        var saved = draft.Snapshot();
        Assert.Equal(folder, saved.NewFolder);
        Assert.Equal(source.Tiles.Length + 1, saved.Tiles.Length);
        draft.Adopt(saved with { Version = 1, NewFolder = null });
        Assert.True(draft.CanAdd);
        Assert.Equal((created, "Swamp", true), draft.Entries().Last());
    }

    [Fact]
    public void Shared_library_effect_keeps_its_revision_and_isolated_save_snapshot()
    {
        var draft = new TerrainDraft();
        var source = TerrainLibrary.Default;
        draft.Adopt(source);
        var wet = new StatusEffect(Guid.NewGuid(), 3, "Wet", 60, "display", 0, null, new("Wet", "", 200002, 60, true));
        Assert.True(TerrainEffectPicker.CanAdd(wet, EffectUse.TerrainAlways, []));
        draft.Update(draft.Current with { Mode = "automatic", Always = [wet.Reference()] });
        Assert.True(draft.CanSave);
        Assert.Equal(draft.Current.Name, Assert.Single(draft.UsesOf(wet.Id)));
        Assert.Null(source.Tiles[1].Always);
        var snapshot = draft.Snapshot();
        Assert.Equal(wet.Reference(), Assert.Single(snapshot.Tiles[1].Always!));
        snapshot.Tiles[1].Always![0] = new(wet.Id, 99);
        Assert.Equal(3, Assert.Single(draft.Current.Always!).Revision);
        draft.Update(draft.Current with { Mode = "trap", Hidden = true });
        Assert.Empty(draft.UsesOf(wet.Id));
        Assert.False(draft.CanSave);
        draft.Update(draft.Current with { Damage = new(1, 6, 0) });
        Assert.True(draft.CanSave);
        draft.Update(draft.Current with { Mode = "normal" });
        Assert.Equal(source.Tiles[1], draft.Current);
    }

    [Fact]
    public void Reload_clamps_selection_and_season_change_clears_it()
    {
        var draft = new TerrainDraft();
        draft.Adopt(TerrainLibrary.Default);
        Assert.True(draft.Add(null));
        draft.Clear(keepSelection: true);
        draft.Adopt(TerrainLibrary.Default);
        Assert.Equal(TerrainLibrary.Default.Tiles.Length - 1, draft.Index);
        draft.Clear();
        Assert.False(draft.Loaded);
        Assert.False(draft.CanAdd);
        Assert.False(draft.CanSave);
        Assert.Empty(draft.Entries());
        Assert.Equal(1, draft.Index);
    }
}

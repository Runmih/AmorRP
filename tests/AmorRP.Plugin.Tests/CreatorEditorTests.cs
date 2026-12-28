using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Features.Effects;
using AmorRP.Plugin.Features.Enemies;
using AmorRP.Plugin.Features.Seasons;
using AmorRP.Plugin.Features.Skills;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class CreatorEditorTests
{
    private static StatusEffect Effect(string name) =>
        new(Guid.NewGuid(), 1, name, 60, "display", 0, null, new(name, "", 200001, 60, false));

    [Fact]
    public void Switching_effects_preserves_edits_but_only_saved_revisions_reach_the_shared_picker()
    {
        var library = new EffectLibrary();
        var wet = Effect("Wet");
        var cold = Effect("Cold");
        library.Refresh([wet, cold]);
        library.Open(wet.Id);
        var edited = wet with { Name = "Soaked" };
        library.Edit(edited, wet);
        library.Open(cold.Id);
        Assert.Equal(cold, library.Current);
        Assert.Contains(wet, library.Saved);
        Assert.DoesNotContain(edited, library.Saved);
        library.Open(wet.Id);
        Assert.Equal(edited, library.Current);
        var published = edited with { Revision = 2 };
        library.Accept(published);
        Assert.Equal(published, library.Current);
        Assert.DoesNotContain(wet, library.Saved);
        library.Delete(wet.Id);
        Assert.Null(library.Current);
        Assert.Equal(cold, Assert.Single(library.Saved));
        library.Reset();
        Assert.Empty(library.Saved);
    }

    [Fact]
    public void Refresh_keeps_a_stale_revision_until_the_user_reloads_it()
    {
        var library = new EffectLibrary();
        var original = Effect("Wet");
        library.Refresh([original]);
        library.Open(original.Id);
        var local = original with { Name = "Local" };
        library.Edit(local, original);
        var newer = original with { Revision = 2, Name = "Remote" };
        library.Refresh([newer]);
        Assert.Equal(local, library.Current);
        library.Edit(newer, newer);
        library.Open(original.Id);
        Assert.Equal(newer, library.Current);
        library.Refresh([]);
        Assert.Null(library.Current);
    }

    [Fact]
    public void Enemy_save_requires_the_selected_entry_and_current_library_version()
    {
        var draft = new EnemyDraft();
        draft.Refresh(new(4, []));
        var id = draft.Open(null);
        var wolf = draft.Current! with { Stats = new("Wolf") };
        draft.Edit(wolf);
        var request = draft.ForSave(wolf);
        Assert.Equal(4, request.Version);
        Assert.Empty(draft.Saved!.Entries);
        draft.Accept(request with { Version = 5 });
        Assert.Equal(id, draft.Current!.Id);
        draft.Refresh(request with { Version = 6 });
        Assert.True(draft.Stale);
        Assert.Throws<InvalidOperationException>(() => draft.ForSave(wolf));
        draft.Open(id);
        Assert.False(draft.Stale);
        Assert.Throws<InvalidOperationException>(() => draft.ForSave(wolf with { Id = Guid.NewGuid() }));
        draft.Accept(null);
        Assert.Null(draft.Current);
        Assert.Null(draft.Saved);
    }

    [Fact]
    public void Skill_links_use_saved_effect_keys_and_pin_the_selected_revision()
    {
        var wet = Effect("Wet");
        var upgrade = wet with { Id = Guid.NewGuid(), Modifier = "upgrade", Moodle = null };
        var options = new CreatorLinkOptions("effects", new[] { wet, upgrade }
            .Where(e => e.Supports(EffectUse.Skill)).Select(e => e.Id));
        Assert.False(options.Contains(EditorFolders.CreatorKey("effects", upgrade.Id)));
        Assert.False(options.Contains(EditorFolders.CreatorKey("abilities", wet.Id)));
        Assert.True(options.TryResolve(EditorFolders.CreatorKey("effects", wet.Id), out var id));
        var skills = new SkillLibraryDraft();
        skills.Adopt(new(1, []));
        skills.Add("spell");
        var spell = skills.Selected!;
        skills.EditSelected(spell with { Effects = [new("status", Status: new(id, wet.Revision))] });
        skills.Add("skill");
        skills.Select(spell.Id);
        Assert.Equal(wet.Reference(), Assert.Single(skills.Selected!.Effects).Status);
    }

    [Fact]
    public void New_effect_survives_navigation_and_polling_without_becoming_linkable()
    {
        var library = new EffectLibrary();
        var saved = Effect("Cold");
        library.Refresh([saved]);
        var id = library.Open(null);
        var draft = library.Current! with { Name = "Rain" };
        library.Edit(draft, null);
        library.Open(saved.Id);
        library.Refresh([saved]);
        Assert.Equal(draft, Assert.Single(library.NewEntries));
        Assert.Equal(saved, Assert.Single(library.Saved));
        library.Open(id);
        Assert.Equal(draft, library.Current);
        library.Accept(draft with { Revision = 1 });
        Assert.Empty(library.NewEntries);
        Assert.Contains(library.Saved, e => e.Id == id && e.Revision == 1);
        library.Open(null);
        library.Reset();
        Assert.Empty(library.NewEntries);
    }

    [Fact]
    public void Saving_one_enemy_keeps_other_drafts_and_their_skill_links_private()
    {
        var enemies = new EnemyDraft();
        enemies.Refresh(new(1, []));
        var wolf = enemies.Open(null);
        var first = enemies.ForSave(enemies.Current!);
        enemies.Accept(first with { Version = 2 });
        var edited = enemies.Current! with { SkillIds = [Guid.NewGuid()] };
        enemies.Edit(edited);
        var bear = enemies.Open(null);
        enemies.Refresh(new(2, first.Entries));
        enemies.Open(wolf);
        Assert.Equal(edited, enemies.Current);
        enemies.Open(bear);
        Assert.Equal(bear, Assert.Single(enemies.NewEntries).Id);
        var second = enemies.ForSave(enemies.Current!);
        Assert.Null(Assert.Single(second.Entries, e => e.Id == wolf).SkillIds);
        enemies.Accept(second with { Version = 3 });
        Assert.Empty(enemies.NewEntries);
        enemies.Open(wolf);
        Assert.Equal(edited, enemies.Current);
        Assert.Equal(3, enemies.ForSave(edited).Version);
        enemies.Open(null);
        enemies.Accept(null);
        Assert.Empty(enemies.NewEntries);
    }
}

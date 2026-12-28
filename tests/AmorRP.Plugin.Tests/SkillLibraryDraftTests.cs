using AmorRP.Contracts.Combat;
using AmorRP.Plugin.Features.Skills;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class SkillLibraryDraftTests
{
    private readonly CombatSkill original = new(Guid.NewGuid(), "Slash", "", "skill", "strike",
        "selected", "attack", "STR", 12, [new("damage", 1, 6, "STR")]);

    private SkillLibraryDraft Loaded()
    {
        var draft = new SkillLibraryDraft();
        draft.Refresh(new(7, [original]));
        draft.Select(original.Id);
        return draft;
    }

    [Fact]
    public void Same_or_older_version_poll_preserves_edits_and_saved_library()
    {
        var draft = Loaded();
        var edited = original with { Name = "Heavy slash", Effects = [new("damage", 2, 6, "STR")] };
        draft.EditSelected(edited);
        draft.Refresh(new(7, [original]));
        draft.Refresh(new(6, []));

        Assert.True(draft.IsDirty);
        Assert.Equal(edited, draft.Selected);
        Assert.Equal(original, Assert.Single(draft.Saved!.Skills));
        var request = draft.ForSave();
        Assert.Equal(7, request.Version);
        Assert.Equal(edited, Assert.Single(request.Skills));
        draft.EditSelected(original);
        Assert.False(draft.IsDirty);
        Assert.Equal(edited, Assert.Single(request.Skills));
    }

    [Fact]
    public void New_version_keeps_existing_selection_and_clears_missing_selection()
    {
        var draft = Loaded();
        draft.EditSelected(original with { Name = "Unsaved" });
        draft.Refresh(new(8, [original]));
        Assert.Equal(original, draft.Selected);
        Assert.False(draft.IsDirty);
        draft.Refresh(new(9, []));
        Assert.Null(draft.SelectedId);
        Assert.Empty(draft.Skills);
    }

    [Fact]
    public void Successful_save_adopts_server_result_and_preserves_added_selection()
    {
        var draft = Loaded();
        draft.Add();
        var added = Assert.IsType<CombatSkill>(draft.Selected);
        Assert.Single(draft.Saved!.Skills);
        Assert.True(draft.IsDirty);
        var accepted = added with { Name = "Published" };
        draft.Adopt(new(8, [original, accepted]));
        Assert.Equal(accepted, draft.Selected);
        Assert.Equal(8, draft.Saved.Version);
        Assert.False(draft.IsDirty);
    }

    [Fact]
    public void Delete_only_clears_affected_selection_and_reset_discards_all_state()
    {
        var draft = Loaded();
        draft.Add();
        var added = Assert.IsType<CombatSkill>(draft.Selected);
        draft.Delete(original.Id);
        Assert.Equal(added, draft.Selected);
        draft.Delete(added.Id);
        Assert.Null(draft.SelectedId);
        Assert.Equal(original, Assert.Single(draft.Saved!.Skills));
        draft.Add();
        draft.Adopt(null);
        Assert.Null(draft.Saved);
        Assert.Null(draft.SelectedId);
        Assert.Empty(draft.Skills);
        Assert.False(draft.IsDirty);
    }
}

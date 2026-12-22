using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Features.Seasons;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class EditorFolderTests
{
    private readonly Guid root = Guid.NewGuid(), child = Guid.NewGuid(), item = Guid.NewGuid();

    private EditorFolders Tree() => new(7, [new(root, "Root"), new(child, "Child", root)], new() { [item] = child });

    [Fact]
    public void Item_and_folder_moves_encode_different_destinations()
    {
        var tree = Tree();
        Assert.Equal(new EditorFolderEdit(7, "move", root, ItemId: item), FolderMove.Create(tree, item, false, root));
        Assert.Equal(new EditorFolderEdit(7, "move", null, ItemId: item), FolderMove.Create(tree, item, false, null));
        Assert.Equal(new EditorFolderEdit(7, "move-folder", child), FolderMove.Create(tree, child, true, null));

        var sibling = Guid.NewGuid();
        var unplaced = Guid.NewGuid();
        tree = tree with { Folders = [.. tree.Folders, new(sibling, "Sibling")] };
        Assert.Equal(new EditorFolderEdit(7, "move-folder", child, ParentId: sibling),
            FolderMove.Create(tree, child, true, sibling));
        Assert.Equal(new EditorFolderEdit(7, "move", root, ItemId: unplaced),
            FolderMove.Create(tree, unplaced, false, root));
    }

    [Fact]
    public void Current_parent_is_a_valid_draft_but_cannot_be_submitted()
    {
        var tree = Tree();
        Assert.Equal(new EditorFolderEdit(7, "move-folder", child, ParentId: root), FolderMove.Draft(tree, child, true, root));
        Assert.Null(FolderMove.Create(tree, child, true, root));
        Assert.Null(FolderMove.Create(tree, root, true, null));
        Assert.Null(FolderMove.Create(tree, item, false, child));
        Assert.Null(FolderMove.Create(tree, Guid.NewGuid(), false, null));
    }

    [Fact]
    public void Cycles_and_missing_folders_are_rejected()
    {
        var tree = Tree();
        var missing = Guid.NewGuid();
        Assert.Null(FolderMove.Create(tree, root, true, root));
        Assert.Null(FolderMove.Create(tree, root, true, child));
        Assert.Null(FolderMove.Create(tree, missing, true, root));
        Assert.Null(FolderMove.Create(tree, child, true, missing));
        Assert.Null(FolderMove.Create(tree, item, false, missing));
    }

    [Fact]
    public void Lists_expand_only_initial_roots_and_preserve_independent_choices()
    {
        var skills = new FolderList("abilities", "Skills");
        var recipes = new FolderList("recipes", "Recipes");
        using var skillRefresh = skills.Refresh;
        using var recipeRefresh = recipes.Refresh;
        skills.Apply(Tree());
        recipes.Apply(Tree());
        Assert.Equal(root, Assert.Single(skills.Expanded));
        skills.Expanded.Clear();
        skills.Expanded.Add(child);
        var current = Tree() with { Version = 8 };
        Assert.True(skills.Apply(current));
        Assert.False(skills.Apply(Tree()));
        Assert.Same(current, skills.Data);
        Assert.Equal(child, Assert.Single(skills.Expanded));
        Assert.Equal(root, Assert.Single(recipes.Expanded));
        Assert.NotEqual(skills.PayloadType, recipes.PayloadType);
    }
}

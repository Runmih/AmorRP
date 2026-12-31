using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Ui;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class EditorFolderTests
{
    private readonly Guid root = Guid.NewGuid(), child = Guid.NewGuid(), item = Guid.NewGuid();

    private EditorFolders Tree() => new(7, [new(root, "Root"), new(child, "Child", root)], new() { [item] = child });

    [Fact]
    public void Drop_requires_same_scope_and_current_version()
    {
        var scope = Guid.NewGuid();
        var data = Tree();
        var drag = new FolderDrag(scope, data.Version, item, false);
        Assert.Null(drag.Drop(null, data, root));
        Assert.Null(drag.Drop(Guid.NewGuid(), data, root));
        Assert.Null(drag.Drop(scope, data with { Version = data.Version + 1 }, root));
        Assert.Equal(new EditorFolderEdit(data.Version, "move", root, ItemId: item), drag.Drop(scope, data, root));
    }

    [Fact]
    public void Expand_all_only_applies_on_first_load()
    {
        var list = new FolderList("library", "Library", expandAll: true);
        using var refresh = list.Refresh;
        list.Apply(Tree());
        Assert.Contains(child, list.Expanded);
        list.Expanded.Remove(child);
        list.Apply(Tree() with { Version = 8 });
        Assert.DoesNotContain(child, list.Expanded);
    }

    [Theory]
    [InlineData(false, "Root,Child,item,Other,Zebra")]
    [InlineData(true, "Root,Child,item")]
    public void Search_keeps_only_matching_ancestors_and_updates_branch_lines(bool searching, string expected)
    {
        var data = Tree();
        data = data with { Folders = [new(Guid.NewGuid(), "Zebra"), new(Guid.NewGuid(), "Other", root), .. data.Folders] };
        var tree = new FolderTree<Guid>(data, [item], id => id);
        var rows = new List<string>();
        tree.Visit(searching, (folder, _) => { rows.Add(folder.Name); return true; }, (entry, branches) =>
        {
            Assert.Equal(item, entry);
            Assert.Equal(new[] { !searching, false }, branches);
            rows.Add("item");
        });
        Assert.Equal(expected, string.Join(",", rows));
    }

    [Fact]
    public void Collapsing_a_folder_preserves_selection_and_root_items()
    {
        var loose = Guid.NewGuid();
        var tree = new FolderTree<Guid>(Tree(), [item, loose], id => id);
        var drawn = new List<Guid>();
        tree.Visit(false, (_, _) => false, (entry, _) => drawn.Add(entry));
        Assert.Equal(new[] { loose }, drawn);
        Assert.True(tree.Contains(item));
        Assert.False(tree.Contains(Guid.NewGuid()));
    }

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

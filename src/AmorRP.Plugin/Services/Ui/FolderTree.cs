using AmorRP.Contracts.Seasons;

namespace AmorRP.Plugin.Services.Ui;

internal sealed class FolderTree<T>(EditorFolders? data, IEnumerable<T> entries, Func<T, Guid> id)
{
    private readonly ILookup<Guid, T> filed = entries.ToLookup(entry => data?.Placements.GetValueOrDefault(id(entry)) ?? Guid.Empty);

    public bool Contains(Guid item) =>
        filed[data?.Placements.GetValueOrDefault(item) ?? Guid.Empty].Any(entry => id(entry) == item);

    // Return true to descend into a folder. Branch markers are valid only during each callback.
    public void Visit(bool searching, Func<EditorFolder, IReadOnlyList<bool>, bool> visitFolder,
        Action<T, IReadOnlyList<bool>> visitEntry)
    {
        var folders = (data?.Folders ?? []).OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase)
            .ToLookup(folder => folder.ParentId ?? Guid.Empty);
        var matches = new HashSet<Guid>();
        if (searching && data != null)
            foreach (var group in filed)
                for (var parent = group.Key; parent != Guid.Empty && matches.Add(parent);)
                    parent = Array.Find(data.Folders, folder => folder.Id == parent)?.ParentId ?? Guid.Empty;
        var branches = new List<bool>();
        DrawBranch(Guid.Empty);

        void DrawBranch(Guid parent)
        {
            var childFolders = folders[parent].Where(folder => !searching || matches.Contains(folder.Id)).ToArray();
            var childEntries = filed[parent].ToArray();
            var rowsLeft = childFolders.Length + childEntries.Length;
            var nested = parent != Guid.Empty;
            if (nested) branches.Add(false);
            foreach (var folder in childFolders)
            {
                if (nested) branches[^1] = --rowsLeft > 0;
                if (visitFolder(folder, branches)) DrawBranch(folder.Id);
            }
            foreach (var entry in childEntries)
            {
                if (nested) branches[^1] = --rowsLeft > 0;
                visitEntry(entry, branches);
            }
            if (nested) branches.RemoveAt(branches.Count - 1);
        }
    }
}

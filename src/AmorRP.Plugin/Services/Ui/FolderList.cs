using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;

namespace AmorRP.Plugin.Services.Ui;

internal sealed class FolderList(string key, string root, int limit = EditorFolders.MaximumFolders, bool expandAll = false)
{
    public int Limit { get; } = limit;
    public string Key { get; } = key;
    public string Root { get; } = root;
    public string PayloadType { get; } = "AmorRP_Editor_" + key;
    public BackgroundRefresh<EditorFolders> Refresh { get; } = new(TimeSpan.FromSeconds(15));
    public EditorFolders? Data { get; private set; }
    public HashSet<Guid> Expanded { get; } = [];
    public Guid? SelectedEntry { get; set; }
    public string? SelectedEntryName { get; set; }
    public EditorFolderEdit? Draft { get; set; }
    public string Name = "";
    public Guid? Destination { get; set; }

    public void Clear()
    {
        Data = null;
        Expanded.Clear();
        SelectedEntry = null;
    }

    public bool Apply(EditorFolders result)
    {
        if (Data?.Version > result.Version) return false;
        if (Data == null)
            Expanded.UnionWith(result.Folders.Where(folder => expandAll || folder.ParentId == null).Select(folder => folder.Id));
        Data = result;
        return true;
    }
}

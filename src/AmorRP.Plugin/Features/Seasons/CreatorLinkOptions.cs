using AmorRP.Contracts.Seasons;

namespace AmorRP.Plugin.Features.Seasons;

// The library sends a source-qualified key for both clicks and drops. Only the
// receiving editor's current options can translate that key back to an ID.
internal sealed class CreatorLinkOptions(string source, IEnumerable<Guid> ids)
{
    private readonly Dictionary<Guid, Guid> entries =
        ids.Distinct().ToDictionary(id => EditorFolders.CreatorKey(source, id));

    public int Count => entries.Count;
    public bool Contains(Guid key) => entries.ContainsKey(key);
    public bool TryResolve(Guid key, out Guid id) => entries.TryGetValue(key, out id);
}

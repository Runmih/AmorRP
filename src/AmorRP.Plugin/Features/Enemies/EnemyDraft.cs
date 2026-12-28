using AmorRP.Contracts.Roleplay;

namespace AmorRP.Plugin.Features.Enemies;

internal sealed class EnemyDraft
{
    private int version;
    private Guid? saving;
    private readonly Dictionary<Guid, (EnemyDesign Entry, int Version, bool New)> edits = [];
    public IEnumerable<EnemyDesign> NewEntries => edits.Values.Where(e => e.New).Select(e => e.Entry);
    public EnemyLibrary? Saved { get; private set; }
    public EnemyDesign? Current { get; private set; }
    public bool Stale => version != Saved?.Version;

    public void Refresh(EnemyLibrary result)
    {
        if (result.Version <= (Saved?.Version ?? -1)) return;
        Saved = result;
        foreach (var id in edits.Keys.Where(id => !edits[id].New && !result.Entries.Any(e => e.Id == id)).ToArray())
            edits.Remove(id);
    }

    public void Accept(EnemyLibrary? result)
    {
        if (result == null) edits.Clear();
        else
        {
            if (saving is { } id) edits.Remove(id);
            // A successful full-library write preserves the other entries.
            foreach (var (key, edit) in edits.ToArray())
                if (edit.Version == Saved?.Version)
                    edits[key] = (edit.Entry, result.Version, edit.New);
        }
        saving = null;
        Saved = result;
        Current = Current is { } current && edits.TryGetValue(current.Id, out var local)
            ? local.Entry : result?.Entries.FirstOrDefault(e => e.Id == Current?.Id);
        version = result?.Version ?? 0;
    }

    public Guid Open(Guid? id)
    {
        var library = Saved ?? throw new InvalidOperationException("Load the enemy library first.");
        if (id is { } key && edits.TryGetValue(key, out var edit))
        {
            if (edit.New || edit.Version == library.Version)
            {
                Current = edit.Entry;
                version = library.Version;
                return key;
            }
            edits.Remove(key); // Explicit reselection reloads a stale entry.
        }
        version = library.Version;
        Current = id.HasValue ? library.Entries.First(e => e.Id == id)
            : new(Guid.NewGuid(), true, new("New enemy"), new(1, 20, 0), new(1, 6, 0));
        if (id == null) edits.Add(Current.Id, (Current, version, true));
        return Current.Id;
    }

    public void Edit(EnemyDesign edited)
    {
        if (edited.Id != Current?.Id) throw new InvalidOperationException("Select the enemy before editing it.");
        Current = edited;
        var saved = Saved?.Entries.FirstOrDefault(e => e.Id == edited.Id);
        if (edited == saved) edits.Remove(edited.Id);
        else edits[edited.Id] = (edited, version, edits.GetValueOrDefault(edited.Id).New);
    }

    public EnemyLibrary ForSave(EnemyDesign entry)
    {
        if (Saved == null || entry.Id != Current?.Id || Stale)
            throw new InvalidOperationException("Reload the enemy before saving.");
        saving = entry.Id;
        return Saved with { Entries = [.. Saved.Entries.Where(e => e.Id != entry.Id), entry] };
    }
}

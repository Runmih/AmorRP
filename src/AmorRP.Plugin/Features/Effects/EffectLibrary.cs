using AmorRP.Contracts.Inventory;

namespace AmorRP.Plugin.Features.Effects;

// The shared picker sees saved revisions only. Switching editors keeps unsaved changes private.
internal sealed class EffectLibrary
{
    private readonly Dictionary<Guid, StatusEffect> edits = [];
    public IEnumerable<StatusEffect> NewEntries => edits.Values.Where(e => e.Revision == 0);
    public IReadOnlyList<StatusEffect> Saved { get; private set; } = [];
    public StatusEffect? Current { get; private set; }

    public void Reset()
    {
        Current = null;
        Saved = [];
        edits.Clear();
    }

    public void Refresh(StatusEffect[] effects)
    {
        Saved = effects;
        if (Current is { Revision: > 0 } current && !effects.Any(x => x.Id == current.Id))
            Current = null;
        foreach (var id in edits.Keys.Where(id => edits[id].Revision > 0 && !effects.Any(x => x.Id == id)).ToArray())
            edits.Remove(id);
    }

    public Guid Open(Guid? id)
    {
        Current = id is { } key
            ? edits.GetValueOrDefault(key) ?? Saved.First(x => x.Id == key)
            : new(Guid.NewGuid(), 0, "", 300, "ac", 2, null, null);
        if (id == null) edits.Add(Current.Id, Current);
        return Current.Id;
    }

    public void Edit(StatusEffect value, StatusEffect? latest)
    {
        if (value.Id != Current?.Id) throw new InvalidOperationException("Select the effect before editing it.");
        Current = value;
        if (value == latest) edits.Remove(value.Id);
        else edits[value.Id] = value;
    }

    public void Accept(StatusEffect saved)
    {
        Saved = [.. Saved.Where(x => x.Id != saved.Id), saved];
        edits.Remove(saved.Id);
        if (Current?.Id == saved.Id) Current = saved;
    }

    public void Delete(Guid id)
    {
        Saved = Saved.Where(x => x.Id != id).ToArray();
        edits.Remove(id);
        if (Current?.Id == id) Current = null;
    }
}

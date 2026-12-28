using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private sealed record LinkSlot(uint Control, string Label, HashSet<Guid> Allowed);
    private LinkSlot? creatorSlot;
    private Guid? creatorChoice;
    private bool creatorSlotSeen;
    private const string LinkPayload = "AmorRP_CreatorLink";

    private void ClearCreatorSlot()
    {
        creatorSlot = null;
        creatorChoice = null;
    }

    private static void DragCreatorLink(Creation entry)
    {
        if (!ImGui.BeginDragDropSource()) return;
        ImGui.SetDragDropPayload(LinkPayload, entry.Key.ToByteArray().AsSpan());
        ImGui.TextUnformatted(entry.Name);
        ImGui.EndDragDropSource();
    }

    private StatusEffect? CreatorEffect(string label, Func<StatusEffect, bool> allowed)
    {
        var picked = CreatorSlot(label, "effects", statusEffects.Where(allowed).Select(e => e.Id));
        return statusEffects.FirstOrDefault(e => e.Id == picked);
    }

    private Guid? CreatorSlot(string label, string source, IEnumerable<Guid> ids)
    {
        var control = ImGui.GetID(label);
        if (creatorSlot?.Control != control)
        {
            if (!ImGui.Button(label)) return null;
            creatorSearch = "";
        }
        var options = ids.Distinct().ToDictionary(id => EditorFolders.CreatorKey(source, id));
        return PickCreatorLink(control, label, options);
    }

    private unsafe Guid? PickCreatorLink(uint control, string label, Dictionary<Guid, Guid> options)
    {
        if (creatorSlot?.Control != control) creatorChoice = null;
        creatorSlot = new(control, label, options.Keys.ToHashSet());
        creatorSlotSeen = true;
        ImGui.TextColored(InventoryGold, label);
        ImGui.Button(options.Count == 0 ? "No compatible entries" : "Drop here or choose from library", new(-1, ImGui.GetFrameHeight() * 1.5f));
        if (ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload(LinkPayload);
            if (!payload.IsNull && payload.IsDelivery() && payload.DataSize == sizeof(Guid))
                creatorChoice = *(Guid*)payload.Data;
            ImGui.EndDragDropTarget();
        }
        if (creatorChoice is not { } key || !options.TryGetValue(key, out var selected)) return null;
        ClearCreatorSlot();
        return selected;
    }

    private void DrawCreatorReferences(Creation entry)
    {
        var id = entry.Id;
        var uses = new List<string>();
        bool Contains(StatusEffectReference[]? refs) => refs?.Any(r => r.Id == id) == true;
        if (entry.List == "effects")
        {
            foreach (var tile in terrainDraft?.Tiles ?? [])
                if (Contains(tile.Always) || Contains(tile.TurnStart) || Contains(tile.Manual)) uses.Add("Terrain · " + tile.Name);
            foreach (var a in skillEditor.Skills)
                if (a.Effects.Any(e => e.Status?.Id == id)) uses.Add(a.Kind + " · " + a.Name);
            foreach (var e in statusEffects)
                if (Contains(e.OnKill) || e.Proximity?.SelfEffect?.Id == id || e.Dispel?.EffectId == id) uses.Add("Effect · " + e.Name);
        }
        if (entry.List == "abilities")
        {
            foreach (var enemy in enemyLibrary?.Entries ?? [])
                if (enemy.SkillIds?.Contains(id) == true) uses.Add("Enemy · " + enemy.Stats.Name);
            foreach (var c in classDraft?.Classes ?? [])
                if (c.SkillIds?.Contains(id) == true) uses.Add("Class · " + c.Name);
        }
        if (entry.List == "classes")
            foreach (var e in statusEffects)
                if (e.Proximity?.ClassId == id) uses.Add("Effect · " + e.Name);
        foreach (var d in definitions)
        {
            var linked = entry.List switch
            {
                "effects" => d.StatusEffect?.Id == id || Contains(d.Gear?.EquippedEffects) || Contains(d.Gear?.HitEffects),
                "classes" => d.Gear?.Requirements?.Classes.Contains(id) == true || d.Lesson?.ClassId == id,
                "abilities" => d.Gear?.GrantedSkills?.Contains(id) == true || d.Lesson?.SkillId == id,
                _ => d.Lesson?.RecipeId == id
            };
            if (linked) uses.Add("Item · " + d.Name);
        }
        if (uses.Count > 0 && ImGui.CollapsingHeader($"Used by ({uses.Count})###CreatorUses"))
            foreach (var name in uses) Wrapped(name);
    }
}

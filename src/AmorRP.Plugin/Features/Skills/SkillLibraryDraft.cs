using AmorRP.Contracts.Combat;
using AmorRP.Core.Combat;

namespace AmorRP.Plugin.Features.Skills;

internal sealed class SkillLibraryDraft
{
    private CombatSkill[] skills = [];

    public SkillLibrary? Saved { get; private set; }
    public IReadOnlyList<CombatSkill> Skills => skills;
    public Guid? SelectedId { get; private set; }
    public CombatSkill? Selected => Array.Find(skills, skill => skill.Id == SelectedId);
    public bool IsDirty => Saved != null && !skills.SequenceEqual(Saved.Skills);

    public void Refresh(SkillLibrary result)
    {
        if (Saved == null || result.Version > Saved.Version) Adopt(result);
    }

    public void Adopt(SkillLibrary? snapshot)
    {
        Saved = snapshot;
        skills = snapshot?.Skills ?? [];
        if (Selected == null) SelectedId = null;
    }

    public void Select(Guid id) => SelectedId = id;

    public void Add(string kind = "skill")
    {
        var skill = new CombatSkill(Guid.NewGuid(), "New ability", "", kind, SkillIconIds.Strike, "selected",
            "attack", "STR", 12, [new("damage", 1, 6, "STR")]);
        skills = [.. skills, skill];
        SelectedId = skill.Id;
    }

    public void EditSelected(CombatSkill edited)
    {
        if (edited.Id != SelectedId) return;
        var index = Array.FindIndex(skills, skill => skill.Id == edited.Id);
        if (index < 0 || skills[index] == edited) return;
        skills = skills.ToArray();
        skills[index] = edited;
    }

    public void Delete(Guid id)
    {
        skills = skills.Where(skill => skill.Id != id).ToArray();
        if (SelectedId == id) SelectedId = null;
    }

    public SkillLibrary ForSave() => new(Saved?.Version ?? throw new InvalidOperationException("Load the library first."), skills);
}

using AmorRP.Plugin.Features.Skills;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<SkillLibrary> skillLibraryRefresh = new(TimeSpan.FromSeconds(20));
    private readonly SkillLibraryDraft skillEditor = new();
    private static readonly string[] SkillAbilities = CombatRules.Abilities.ToArray();
    private SkillPatternEditor skillPattern = new();
    private string SkillLibraryPath => CombatPath + "/skills";

    private void ResetSkillLibrary()
    {
        skillLibraryRefresh.Reset();
        skillEditor.Adopt(null);
        skillPattern = new();
    }

    private void AcceptSkillLibrary(SkillLibrary updated)
    {
        skillEditor.Adopt(updated);
        skillLibraryRefresh.Invalidate();
        combatRefresh.Invalidate();
        playSessionRefresh.Invalidate();
        moodleRefresh.Invalidate();
    }

    private void ReadSkillLibrary()
    {
        var now = DateTimeOffset.UtcNow;
        if (skillLibraryRefresh.TryCollect(now, dataGeneration, out var result))
            skillEditor.Refresh(result);

        if (origin is not { } uri || session is not { } actor) return;
        var path = SkillLibraryPath;
        skillLibraryRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<SkillLibrary>(uri, path, actor.AccessToken, ct));
    }

    private void DrawSkillLibrary()
    {
        ReadSkillLibrary();
        DrawRefreshState(skillLibraryRefresh, "Skills & Spells");
        if (skillEditor.Saved is not { } saved) return;

        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        ImGui.BeginDisabled(!skillEditor.IsDirty || skillEditor.Skills.Any(skill =>
            PlainText.Error(skill.Name, SkillLibraryRules.MaximumNameLength) != null || PlainText.Error(skill.Description, SkillLibraryRules.MaximumDescriptionLength, multiline: true, required: false) != null ||
            skill.Pattern is { Length: 0 } || skill.Effects.Length == 0 || skill.Effects.Any(e => e.Kind == "weapon" && e.WeaponTypes is not { Length: > 0 }) || skill.Effects.Any(effect => (skill.AlwaysActive || effect.Kind == "status") && effect.Status == null)));
        if (ActionButton("Save ability library")) Mutate("PUT", SkillLibraryPath, skillEditor.ForSave());
        ImGui.EndDisabled();

        ImGui.EndDisabled();
        {
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
            if (skillEditor.SelectedId is { } id)
            {
                ImGui.BeginDisabled(classState?.Policy.Classes.Any(c => c.SkillIds?.Contains(id) == true) == true);
                if (RowAction(FontAwesomeIcon.Trash, "Delete ability", destructive: true)) skillEditor.Delete(id);
                ImGui.EndDisabled();
            }
            if (skillEditor.Selected is { } selected && CanEdit(selected.Kind == "spell" ? "spells.edit" : "skills.edit"))
            {
                var editor = new SkillEditor(skillPattern, CanEdit("skills.edit") && CanEdit("spells.edit"),
                    FocusTreeEntryName, (reference, passive) => DrawStatusSelector(reference, EffectUse.Skill, proximityOnly: passive));
                skillEditor.EditSelected(editor.Draw(selected));
            }
            ImGui.EndDisabled();
        }
    }

    private static string SkillLabel(CombatSkill skill) => skill.Name.Replace("##", "# #");
}

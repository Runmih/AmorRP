using AmorRP.Contracts.Combat;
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
    private static readonly string[] EffectAbilities = ["None", .. SkillAbilities];
    private string SkillLibraryPath => CombatPath + "/skills";

    private void ResetSkillLibrary()
    {
        enemyLibrary = null; enemyDraft = null; enemyRefresh.Reset();
        terrainDraft = null; terrainRefresh.Reset(); terrainIndex = 1;
        skillLibraryRefresh.Reset();
        skillEditor.Adopt(null);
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
        ImGui.BeginDisabled(skillEditor.Skills.Count >= SkillLibraryRules.MaximumSkills);
        if (ImGui.Button("Add ability")) skillEditor.Add(CanEdit("skills.edit") ? "skill" : "spell");
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!skillEditor.IsDirty || skillEditor.Skills.Any(skill =>
            PlainText.Error(skill.Name, SkillLibraryRules.MaximumNameLength) != null || PlainText.Error(skill.Description, SkillLibraryRules.MaximumDescriptionLength, multiline: true, required: false) != null ||
            skill.Pattern is { Length: 0 } || skill.Effects.Length == 0 || skill.Effects.Any(e => e.Kind == "weapon" && e.WeaponTypes is not { Length: > 0 }) || skill.Effects.Any(effect => (skill.AlwaysActive || effect.Kind == "status") && effect.Status == null)));
        if (ActionButton("Save ability library")) Mutate("PUT", SkillLibraryPath, skillEditor.ForSave());
        ImGui.EndDisabled();

        ImGui.EndDisabled();
        if (BeginModeratorEditor("SkillEditor"))
        {
            var folders = BeginEditorFolderTree("abilities", "Skills & Spells");
            if (ImGui.BeginTable("AbilityList", 3, ListRows))
            {
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthFixed);
                ListActionsColumn();
                ImGui.TableHeadersRow();
                DrawEditorFolderRows(folders, skillEditor.Skills.Where(x => CanEdit(x.Kind == "spell" ? "spells.edit" : "skills.edit")).OrderBy(skill => skill.Name, StringComparer.OrdinalIgnoreCase), skill => skill.Id, (skill, branch) =>
                {
                    ImGui.PushID(skill.Id.ToString());
                    if (SelectEditorTreeEntry(folders, branch, skill.Id, SkillLabel(skill) + "###Skill_" + skill.Id,
                        skillEditor.SelectedId == skill.Id, saved: saved.Skills.Any(row => row.Id == skill.Id)))
                        skillEditor.Select(skill.Id);
                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(skill.AlwaysActive ? "Passive spell" : skill.Kind == "spell" ? "Spell" : "Skill");
                    ImGui.TableNextColumn();
                    var inUse = classState?.Policy.Classes.Any(c => c.SkillIds?.Contains(skill.Id) == true) == true;
                    ImGui.BeginDisabled(inUse);
                    if (RowAction(FontAwesomeIcon.Trash, "Delete ability", destructive: true,
                        tooltip: inUse ? "Remove this ability from its classes first" : null))
                        skillEditor.Delete(skill.Id);
                    ImGui.EndDisabled();
                    ImGui.PopID();
                });
                ImGui.EndTable();
            }
            EndEditorFolderTree(folders);
            NextModeratorEditorColumn();
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
            if (skillEditor.Selected is { } selected && CanEdit(selected.Kind == "spell" ? "spells.edit" : "skills.edit"))
                skillEditor.EditSelected(DrawSkillFields(selected));
            ImGui.EndDisabled();
            EndModeratorEditor();
        }
    }

    private static string SkillLabel(CombatSkill skill) => skill.Name.Replace("##", "# #");

    private CombatSkill DrawSkillFields(CombatSkill skill)
    {
        var name = skill.Name;
        var description = skill.Description;
        var kind = skill.Kind == "spell" ? 1 : 0;
        var target = skill.Target == "self" ? 0 : 1;
        var resolution = skill.Resolution switch { "attack" => 1, "save" => 2, _ => 0 };
        var rollAbility = Math.Max(0, Array.IndexOf(SkillAbilities, skill.RollAbility));
        var saveDc = skill.SaveDc;
        var apCost = skill.ApCost;
        var alwaysActive = skill.AlwaysActive;
        var range = skill.Range;
        var radius = skill.Radius;
        var pattern = skill.Pattern;
        var width = skill.PatternSize;
        var anchored = skill.AnchorAtTarget;

        ImGui.PushID(skill.Id.ToString("N"));
        BeginContentCard("AbilityCard", "Ability");
        var icon = skill.Icon;
        var trigger = skill.TriggerWeaponEffects;
        if (BeginFormColumns("Identity", 26, 2, 1, .7f))
        {
            ImGui.TableNextColumn();
            FieldLabel("Ability name");
            icon = DrawSkillIconPicker(skill.Icon);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            FocusTreeEntryName(skill.Id);
            ImGui.InputTextWithHint("##AbilityName", "Name", ref name, SkillLibraryRules.MaximumNameLength * 4 + 1);
            ImGui.TableNextColumn();
            FieldLabel("Category");
            ImGui.BeginDisabled(!CanEdit("skills.edit") || !CanEdit("spells.edit"));
            ImGui.Combo("##Category", ref kind, ["Skill", "Spell"], 2);
            ImGui.EndDisabled();
            ImGui.TableNextColumn();
            FieldLabel("AP cost");
            ImGui.BeginDisabled(alwaysActive);
            ImGui.InputInt("##Cost", ref apCost, 0);
            ImGui.EndDisabled();
            ImGui.EndTable();
        }
        if (kind == 1) ImGui.Checkbox("Always active", ref alwaysActive);
        else alwaysActive = false;
        FieldLabel("Description");
        ImGui.InputTextMultiline("##AbilityDescription", ref description, SkillLibraryRules.MaximumDescriptionLength * 4 + 1,
            new(-1, ImGui.GetTextLineHeightWithSpacing() * 2));
        if (alwaysActive) Wrapped("Proximity effects run while the character has access to this spell.");
        EndContentCard();
        if (!alwaysActive && BeginFormColumns("AbilityRules", 32, 1, 1))
        {
            ImGui.TableNextColumn();
            BeginContentCard("TargetingCard", "Targeting");
            FieldLabel("Target");
            ImGui.Combo("##Target", ref target, ["Self", "Selected target"], 2);
            if (target != 0)
            {
                var mode = pattern != null ? 2 : radius > 0 ? 1 : 0;
                if (BeginFormColumns("TargetArea", 18, 1, 1))
                {
                    ImGui.TableNextColumn();
                    FieldLabel("Range (0 = unlimited)");
                    ImGui.InputInt("##Range", ref range, 0);
                    ImGui.TableNextColumn();
                    FieldLabel("Area");
                    ImGui.Combo("##Area", ref mode, ["Single target", "Radius", "Custom area"], 3);
                    ImGui.EndTable();
                }
                if (mode == 1)
                {
                    FieldLabel("Radius");
                    ImGui.InputInt("##Radius", ref radius, 0);
                }
                radius = mode == 1 ? Math.Clamp(radius, 1, 8) : 0;
                if (mode != 2) pattern = null;
                else pattern ??= [];
            }
            EndContentCard();
            ImGui.TableNextColumn();
            BeginContentCard("ResolutionCard", "Resolution");
            FieldLabel("Roll");
            ImGui.Combo("##Resolution", ref resolution, ["Automatic", "Attack vs. AC", "Target saving throw"], 3);
            if (resolution != 0 && BeginFormColumns("SkillCheck", 17, 1.5f, 1))
            {
                ImGui.TableNextColumn();
                FieldLabel(resolution == 1 ? "Attack ability" : "Saving throw ability");
                ImGui.Combo("##RollAbility", ref rollAbility, SkillAbilities, SkillAbilities.Length);
                ImGui.TableNextColumn();
                if (resolution == 2)
                {
                    FieldLabel("Save DC");
                    ImGui.InputInt("##SaveDC", ref saveDc, 0);
                }
                ImGui.EndTable();
            }
            EndContentCard();
            ImGui.EndTable();
        }
        if (!alwaysActive && target != 0 && pattern != null)
        {
            BeginContentCard("CustomArea", "Custom area");
            pattern = PaintPattern(skill.Pattern, ref width, ref anchored, Math.Clamp(range, 0, 16));
            EndContentCard();
        }
        DrawSectionHeading("Traits");
        var effects = skill.Effects;
        for (var index = 0; index < effects.Length; index++)
        {
            ImGui.PushID(index);
            var current = effects[index];
            var edited = DrawSkillEffect(current, index, alwaysActive, out var remove);
            ImGui.PopID();
            if (remove)
            {
                effects = effects.Where((_, i) => i != index).ToArray();
                break;
            }
            if (edited == current) continue;
            if (effects == skill.Effects) effects = effects.ToArray();
            effects[index] = edited;
        }
        if (ImGui.Button("+ Add trait"))
        {
            if (alwaysActive) effects = [.. effects, new("status")];
            else ImGui.OpenPopup("AddTrait");
        }
        if (ImGui.BeginPopup("AddTrait"))
        {
            if (ImGui.MenuItem("Damage")) effects = [.. effects, new("damage", 1, 6)];
            if (ImGui.MenuItem("Healing")) effects = [.. effects, new("healing", 1, 6)];
            if (ImGui.MenuItem("Status effect")) effects = [.. effects, new("status")];
            if (ImGui.MenuItem("Weapon damage")) effects = [.. effects, new("weapon", WeaponTypes: [])];
            ImGui.EndPopup();
        }
        if (!alwaysActive && target != 0)
        {
            ImGui.Checkbox("Trigger weapon effects on hit", ref trigger);
            ImGui.TextDisabled(trigger ? "Also applies the equipped weapon’s on-hit effects." : "Only the listed traits apply.");
        }
        ImGui.PopID();
        return skill with
        {
            TriggerWeaponEffects = !alwaysActive && target != 0 && trigger,
            Name = name, Description = description, Kind = kind == 1 ? "spell" : "skill", Icon = icon,
            Target = alwaysActive || target == 0 ? "self" : "selected",
            Resolution = alwaysActive ? "automatic" : resolution switch { 1 => "attack", 2 => "save", _ => "automatic" },
            RollAbility = SkillAbilities[rollAbility], SaveDc = Math.Clamp(saveDc, 1, 30), Effects = effects,
            Range = alwaysActive || target == 0 ? 0 : Math.Clamp(range, 0, 16),
            PatternSize = alwaysActive || target == 0 || pattern == null ? 0 : width,
            AnchorAtTarget = !alwaysActive && target != 0 && pattern != null && anchored,
            Pattern = alwaysActive || target == 0 ? null : pattern,
            Radius = alwaysActive || target == 0 ? 0 : Math.Clamp(radius, 0, 8),
            ApCost = alwaysActive ? 0 : Math.Clamp(apCost, 0, ProgressionRules.MaximumApCost), AlwaysActive = alwaysActive
        };
    }

    private SkillEffect DrawSkillEffect(SkillEffect current, int index, bool passive, out bool remove)
    {
        BeginContentCard("SkillEffectCard", $"Trait {index + 1}");
        if (passive)
        {
            remove = RowAction(FontAwesomeIcon.Trash, "Remove effect", destructive: true);
            var selected = DrawStatusSelector(current.Status, allowUpgrade: false, proximityOnly: true);
            EndContentCard();
            return new("status", Status: selected);
        }
        var effect = current.Kind switch { "healing" => 1, "status" => 2, "weapon" => 3, _ => 0 };
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - RowActionWidth - ImGui.GetStyle().ItemSpacing.X);
        ImGui.Combo("##AbilityEffectType", ref effect, ["Damage", "Healing", "Status effect", "Weapon damage"], 4);
        ImGui.SameLine();
        remove = RowAction(FontAwesomeIcon.Trash, "Remove effect", destructive: true);
        if (effect == 3)
        {
            Wrapped("Uses equipped weapon dice and damage modifier. Select eligible weapons.");
            var types = current.WeaponTypes ?? [];
            FieldLabel("Eligible weapons");
            if (ImGui.BeginCombo("##WeaponTypes", types.Length == 0 ? "Choose weapon types" : string.Join(", ", types)))
            {
                foreach (var type in CombatRules.WeaponTypes)
                {
                    var enabled = types.Contains(type);
                    if (ImGui.Checkbox(type, ref enabled))
                        types = enabled ? [.. types, type] : types.Where(t => t != type).ToArray();
                }
                ImGui.EndCombo();
            }
            EndContentCard();
            return new("weapon", WeaponTypes: types);
        }
        if (effect == 2)
        {
            var status = DrawStatusSelector(current.Status, allowUpgrade: false);
            EndContentCard();
            return new("status", Status: status);
        }

        DrawSectionHeading("Effect dice");
        var dice = Math.Max(1, current.DiceCount);
        var sides = current.DiceSides == 0 ? 6 : current.DiceSides;
        var ability = Array.IndexOf(SkillAbilities, current.Ability) + 1;
        if (BeginFormColumns("AbilityDice", 23, 1, 1, 1.25f))
        {
            ImGui.TableNextColumn();
            FieldLabel("Dice count");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputInt("##Count", ref dice, 0);
            ImGui.TableNextColumn();
            FieldLabel("Sides per die");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputInt("##Sides", ref sides, 0);
            ImGui.TableNextColumn();
            FieldLabel("Add modifier");
            ImGui.SetNextItemWidth(-1);
            ImGui.Combo("##EffectAbility", ref ability, EffectAbilities, EffectAbilities.Length);
            ImGui.EndTable();
        }
        EndContentCard();
        return new(effect == 1 ? "healing" : "damage", Math.Clamp(dice, 1, 20), Math.Clamp(sides, 1, 200),
            ability == 0 ? null : SkillAbilities[ability - 1]);
    }

    private string DrawSkillIconPicker(string selected)
    {
        if (RowAction(SkillIcons.Resolve(selected), "Ability icon", active: true, tooltip: "Choose an ability icon"))
            ImGui.OpenPopup("AbilityIcons");
        if (!ImGui.BeginPopup("AbilityIcons")) return selected;
        for (var i = 0; i < SkillIconChoices.All.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var choice = SkillIconChoices.All[i];
            if (!RowAction(SkillIcons.Resolve(choice.Id), choice.Label, active: selected == choice.Id)) continue;
            selected = choice.Id;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
        return selected;
    }
}

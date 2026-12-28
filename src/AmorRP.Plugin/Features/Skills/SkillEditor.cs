using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Skills;

internal readonly ref struct SkillEditor(
    SkillPatternEditor patternEditor,
    bool canChangeKind,
    Action<Guid?> focusName,
    Func<StatusEffectReference?, bool, StatusEffectReference?> pickStatus)
{
    private static readonly string[] SkillAbilities = CombatRules.Abilities.ToArray();
    private static readonly string[] EffectAbilities = ["None", .. SkillAbilities];

    public CombatSkill Draw(CombatSkill skill)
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
        var identity = UiPanels.BeginCard("AbilityCard", "Ability");
        var icon = skill.Icon;
        var trigger = skill.TriggerWeaponEffects;
        if (UiPanels.BeginColumns("Identity", 26, 2, 1, .7f))
        {
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Ability name");
            icon = DrawSkillIconPicker(skill.Icon);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            focusName(skill.Id);
            ImGui.InputTextWithHint("##AbilityName", "Name", ref name, SkillLibraryRules.MaximumNameLength * 4 + 1);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Category");
            ImGui.BeginDisabled(!canChangeKind);
            ImGui.Combo("##Category", ref kind, ["Skill", "Spell"], 2);
            ImGui.EndDisabled();
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("AP cost");
            ImGui.BeginDisabled(alwaysActive);
            ImGui.InputInt("##Cost", ref apCost, 0);
            ImGui.EndDisabled();
            ImGui.EndTable();
        }
        if (kind == 1) ImGui.Checkbox("Always active", ref alwaysActive);
        else alwaysActive = false;
        UiPanels.FieldLabel("Description");
        ImGui.InputTextMultiline("##AbilityDescription", ref description, SkillLibraryRules.MaximumDescriptionLength * 4 + 1,
            new(-1, ImGui.GetTextLineHeightWithSpacing() * 2));
        if (alwaysActive) UiPanels.Wrapped("Proximity effects run while the character has access to this spell.");
        UiPanels.EndCard(identity);
        if (!alwaysActive && UiPanels.BeginColumns("AbilityRules", 32, 1, 1))
        {
            ImGui.TableNextColumn();
            var targeting = UiPanels.BeginCard("TargetingCard", "Targeting");
            UiPanels.FieldLabel("Target");
            ImGui.Combo("##Target", ref target, ["Self", "Selected target"], 2);
            if (target != 0)
            {
                var mode = pattern != null ? 2 : radius > 0 ? 1 : 0;
                if (UiPanels.BeginColumns("TargetArea", 18, 1, 1))
                {
                    ImGui.TableNextColumn();
                    UiPanels.FieldLabel("Range (0 = unlimited)");
                    ImGui.InputInt("##Range", ref range, 0);
                    ImGui.TableNextColumn();
                    UiPanels.FieldLabel("Area");
                    ImGui.Combo("##Area", ref mode, ["Single target", "Radius", "Custom area"], 3);
                    ImGui.EndTable();
                }
                if (mode == 1)
                {
                    UiPanels.FieldLabel("Radius");
                    ImGui.InputInt("##Radius", ref radius, 0);
                }
                radius = mode == 1 ? Math.Clamp(radius, 1, 8) : 0;
                if (mode != 2) pattern = null;
                else pattern ??= [];
            }
            UiPanels.EndCard(targeting);
            ImGui.TableNextColumn();
            var roll = UiPanels.BeginCard("ResolutionCard", "Resolution");
            UiPanels.FieldLabel("Roll");
            ImGui.Combo("##Resolution", ref resolution, ["Automatic", "Attack vs. AC", "Target saving throw"], 3);
            if (resolution != 0 && UiPanels.BeginColumns("SkillCheck", 17, 1.5f, 1))
            {
                ImGui.TableNextColumn();
                UiPanels.FieldLabel(resolution == 1 ? "Attack ability" : "Saving throw ability");
                ImGui.Combo("##RollAbility", ref rollAbility, SkillAbilities, SkillAbilities.Length);
                ImGui.TableNextColumn();
                if (resolution == 2)
                {
                    UiPanels.FieldLabel("Save DC");
                    ImGui.InputInt("##SaveDC", ref saveDc, 0);
                }
                ImGui.EndTable();
            }
            UiPanels.EndCard(roll);
            ImGui.EndTable();
        }
        if (!alwaysActive && target != 0 && pattern != null)
        {
            var area = UiPanels.BeginCard("CustomArea", "Custom area");
            pattern = patternEditor.Draw(skill.Pattern, ref width, ref anchored, Math.Clamp(range, 0, 16));
            UiPanels.EndCard(area);
        }
        UiPanels.Heading("Traits");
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
        var trait = UiPanels.BeginCard("SkillEffectCard", $"Trait {index + 1}");
        if (passive)
        {
            remove = UiListRows.RowAction(FontAwesomeIcon.Trash, "Remove effect", false, true, null);
            var selected = pickStatus(current.Status, true);
            UiPanels.EndCard(trait);
            return new("status", Status: selected);
        }
        var effect = current.Kind switch { "healing" => 1, "status" => 2, "weapon" => 3, _ => 0 };
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - UiListRows.RowActionWidth - ImGui.GetStyle().ItemSpacing.X);
        ImGui.Combo("##AbilityEffectType", ref effect, ["Damage", "Healing", "Status effect", "Weapon damage"], 4);
        ImGui.SameLine();
        remove = UiListRows.RowAction(FontAwesomeIcon.Trash, "Remove effect", false, true, null);
        if (effect == 3)
        {
            UiPanels.Wrapped("Uses equipped weapon dice and damage modifier. Select eligible weapons.");
            var types = current.WeaponTypes ?? [];
            UiPanels.FieldLabel("Eligible weapons");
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
            UiPanels.EndCard(trait);
            return new("weapon", WeaponTypes: types);
        }
        if (effect == 2)
        {
            var status = pickStatus(current.Status, false);
            UiPanels.EndCard(trait);
            return new("status", Status: status);
        }

        UiPanels.Heading("Effect dice");
        var dice = Math.Max(1, current.DiceCount);
        var sides = current.DiceSides == 0 ? 6 : current.DiceSides;
        var ability = Array.IndexOf(SkillAbilities, current.Ability) + 1;
        if (UiPanels.BeginColumns("AbilityDice", 23, 1, 1, 1.25f))
        {
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Dice count");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputInt("##Count", ref dice, 0);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Sides per die");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputInt("##Sides", ref sides, 0);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Add modifier");
            ImGui.SetNextItemWidth(-1);
            ImGui.Combo("##EffectAbility", ref ability, EffectAbilities, EffectAbilities.Length);
            ImGui.EndTable();
        }
        UiPanels.EndCard(trait);
        return new(effect == 1 ? "healing" : "damage", Math.Clamp(dice, 1, 20), Math.Clamp(sides, 1, 200),
            ability == 0 ? null : SkillAbilities[ability - 1]);
    }

    private string DrawSkillIconPicker(string selected)
    {
        if (UiListRows.RowAction(SkillIcons.Resolve(selected), "Ability icon", false, false, PluginTheme.Accent, "Choose an ability icon"))
            ImGui.OpenPopup("AbilityIcons");
        if (!ImGui.BeginPopup("AbilityIcons")) return selected;
        for (var i = 0; i < SkillIconChoices.All.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var choice = SkillIconChoices.All[i];
            if (!UiListRows.RowAction(SkillIcons.Resolve(choice.Id), choice.Label, false, false, selected == choice.Id ? PluginTheme.Accent : null)) continue;
            selected = choice.Id;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
        return selected;
    }
}

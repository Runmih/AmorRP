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
    private SkillLibrary? skillLibrary;
    private CombatSkill[]? skillDraft;
    private Guid? editingSkill;
    private static readonly string[] SkillAbilities = CombatRules.Abilities.ToArray();
    private static readonly string[] SkillIcons = ["strike", "magic", "heal", "shield", "spark"];
    private static readonly string[] SkillIconNames = ["Strike", "Magic", "Healing", "Shield", "Spark"];
    private static readonly string[] EffectAbilities = ["None", .. SkillAbilities];
    private static FontAwesomeIcon SkillIcon(string icon) => icon switch
    {
        "strike" => FontAwesomeIcon.Khanda,
        "magic" => FontAwesomeIcon.WandSparkles,
        "heal" => FontAwesomeIcon.Heartbeat,
        "shield" => FontAwesomeIcon.ShieldAlt,
        _ => FontAwesomeIcon.Star
    };

    private string SkillLibraryPath => CombatPath + "/skills";

    private void ResetSkillLibrary()
    {
        skillLibraryRefresh.Reset();
        skillLibrary = null;
        skillDraft = null;
        editingSkill = null;
    }

    private void AcceptSkillLibrary(SkillLibrary updated)
    {
        skillLibrary = updated;
        skillDraft = updated.Skills;
        if (!updated.Skills.Any(skill => skill.Id == editingSkill)) editingSkill = null;
        skillLibraryRefresh.Invalidate();
        combatRefresh.Invalidate();
        playSessionRefresh.Invalidate();
        moodleRefresh.Invalidate();
    }

    private void ReadSkillLibrary()
    {
        var now = DateTimeOffset.UtcNow;
        if (skillLibraryRefresh.TryCollect(now, dataGeneration, out var result) && result.Version != skillLibrary?.Version)
        {
            skillLibrary = result;
            skillDraft = result.Skills;
            if (!result.Skills.Any(skill => skill.Id == editingSkill)) editingSkill = null;
        }

        if (origin is not { } uri || session is not { } actor) return;
        var path = SkillLibraryPath;
        skillLibraryRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<SkillLibrary>(uri, path, actor.AccessToken, ct));
    }

    private void DrawSkillLibrary()
    {
        ReadSkillLibrary();
        DrawRefreshState(skillLibraryRefresh, "Skills & Spells");
        if (skillLibrary is not { } saved || skillDraft is not { } draft) return;

        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        ImGui.BeginDisabled(draft.Length >= 64);
        if (ImGui.Button("Add ability"))
        {
            var skill = new CombatSkill(Guid.NewGuid(), "New ability", "", "skill", "strike", "selected",
                "attack", "STR", 12, [new("damage", 1, 6, "STR")]);
            draft = [.. draft, skill];
            editingSkill = skill.Id;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(draft.SequenceEqual(saved.Skills) || draft.Any(skill =>
            PlainText.Error(skill.Name, 80) != null || PlainText.Error(skill.Description, 300, multiline: true, required: false) != null ||
            skill.Effects.Length == 0 || skill.Effects.Any(effect => (skill.AlwaysActive || effect.Kind == "status") && effect.Status == null)));
        if (ActionButton("Save ability library")) Mutate("PUT", SkillLibraryPath, new SkillLibrary(saved.Version, draft));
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
                DrawEditorFolderRows(folders, draft.OrderBy(skill => skill.Name, StringComparer.OrdinalIgnoreCase), skill => skill.Id, (skill, branch) =>
                {
                    ImGui.PushID(skill.Id.ToString());
                    if (SelectEditorTreeEntry(folders, branch, skill.Id, SkillLabel(skill) + "###Skill_" + skill.Id,
                        editingSkill == skill.Id, saved: saved.Skills.Any(row => row.Id == skill.Id)))
                        editingSkill = skill.Id;
                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(skill.AlwaysActive ? "Passive spell" : skill.Kind == "spell" ? "Spell" : "Skill");
                    ImGui.TableNextColumn();
                    var inUse = classState?.Policy.Classes.Any(c => c.SkillIds?.Contains(skill.Id) == true) == true;
                    ImGui.BeginDisabled(inUse);
                    if (RowAction(FontAwesomeIcon.Trash, "Delete ability", destructive: true,
                        tooltip: inUse ? "Remove this ability from its classes first" : null))
                    {
                        draft = draft.Where(row => row.Id != skill.Id).ToArray();
                        if (editingSkill == skill.Id) editingSkill = null;
                    }
                    ImGui.EndDisabled();
                    ImGui.PopID();
                });
                ImGui.EndTable();
            }
            EndEditorFolderTree(folders);
            NextModeratorEditorColumn();
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
            var index = Array.FindIndex(draft, skill => skill.Id == editingSkill);
            if (index >= 0)
            {
                var edited = DrawSkillFields(draft[index]);
                if (edited != draft[index])
                {
                    draft = draft.ToArray();
                    draft[index] = edited;
                }
            }
            ImGui.EndDisabled();
            EndModeratorEditor();
        }
        skillDraft = draft;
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

        ImGui.PushID(skill.Id.ToString("N"));
        BeginContentCard("AbilityCard", "Ability");
        var icon = DrawSkillIconPicker(skill.Icon);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        FocusTreeEntryName(skill.Id);
        ImGui.InputTextWithHint("##AbilityName", "Name", ref name, 321);
        FieldLabel("Description");
        ImGui.InputTextMultiline("##AbilityDescription", ref description, 1201, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3));
        ImGui.Combo("Category", ref kind, ["Skill", "Spell"], 2);
        if (kind == 1) ImGui.Checkbox("Always active", ref alwaysActive);
        else alwaysActive = false;
        if (alwaysActive)
            Wrapped("Proximity effects run while the character has access to this spell.");
        else
        {
            ImGui.InputInt("AP cost", ref apCost);
            ImGui.Combo("Target", ref target, ["Self", "Selected player"], 2);
            DrawSectionHeading("Resolution");
            ImGui.Combo("Roll", ref resolution, ["Automatic", "Attack vs. AC", "Target saving throw"], 3);
            if (resolution != 0)
                ImGui.Combo(resolution == 1 ? "Attack ability" : "Target's saving throw", ref rollAbility, SkillAbilities, SkillAbilities.Length);
            if (resolution == 2) ImGui.InputInt("Save DC", ref saveDc);
        }
        EndContentCard();

        DrawSectionHeading("Effects");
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
        if (ImGui.Button("+ Add effect")) effects = [.. effects, new("status")];
        ImGui.PopID();
        return skill with
        {
            Name = name, Description = description, Kind = kind == 1 ? "spell" : "skill", Icon = icon,
            Target = alwaysActive || target == 0 ? "self" : "selected",
            Resolution = alwaysActive ? "automatic" : resolution switch { 1 => "attack", 2 => "save", _ => "automatic" },
            RollAbility = SkillAbilities[rollAbility], SaveDc = Math.Clamp(saveDc, 1, 30), Effects = effects,
            ApCost = alwaysActive ? 0 : Math.Clamp(apCost, 0, ProgressionRules.MaximumApCost), AlwaysActive = alwaysActive
        };
    }

    private SkillEffect DrawSkillEffect(SkillEffect current, int index, bool passive, out bool remove)
    {
        BeginContentCard("SkillEffectCard", $"Effect {index + 1}");
        if (passive)
        {
            remove = RowAction(FontAwesomeIcon.Trash, "Remove effect", destructive: true);
            var selected = DrawStatusSelector(current.Status, allowUpgrade: false, proximityOnly: true);
            EndContentCard();
            return new("status", Status: selected);
        }
        var effect = current.Kind switch { "healing" => 1, "status" => 2, _ => 0 };
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - RowActionWidth - ImGui.GetStyle().ItemSpacing.X);
        ImGui.Combo("##AbilityEffectType", ref effect, ["Damage", "Healing", "Status effect"], 3);
        ImGui.SameLine();
        remove = RowAction(FontAwesomeIcon.Trash, "Remove effect", destructive: true);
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
        if (RowAction(SkillIcon(selected), "Ability icon", active: true, tooltip: "Choose an ability icon"))
            ImGui.OpenPopup("AbilityIcons");
        if (!ImGui.BeginPopup("AbilityIcons")) return selected;
        for (var i = 0; i < SkillIcons.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var icon = SkillIcons[i];
            if (!RowAction(SkillIcon(icon), SkillIconNames[i], active: selected == icon)) continue;
            selected = icon;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
        return selected;
    }
}

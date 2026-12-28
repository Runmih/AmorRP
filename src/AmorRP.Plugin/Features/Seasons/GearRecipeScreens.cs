using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private CombatGear DrawGearLinks(CombatGear gear)
    {
        ReadSkillLibrary();
        ReadStatusEffects();
        if (!BeginFormColumns("GearLinks", 36, 1, 1)) return gear;

        var worn = gear.EquippedEffects ?? [];
        var hit = gear.HitEffects ?? [];
        var skills = gear.GrantedSkills ?? [];
        var abilities = skillEditor.Saved?.Skills ?? [];
        var requirements = gear.Requirements ?? new(new(), [], []);
        var scores = requirements.Scores;
        var classes = requirements.Classes;
        var proficiencies = requirements.Proficiencies;
        var catalog = classState?.Policy.Classes ?? [];

        ImGui.TableNextColumn();
        BeginContentCard("GearBonuses", null);
        DrawSectionHeading("Effects & abilities");
        if (CreatorEffect("+ Passive effect", e => e.Supports(EffectUse.Equipment) && worn.All(w => w.Id != e.Id)) is { } passive)
            worn = [.. worn, passive.Reference()];
        if (gear.Form == "melee" && CreatorEffect("+ On hit", e => e.Supports(EffectUse.WeaponHit) && hit.All(h => h.Id != e.Id)) is { } strike)
            hit = [.. hit, strike.Reference()];
        if (CreatorSlot("+ Skill or spell", "abilities", abilities.Select(a => a.Id).Except(skills)) is { } ability)
            skills = [.. skills, ability];
        string EffectName(StatusEffectReference link)
        {
            var saved = statusEffects.FirstOrDefault(x => x.Id == link.Id);
            return saved == null ? $"Saved effect · v{link.Revision}" :
                saved.Revision == link.Revision ? saved.Name : $"{saved.Name} · v{link.Revision}";
        }
        if (worn.Length + hit.Length + skills.Length == 0) ImGui.TextDisabled("No effects or abilities");
        else if (BeginGearRows())
        {
            worn = GearRows("Passive", worn, EffectName);
            hit = GearRows("On hit", hit, EffectName);
            skills = GearRows("Skill / spell", skills, id => abilities.FirstOrDefault(x => x.Id == id)?.Name ?? "Saved ability");
            ImGui.EndTable();
        }
        EndContentCard();

        ImGui.TableNextColumn();
        BeginContentCard("GearRequirements", null);
        if (BeginGearMenu("Requirements"))
        {
            if (ImGui.BeginMenu("Minimum stat"))
            {
                foreach (var stat in CombatRules.Abilities)
                    if (ImGui.MenuItem(stat, "", scores.ContainsKey(stat), !scores.ContainsKey(stat)))
                        scores = new(scores) { [stat] = 10 };
                ImGui.EndMenu();
            }
            proficiencies = AddGearChoice("Proficiency", proficiencies, CombatRules.WeaponTypes.Select(x => (x, x)), x => x);
            ImGui.EndPopup();
        }
        if (CreatorSlot("+ Required class", "classes", catalog.Select(c => c.Id).Except(classes)) is { } required)
            classes = [.. classes, required];
        if (scores.Count + classes.Length + proficiencies.Length == 0) ImGui.TextDisabled("No requirements");
        else if (BeginGearRows())
        {
            foreach (var stat in CombatRules.Abilities)
            {
                if (!scores.TryGetValue(stat, out var value)) continue;
                ImGui.PushID(stat);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled($"Min. {stat}");
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt("##Minimum", ref value, 0, 0))
                    scores = new(scores) { [stat] = Math.Clamp(value, 1, CombatRules.MaximumScore) };
                ImGui.TableNextColumn();
                if (RowAction(FontAwesomeIcon.Times, $"Remove minimum {stat}", mutation: false))
                {
                    scores = new(scores);
                    scores.Remove(stat);
                }
                ImGui.PopID();
            }
            classes = GearRows("Class", classes, id => catalog.FirstOrDefault(x => x.Id == id)?.Name ?? "Saved class");
            proficiencies = GearRows("Proficiency", proficiencies, x => x);
            ImGui.EndTable();
        }
        if (classes.Length > 1) Wrapped("Any one listed class qualifies.");
        EndContentCard();
        ImGui.EndTable();
        return gear with
        {
            EquippedEffects = worn, HitEffects = hit, GrantedSkills = skills,
            Requirements = new(scores, classes, proficiencies)
        };
    }

    private bool BeginGearMenu(string heading)
    {
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - RowActionWidth - ImGui.GetStyle().ItemSpacing.X;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(InventoryGold, heading);
        if (right > ImGui.GetCursorPosX() + ImGui.CalcTextSize(heading).X) ImGui.SameLine(right);
        if (RowAction(FontAwesomeIcon.Plus, "Add to " + heading, active: true, mutation: false)) ImGui.OpenPopup("AddGearEntry");
        ImGui.Separator();
        return ImGui.BeginPopup("AddGearEntry");
    }

    private static T[] AddGearChoice<T, TKey>(string category, T[] current,
        IEnumerable<(T Value, string Name)> options, Func<T, TKey> key)
    {
        if (!ImGui.BeginMenu(category)) return current;
        var used = current.Select(key).ToHashSet();
        var any = false;
        foreach (var (value, name) in options.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            any = true;
            var selected = used.Contains(key(value));
            if (ImGui.MenuItem(name.Replace("##", "# #") + "###" + key(value), "", selected, !selected))
                current = [.. current, value];
        }
        if (!any) ImGui.TextDisabled("No entries available");
        ImGui.EndMenu();
        return current;
    }

    private static bool BeginGearRows()
    {
        if (!ImGui.BeginTable("Entries", 3, ImGuiTableFlags.BordersInnerH)) return false;
        ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Proficiency").X);
        ImGui.TableSetupColumn("Entry", ImGuiTableColumnFlags.WidthStretch);
        ListActionsColumn();
        return true;
    }

    private T[] GearRows<T>(string category, T[] values, Func<T, string> label)
    {
        ImGui.PushID(category);
        var result = values;
        for (var index = 0; index < values.Length; index++)
        {
            var name = label(values[index]);
            ImGui.PushID(index);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(category);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            Wrapped(name);
            ImGui.TableNextColumn();
            if (RowAction(FontAwesomeIcon.Times, "Remove " + name, mutation: false))
                result = [.. values.Take(index), .. values.Skip(index + 1)];
            ImGui.PopID();
        }
        ImGui.PopID();
        return result;
    }
}

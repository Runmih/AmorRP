using Dalamud.Interface;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<ClassSelection> classRefresh = new(TimeSpan.FromSeconds(20));
    private readonly HashSet<Guid> classChoices = [];
    private ClassSelection? classState;
    private ClassPolicy? classDraft;
    private Guid? editingClass;
    private bool editCharacterClasses;

    private void ResetClasses()
    {
        classRefresh.Reset();
        classState = null;
        classDraft = null;
        editingClass = null;
        classChoices.Clear();
        editCharacterClasses = false;
    }

    private static string ClassGrantName(string grant) => grant switch
    {
        "items.potion.create" => "Craft Alchemy items",
        "items.cooking.create" => "Craft Cooking items",
        CraftingTypes.GatherPermission => "Gathering and Hunting",
        CraftingTypes.BlacksmithPermission => "Craft Blacksmithing items",
        _ => grant
    };

    private void TickClasses()
    {
        var now = DateTimeOffset.UtcNow;
        if (classRefresh.TryCollect(now, dataGeneration, out var result))
        {
            if (classState?.PolicyVersion != result.PolicyVersion)
            {
                classDraft = result.Policy;
                if (!result.Policy.Classes.Any(row => row.Id == editingClass)) editingClass = null;
            }
            if (classState?.PolicyVersion != result.PolicyVersion || classState.SelectionVersion != result.SelectionVersion)
            {
                classChoices.Clear();
                classChoices.UnionWith(result.Selected.Where(id => result.Policy.Classes.Any(c => c.Id == id)));
                editCharacterClasses = false;
            }
            classState = result;
        }
        if (origin is not { } uri || session is not { } actor || community is not { } season ||
            actor.AccessExpiresAt <= now || !serviceCompatible) return;
        classRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<ClassSelection>(uri, $"api/v2/seasons/{season.Id}/classes", actor.AccessToken, ct));
    }

    private void DrawCharacterClasses()
    {
        DrawSectionHeading("Classes");
        if (classState is not { } state)
        {
            DrawRefreshState(classRefresh, "Classes");
            return;
        }

        var selected = state.Policy.Classes.Where(c => state.Selected.Contains(c.Id)).ToArray();
        DrawSelectedClassCards(selected);
        var canAdd = selected.Length < state.Policy.Slots && selected.Length < state.Policy.Classes.Length;
        if (SeasonReadOnly || !(state.FreeCorrection || canAdd))
        {
            if (selected.Length == 0) ImGui.TextDisabled("No class selected.");
            return;
        }
        if (selected.Length == 0)
        {
            DrawClassSelection(state);
            return;
        }

        if (ImGui.SmallButton(editCharacterClasses ? "Close class selection" : state.FreeCorrection ? "Correct class selection" : "Choose another class"))
        {
            editCharacterClasses = !editCharacterClasses;
            if (!editCharacterClasses)
            {
                classChoices.Clear();
                classChoices.UnionWith(selected.Select(c => c.Id));
            }
        }
        if (editCharacterClasses) DrawClassSelection(state);
    }

    private void DrawSelectedClassCards(SeasonClass[] selected)
    {
        if (selected.Length == 0) return;
        var font = ImGui.GetFontSize();
        var width = ImGui.GetContentRegionAvail().X;
        var columns = width >= font * 46 && selected.Length > 1 ? 2 : 1;
        if (!ImGui.BeginTable("SelectedClasses", columns, ImGuiTableFlags.SizingStretchSame,
                new(Math.Min(width, font * 34 * columns), 0))) return;
        foreach (var c in selected)
        {
            ImGui.TableNextColumn();
            ImGui.PushID(c.Id.ToString());
            var lines = ClassDetails(c);
            var contentWidth = Math.Max(font, ImGui.GetContentRegionAvail().X - font * 1.3f - 2);
            var spacing = ImGui.GetStyle().ItemSpacing.Y;
            var titleWidth = Math.Max(font, contentWidth - font * 1.5f);
            var height = font * 1.3f + ImGui.CalcTextSize(c.Name, false, titleWidth).Y + spacing + 4;
            height += lines.Sum(line => ImGui.CalcTextSize(line.Text, false, contentWidth).Y + spacing);
            BeginCharacterPanel("ClassCard", height);
            UiIcons.Draw(FontAwesomeIcon.IdBadge);
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
            Wrapped(c.Name);
            ImGui.PopStyleColor();
            foreach (var line in lines) DrawClassDetail(line);
            EndCharacterPanel();
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private (string Text, bool Muted)[] ClassDetails(SeasonClass c)
    {
        var rows = new List<(string, bool)>();
        if (!string.IsNullOrWhiteSpace(c.Description)) rows.Add((c.Description, false));
        if (c.Grants.Length > 0) rows.Add((string.Join(" · ", c.Grants.Select(ClassGrantName)), true));
        if (c.DownedBehavior == "stay_standing") rows.Add(("Stay Standing · Once per week", true));
        if (c.PotionSlots > 0) rows.Add(($"{c.PotionSlots} potion {(c.PotionSlots == 1 ? "slot" : "slots")}", true));
        var abilities = (classState?.Abilities ?? []).Where(skill => c.SkillIds?.Contains(skill.Id) == true);
        foreach (var kind in abilities.GroupBy(skill => skill.Kind == "spell" ? "Spells" : "Skills"))
        {
            var names = string.Join(" · ", kind.Select(skill => skill.Name));
            rows.Add(($"{kind.Key}: {names}", false));
        }
        return rows.ToArray();
    }

    private static void DrawClassDetail((string Text, bool Muted) line)
    {
        if (line.Muted) ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        Wrapped(line.Text);
        if (line.Muted) ImGui.PopStyleColor();
    }

    private void DrawClassSelection(ClassSelection state)
    {
        if (community is not { } season) return;
        ImGui.TextUnformatted($"{classChoices.Count} / {state.Policy.Slots} class slots selected");
        if (state.FreeCorrection) Wrapped("The owner changed the class options. You can correct your selection for free.");
        foreach (var c in state.Policy.Classes)
        {
            ImGui.PushID(c.Id.ToString());
            var checkedNow = classChoices.Contains(c.Id);
            if (ImGui.Checkbox(c.Name.Replace("##", "# #") + "###ClassChoice", ref checkedNow))
            {
                if (checkedNow) classChoices.Add(c.Id);
                else classChoices.Remove(c.Id);
            }
            foreach (var line in ClassDetails(c)) DrawClassDetail(line);
            ImGui.PopID();
        }
        var existing = state.Selected.Where(id => state.Policy.Classes.Any(c => c.Id == id)).ToArray();
        var preservesClasses = classChoices.Intersect(existing).Count() >= Math.Min(state.Policy.Slots, existing.Length);
        if (!preservesClasses) Wrapped("Use a Character Reset Potion before replacing chosen classes.");
        var canSave = preservesClasses && classChoices.Count <= state.Policy.Slots && !classChoices.SetEquals(state.Selected);
        ImGui.BeginDisabled(!canSave);
        if (ActionButton("Confirm class selection"))
            Mutate("PUT", $"api/v2/seasons/{season.Id}/classes/selection",
                new ClassSelectionEdit(state.PolicyVersion, state.SelectionVersion, classChoices.Order().ToArray(), 0));
        ImGui.EndDisabled();
    }

    private SeasonClass DrawClassCrafting(SeasonClass c)
    {
        var bonus = c.Crafting ?? new ClassCraftingBonuses();
        var grants = c.Grants;
        if (grants.Any(CraftingTypes.ClassGameplayGrants.Contains)) DrawSectionHeading("Crafting");
        var alchemy = grants.Contains("items.potion.create")
            ? DrawClassAllowance("Alchemy points", bonus.Alchemy) : 0;
        var cooking = grants.Contains("items.cooking.create")
            ? DrawClassAllowance("Cooking points", bonus.Cooking) : 0;
        var gatheringPoints = grants.Contains(CraftingTypes.GatherPermission)
            ? DrawClassAllowance("Gathering and Hunting points", bonus.Gathering) : 0;
        var blacksmithing = grants.Contains(CraftingTypes.BlacksmithPermission)
            ? DrawClassAllowance("Blacksmithing points", bonus.Blacksmithing) : 0;
        var updated = new ClassCraftingBonuses(alchemy, cooking, gatheringPoints, blacksmithing);
        return updated == bonus ? c : c with { Crafting = updated };
    }

    private static int DrawClassAllowance(string label, int bonus)
    {
        if (ImGui.InputInt(label, ref bonus)) bonus = Math.Clamp(bonus, 0, 100000);
        return bonus;
    }

    private SeasonClass DrawClassSkills(SeasonClass c)
    {
        DrawSectionHeading("Skills & Spells");
        DrawRefreshState(skillLibraryRefresh, "Skills & Spells");
        if (skillLibrary is not { } library) return c;
        if (library.Skills.Length == 0) ImGui.TextDisabled("Create abilities in the Skills & Spells tab first.");
        var assigned = c.SkillIds ?? [];
        foreach (var skill in library.Skills)
        {
            var selected = assigned.Contains(skill.Id);
            ImGui.BeginDisabled(!selected && assigned.Length >= 16);
            if (ImGui.Checkbox(SkillLabel(skill) + "###Grant_" + skill.Id, ref selected))
                assigned = selected ? [.. assigned, skill.Id] : assigned.Where(id => id != skill.Id).ToArray();
            ImGui.EndDisabled();
        }
        return assigned.Length == 0 && c.SkillIds == null || assigned == c.SkillIds ? c : c with { SkillIds = assigned };
    }

    private void DrawClassPolicy()
    {
        ReadSkillLibrary();
        DrawRefreshState(classRefresh, "Class settings");
        if (classState is not { } state || classDraft is not { } draft || community is not { } season) return;
        var slots = draft.Slots;
        var cap = draft.GroupRecipeLimit;
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        ImGui.BeginDisabled(draft.Classes.Length >= 32);
        if (ImGui.Button("Add class"))
        {
            var c = new SeasonClass(Guid.NewGuid(), "New class", "", []);
            draft = draft with { Classes = [.. draft.Classes, c] };
            editingClass = c.Id;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
        if (ImGui.InputInt("Class slots", ref slots)) draft = draft with { Slots = Math.Clamp(slots, 1, 8) };
        if (ImGui.InputInt("Active recipes per group", ref cap)) draft = draft with { GroupRecipeLimit = Math.Clamp(cap, 0, 100) };

        if (BeginModeratorEditor("ClassEditor"))
        {
            if (ImGui.BeginTable("ClassRows", 2, ListRows))
            {
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ListActionsColumn();
                foreach (var row in draft.Classes)
                {
                    ImGui.PushID(row.Id.ToString());
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    if (SelectListRow(row.Name.Replace("##", "# #") + "###Class_" + row.Id, editingClass == row.Id))
                        editingClass = row.Id;
                    ImGui.TableNextColumn();
                    if (RowAction(FontAwesomeIcon.Trash, "Delete class", destructive: true))
                    {
                        draft = draft with { Classes = draft.Classes.Where(x => x.Id != row.Id).ToArray() };
                        if (editingClass == row.Id) editingClass = null;
                    }
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            NextModeratorEditorColumn();
            var index = Array.FindIndex(draft.Classes, c => c.Id == editingClass);
            if (index >= 0)
            {
                var c = draft.Classes[index];
                var name = c.Name;
                var description = c.Description;
                if (ImGui.InputText("Class name", ref name, 321)) c = c with { Name = name };
                if (ImGui.InputTextMultiline("Description", ref description, 1201, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3)))
                    c = c with { Description = description };
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
                var potionSlots = c.PotionSlots;
                if (ImGui.InputInt("Potion slots", ref potionSlots))
                    c = c with { PotionSlots = Math.Clamp(potionSlots, 0, CombatEquip.MaximumPotionSlots) };
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("With multiple classes, the highest potion slot allowance applies.");
                DrawSectionHeading("Gameplay permissions");
                foreach (var grant in CraftingTypes.ClassGameplayGrants)
                {
                    var enabled = c.Grants.Contains(grant);
                    if (ImGui.Checkbox(ClassGrantName(grant), ref enabled))
                        c = c with { Grants = enabled ? [.. c.Grants, grant] : c.Grants.Where(g => g != grant).ToArray() };
                }
                c = DrawClassCrafting(c);
                c = DrawClassSkills(c);
                DrawSectionHeading("Downed behavior");
                var downed = c.DownedBehavior == "stay_standing" ? 1 : 0;
                if (ImGui.Combo("Behavior", ref downed, ["Normal", "Stay Standing (once per week)"], 2))
                    c = c with { DownedBehavior = downed == 0 ? "normal" : "stay_standing" };
                if (downed == 1) ImGui.TextWrapped("The first hit that would drop you to 0 HP leaves you at 1 HP. Shared across classes.");
                if (draft.Classes[index] != c)
                {
                    var classes = draft.Classes.ToArray();
                    classes[index] = c;
                    draft = draft with { Classes = classes };
                }
            }
            ImGui.BeginDisabled(draft == state.Policy ||
                draft.Classes.Any(c => PlainText.Error(c.Name, 80) != null || PlainText.Error(c.Description, 300, multiline: true, required: false) != null));
            if (ActionButton("Save class settings"))
                Mutate("PUT", $"api/v2/seasons/{season.Id}/classes/policy", new ClassPolicyEdit(state.PolicyVersion, draft));
            ImGui.EndDisabled();
            EndModeratorEditor();
        }
        classDraft = draft;
        ImGui.EndDisabled();
    }

}

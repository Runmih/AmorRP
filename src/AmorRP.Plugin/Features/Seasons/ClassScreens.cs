using Dalamud.Interface;
using Dalamud.Interface.Textures;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Core.Combat;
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
    private string classSearch = "";
    private bool chosenClassesOnly, choosingClasses;
    private Guid? viewedClass;
    private readonly FolderList classBrowserFolders = new("classBrowser", "Classes");

    private void ResetClasses()
    {
        ClearClassImages();
        classRefresh.Reset();
        classState = null;
        classDraft = null;
        editingClass = null;
        expandedClass = null; choosingClasses = false; viewedClass = null; classBrowserFolders.Refresh.Reset(); classBrowserFolders.Clear();
        classChoices.Clear();
        classSearch = ""; chosenClassesOnly = false;
    }

    private static string ClassGrantName(string grant) => grant switch
    {
        "items.potion.create" => "Alchemy",
        "items.cooking.create" => "Cooking",
        CraftingTypes.GatherPermission => "Adventuring",
        CraftingTypes.BlacksmithPermission => "Blacksmithing",
        _ => grant
    };

    private void TickClasses()
    {
        var now = DateTimeOffset.UtcNow;
        if (classRefresh.TryCollect(now, dataGeneration, out var result))
        {
            ClearClassImages(result.Policy);
            // A refresh recreates the policy arrays even when the version is unchanged.
            if (classState?.PolicyVersion != result.PolicyVersion || classDraft == classState.Policy)
            {
                classDraft = result.Policy;
                if (!result.Policy.Classes.Any(row => row.Id == editingClass)) editingClass = null;
            }
            if (classState?.PolicyVersion != result.PolicyVersion || classState.SelectionVersion != result.SelectionVersion)
            {
                if (classState != null && classState.SelectionVersion != result.SelectionVersion)
                    choosingClasses = false;
                classChoices.Clear();
                classChoices.UnionWith(result.Selected.Where(id => result.Policy.Classes.Any(c => c.Id == id)));
                classSearch = ""; chosenClassesOnly = false;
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
        var canAdd = selected.Length < state.Policy.Slots && selected.Length < SelectableClasses(state).Length;
        if (SeasonGameplayUnavailable || !(state.FreeCorrection || canAdd))
        {
            if (selected.Length == 0) ImGui.TextDisabled("No class selected.");
            return;
        }
        if (ImGui.Button(state.FreeCorrection ? "Correct class selection" : "Choose classes"))
            choosingClasses = true;
    }

    private Guid? expandedClass;

    private void DrawClassImage(SeasonClass entry, float? portrait = null)
    {
        var size = portrait ?? ImGui.GetFrameHeight() * 2;
        if (entry.ArtworkId is { } asset && DrawUploadedClassImage(entry.Id, asset, size))
        {
            if (portrait.HasValue)
                ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.GetColorU32(InventoryGold), 4);
            return;
        }
        if (entry.IconId > 0 && textures.TryGetFromGameIcon(new GameIconLookup((uint)entry.IconId), out var texture)
            && texture != null && texture.TryGetWrap(out var wrap, out _))
            ImGui.Image(wrap.Handle, new(size, size));
        else UiIcons.Draw(entry.Grants.Contains(CraftingTypes.BlacksmithPermission) ? FontAwesomeIcon.Hammer : FontAwesomeIcon.IdBadge);
    }

    private static int ClassPoints(SeasonClass entry, string grant)
    {
        var bonus = entry.Crafting ?? new();
        return grant switch
        {
            "items.potion.create" => bonus.Alchemy,
            "items.cooking.create" => bonus.Cooking,
            CraftingTypes.GatherPermission => bonus.Gathering,
            CraftingTypes.BlacksmithPermission => bonus.Blacksmithing,
            _ => 0
        };
    }

    private static string ClassResource(SeasonClass entry, string grant)
    {
        var amount = ClassPoints(entry, grant);
        return ClassGrantName(grant) + (amount > 0 ? $" · {amount} points per week" : "");
    }

    private void DrawSelectedClassCards(SeasonClass[] selected)
    {
        foreach (var entry in selected)
        {
            ImGui.PushID(entry.Id.ToString());
            if (ImGui.BeginTable("ClassRow", 3))
            {
                ImGui.TableSetupColumn("Image", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight() * 2);
                ImGui.TableSetupColumn("Summary", ImGuiTableColumnFlags.WidthStretch);
                var font = ImGui.GetFontSize();
                var buttonSize = new System.Numerics.Vector2(ImGui.CalcTextSize("Details").X + font * 1.3f, font * 1.75f);
                ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthFixed, buttonSize.X);
                ImGui.TableNextColumn();
                DrawClassImage(entry);
                ImGui.TableNextColumn();
                ImGui.BeginGroup();
                ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
                Wrapped(entry.Name);
                ImGui.PopStyleColor();
                if (entry.Grants.Length > 0) Wrapped(string.Join(" · ", entry.Grants.Select(ClassGrantName)));
                ImGui.EndGroup();
                var height = Math.Max(ImGui.GetItemRectSize().Y, ImGui.GetFrameHeight() * 2);
                ImGui.TableNextColumn();
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (height - buttonSize.Y) / 2);
                ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, font * .28f);
                var clicked = UiPanels.TintedButton(expandedClass == entry.Id ? "Close" : "Details", buttonSize, new(.21f, .22f, .245f, 1));
                ImGui.PopStyleVar();
                if (clicked)
                    expandedClass = expandedClass == entry.Id ? null : entry.Id;
                ImGui.EndTable();
            }
            if (expandedClass == entry.Id) DrawClassCard(entry);
            ImGui.Separator();
            ImGui.PopID();
        }
    }

    private void DrawClassCard(SeasonClass entry, int? selectionLimit = null)
    {
        BeginContentCard(selectionLimit.HasValue ? "ClassDetails" : "Details", null);
        ImGui.PushID(entry.Id.ToString());
        var font = ImGui.GetFontSize();
        var width = ImGui.GetContentRegionAvail().X - font;
        var hasArt = entry.ArtworkId != null || entry.IconId > 0;
        var columns = hasArt && width >= font * 30 && ImGui.BeginTable("ClassPortrait", 2);
        if (hasArt)
        {
            var side = Math.Min(font * 16, width * (columns ? .4f : .8f));
            if (columns)
            {
                ImGui.TableSetupColumn("Artwork", ImGuiTableColumnFlags.WidthFixed, side + font * .6f);
                ImGui.TableSetupColumn("Overview", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableNextColumn();
            }
            else ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - side) / 2);
            DrawClassImage(entry, side);
            if (columns) ImGui.TableNextColumn();
        }
        var scale = ImGui.CalcTextSize(entry.Name).X * 1.5f <= ImGui.GetContentRegionAvail().X ? 1.5f : 1f;
        if (scale > 1)
        {
            ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), font * scale, ImGui.GetCursorScreenPos(),
                ImGui.GetColorU32(InventoryGold), entry.Name);
            ImGui.Dummy(new(0, font * scale));
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
            Wrapped(entry.Name);
            ImGui.PopStyleColor();
        }
        if (!string.IsNullOrWhiteSpace(entry.Description))
        {
            DrawSectionHeading("Description");
            Wrapped(entry.Description);
        }
        if (entry.WeaponProficiencies is { Length: > 0 } weapons)
        {
            DrawSectionHeading("Weapon proficiencies");
            Wrapped(string.Join(", ", weapons.Select(w => w == "Blunt" ? "Blunt weapons" : w)));
        }
        if (entry.Grants.Length > 0)
        {
            DrawSectionHeading("Professions");
            foreach (var grant in entry.Grants)
            {
                var amount = ClassPoints(entry, grant);
                ClassFact(ClassGrantName(grant), amount > 0 ? $"{amount} points per week" : "");
            }
        }
        DrawSectionHeading("Loadout");
        UiIcons.Draw(FontAwesomeIcon.Flask);
        ImGui.SameLine();
        ClassFact("Potion slots", entry.PotionSlots.ToString());
        if (entry.MovementModifier != 0) ClassFact("Movement", Signed(entry.MovementModifier));
        if (entry.DownedBehavior == "stay_standing") ClassFact("Stay Standing", "Once per week");
        if (columns) ImGui.EndTable();

        var skills = (classState?.Abilities ?? []).Where(a => entry.SkillIds?.Contains(a.Id) == true).ToArray();
        if (skills.Length > 0)
        {
            ImGui.Spacing();
            DrawSectionHeading("Skills & Spells");
            foreach (var ability in skills) DrawClassAbility(ability);
        }
        if (selectionLimit is { } limit)
        {
            ImGui.Separator();
            var chosen = classChoices.Contains(entry.Id);
            var label = chosen ? "Deselect class" : "Select class";
            var size = ImGui.CalcTextSize(label).X + font * 2;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - size - font));
            ImGui.BeginDisabled(!chosen && classChoices.Count >= limit);
            if (UiPanels.TintedButton(label, new(size, ImGui.GetFrameHeight() * 1.2f), new(.35f, .28f, .16f, 1)))
            {
                if (chosen) classChoices.Remove(entry.Id);
                else classChoices.Add(entry.Id);
            }
            ImGui.EndDisabled();
        }
        ImGui.PopID();
        EndContentCard();
    }

    private static void ClassFact(string label, string value)
    {
        var available = ImGui.GetContentRegionAvail().X;
        var end = ImGui.GetCursorPosX() + available - ImGui.CalcTextSize(value).X;
        Wrapped(label);
        if (value.Length == 0) return;
        if (ImGui.CalcTextSize(label).X + ImGui.CalcTextSize(value).X + ImGui.GetStyle().ItemSpacing.X < available)
            ImGui.SameLine(end);
        Wrapped(value);
    }

    private static void DrawClassAbility(CombatSkill ability)
    {
        ImGui.PushID(ability.Id.ToString());
        var cost = ability.AlwaysActive ? "Always active" : $"{ability.ApCost} AP";
        var type = ability.Kind == "spell" ? "Spell" : "Skill";
        var font = ImGui.GetFontSize();
        var width = ImGui.GetContentRegionAvail().X - font;
        var costWidth = Math.Max(ImGui.CalcTextSize(cost).X, ImGui.CalcTextSize("99 AP").X);
        var meta = costWidth + ImGui.CalcTextSize("Spell").X + font * 2 + ImGui.GetStyle().ItemSpacing.X;
        var compact = width < meta;
        var stacked = width - meta < ImGui.CalcTextSize(ability.Name).X + font * 3;
        var pos = ImGui.GetCursorPos();
        var expandable = !string.IsNullOrWhiteSpace(ability.Description);
        var storage = ImGui.GetStateStorage();
        var key = ImGui.GetID("Expanded");
        var open = expandable && storage.GetBool(key);
        var height = ImGui.CalcTextSize(ability.Name, false, Math.Max(font, width - font * 2)).Y
            + (compact ? 2 : stacked ? 1 : 0) * ImGui.GetTextLineHeightWithSpacing() + font * .6f;
        if (expandable)
        {
            if (ImGui.Selectable("##Ability", open, ImGuiSelectableFlags.None, new(width, height)))
                storage.SetBool(key, open = !open);
            ImGui.SetCursorPos(pos);
        }
        ImGui.SetCursorPosY(pos.Y + font * .25f);
        UiIcons.Draw(SkillIcons.Resolve(ability.Icon));
        ImGui.SameLine();
        Wrapped(ability.Name);
        if (stacked) ImGui.SetCursorPosX(pos.X);
        else ImGui.SameLine(pos.X + width - meta);
        ImGui.TextDisabled(type);
        if (!compact) ImGui.SameLine(pos.X + width - costWidth - font * 2);
        ImGui.TextColored(InventoryGold, cost);
        if (expandable && !compact)
        {
            ImGui.SameLine(pos.X + width - font);
            UiIcons.Draw(open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight);
        }
        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), pos.Y + height));
        if (open) Wrapped(ability.Description);
        ImGui.Separator();
        ImGui.PopID();
    }

    private (string Text, bool Muted)[] ClassDetails(SeasonClass c)
    {
        var rows = new List<(string, bool)>();
        if (!string.IsNullOrWhiteSpace(c.Description)) rows.Add((c.Description, false));
        if (c.Grants.Length > 0) rows.Add((string.Join(" · ", c.Grants.Select(g => ClassResource(c, g))), true));
        if (c.DownedBehavior == "stay_standing") rows.Add(("Stay Standing · Once per week", true));
        if (c.PotionSlots > 0) rows.Add(($"{c.PotionSlots} potion {(c.PotionSlots == 1 ? "slot" : "slots")}", true));
        if (c.MovementModifier != 0) rows.Add(($"Movement {Signed(c.MovementModifier)}", true));
        if (c.WeaponProficiencies is { Length: > 0 } types)
            rows.Add(($"Weapon proficiency · {string.Join(", ", types)}", false));
        var abilities = (classState?.Abilities ?? []).Where(skill => c.SkillIds?.Contains(skill.Id) == true);
        foreach (var kind in abilities.GroupBy(skill => skill.Kind == "spell" ? "Spells" : "Skills"))
        {
            var names = string.Join(" · ", kind.Select(skill => skill.Name));
            rows.Add(($"{kind.Key}: {names}", false));
        }
        return rows.ToArray();
    }

    private void DrawClassSelection(ClassSelection state)
    {
        if (community is not { } season) return;
        ImGui.TextUnformatted($"{classChoices.Count} / {state.Policy.Slots} class slots selected");
        if (state.FreeCorrection) Wrapped("The owner changed the class options. You can correct your selection for free.");
        var available = SelectableClasses(state);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * .64f);
        ImGui.InputTextWithHint("##ClassSearch", "Search classes, abilities, crafting or weapons", ref classSearch, 128);
        ImGui.SameLine();
        ImGui.Checkbox("Selected only", ref chosenClassesOnly);
        var query = classSearch.Trim();
        var shown = available.Where(c => (!chosenClassesOnly || classChoices.Contains(c.Id)) &&
            (query.Length == 0 || c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             ClassDetails(c).Any(line => line.Text.Contains(query, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        Wrapped("Selected: " + (classChoices.Count == 0 ? "None" : string.Join(", ", available.Where(c => classChoices.Contains(c.Id)).Select(c => c.Name))));
        if (ImGui.BeginChild("AvailableClasses", new(0, Math.Max(ImGui.GetFrameHeight() * 6,
                ImGui.GetContentRegionAvail().Y - ImGui.GetFrameHeightWithSpacing() * 3))))
        {
            if (shown.Length == 0) ImGui.TextDisabled("No matching classes.");
            var folders = classBrowserFolders;
            var now = DateTimeOffset.UtcNow;
            if (folders.Refresh.TryCollect(now, dataGeneration, out var data)) folders.Apply(data);
            if (origin is { } uri && session is { } actor)
                folders.Refresh.Start(now, dataGeneration, requests.Token, ct =>
                    client.GetAsync<EditorFolders>(uri, $"api/v2/seasons/{season.Id}/editor-folders/classes", actor.AccessToken, ct));
            if (!shown.Any(c => c.Id == viewedClass)) viewedClass = shown.FirstOrDefault()?.Id;
            if (ImGui.BeginChild("ClassTree", new(ImGui.GetContentRegionAvail().X * .34f, 0)) &&
                ImGui.BeginTable("ClassList", 1, ListRows))
            {
                DrawEditorFolderRows(folders, shown, c => c.Id, (c, branch) =>
                {
                    var name = (classChoices.Contains(c.Id) ? "[+] " : "") + c.Name.Replace("##", "# #");
                    if (SelectEditorTreeEntry(folders, branch, c.Id, name + "###" + c.Id, viewedClass == c.Id, false, false))
                        viewedClass = c.Id;
                }, searching: query.Length > 0 || chosenClassesOnly);
                ImGui.EndTable();
            }
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("ClassPreview", new(0, 0)) && shown.FirstOrDefault(c => c.Id == viewedClass) is { } entry)
            {
                DrawClassCard(entry, state.Policy.Slots);
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();
        classChoices.IntersectWith(available.Select(c => c.Id));
        var existing = state.Selected.Where(id => available.Any(c => c.Id == id)).ToArray();
        var preservesClasses = classChoices.Intersect(existing).Count() >= Math.Min(state.Policy.Slots, existing.Length);
        if (!preservesClasses) Wrapped("Use a Character Reset Potion before replacing chosen classes.");
        var canSave = preservesClasses && classChoices.Count <= state.Policy.Slots && !classChoices.SetEquals(state.Selected);
        ImGui.BeginDisabled(!canSave);
        if (ActionButton("Confirm class selection"))
            Mutate("PUT", $"api/v2/seasons/{season.Id}/classes/selection",
                new ClassSelectionEdit(state.PolicyVersion, state.SelectionVersion, classChoices.Order().ToArray(), 0));
        ImGui.EndDisabled();
    }

    private static SeasonClass[] SelectableClasses(ClassSelection selection) =>
        selection.Policy.Classes.Where(entry => selection.AvailableClassIds?.Contains(entry.Id) != false).ToArray();

    private SeasonClass DrawClassAccess(SeasonClass entry)
    {
        FieldLabel("Class access");
        var access = entry.Visibility == "group" ? 1 : entry.Visibility == "private" ? 2 : 0;
        if (ImGui.Combo("##ClassAccess", ref access, ["Global", "Group only", "Private · Tome unlock"], 3))
            entry = entry with { Visibility = access == 1 ? "group" : access == 2 ? "private" : null, GroupId = null };
        if (access != 1) return entry;
        FieldLabel("Group");
        var group = communityGroups.FirstOrDefault(item => item.Id == entry.GroupId);
        if (!ImGui.BeginCombo("##ClassAccessGroup", group?.Name ?? "Choose a group")) return entry;
        foreach (var option in communityGroups.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            if (ImGui.Selectable(option.Name + "###classGroup" + option.Id, option.Id == entry.GroupId))
                entry = entry with { GroupId = option.Id };
        ImGui.EndCombo();
        return entry;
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
            ? DrawClassAllowance("Adventuring points", bonus.Gathering) : 0;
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
        var assigned = c.SkillIds ?? [];
        DrawSectionHeading($"Skills & Spells ({assigned.Length}/{SeasonClass.MaximumSkills})");
        DrawRefreshState(skillLibraryRefresh, "Skills & Spells");
        if (skillEditor.Saved is not { } library) return c;
        foreach (var id in assigned)
        {
            var skill = library.Skills.FirstOrDefault(item => item.Id == id);
            ImGui.PushID(id.ToString());
            UiIcons.Draw(SkillIcons.Resolve(skill?.Icon ?? SkillIconIds.Spark));
            ImGui.SameLine();
            Wrapped(skill?.Name ?? "Saved ability");
            ImGui.SameLine();
            if (RowAction(FontAwesomeIcon.Times, "Remove ability", destructive: true))
                assigned = assigned.Where(existing => existing != id).ToArray();
            ImGui.PopID();
        }

        var available = library.Skills.Where(skill => !assigned.Contains(skill.Id)).ToArray();
        ImGui.BeginDisabled(assigned.Length >= SeasonClass.MaximumSkills || available.Length == 0);
        if (ImGui.Button("+ Add ability")) ImGui.OpenPopup("ClassAbilities");
        ImGui.EndDisabled();
        if (ImGui.BeginPopup("ClassAbilities"))
        {
            foreach (var skill in available)
                if (ImGui.Selectable(SkillLabel(skill) + "###Grant_" + skill.Id))
                    assigned = [.. assigned, skill.Id];
            ImGui.EndPopup();
        }
        return assigned.Length == 0 && c.SkillIds == null || assigned == c.SkillIds ? c : c with { SkillIds = assigned };
    }

    private SeasonClass DrawClassProficiencies(SeasonClass c)
    {
        DrawSectionHeading("Weapon proficiency");
        var selected = c.WeaponProficiencies ?? [];
        foreach (var type in selected)
        {
            ImGui.PushID(type);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(type);
            ImGui.SameLine();
            if (RowAction(FontAwesomeIcon.Times, "Remove proficiency", destructive: true))
                selected = selected.Where(existing => existing != type).ToArray();
            ImGui.PopID();
        }
        ImGui.BeginDisabled(selected.Length >= CombatRules.WeaponTypes.Count);
        if (ImGui.Button("+ Add proficiency")) ImGui.OpenPopup("WeaponProficiencies");
        ImGui.EndDisabled();
        if (ImGui.BeginPopup("WeaponProficiencies"))
        {
            foreach (var type in CombatRules.WeaponTypes.Where(type => !selected.Contains(type)))
                if (ImGui.Selectable(type)) selected = [.. selected, type];
            ImGui.EndPopup();
        }
        return selected.Length == 0 && c.WeaponProficiencies == null || selected == c.WeaponProficiencies
            ? c : c with { WeaponProficiencies = selected };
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

        ImGui.EndDisabled();
        if (BeginModeratorEditor("ClassEditor"))
        {
            var folders = BeginEditorFolderTree("classes", "Classes");
            if (ImGui.BeginTable("ClassRows", 2, ListRows))
            {
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ListActionsColumn();
                DrawEditorFolderRows(folders, draft.Classes.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase), row => row.Id, (row, branch) =>
                {
                    ImGui.PushID(row.Id.ToString());
                    if (SelectEditorTreeEntry(folders, branch, row.Id, row.Name.Replace("##", "# #") + "###Class_" + row.Id,
                        editingClass == row.Id, saved: state.Policy.Classes.Any(saved => saved.Id == row.Id)))
                        editingClass = row.Id;
                    ImGui.TableNextColumn();
                    if (RowAction(FontAwesomeIcon.Trash, "Delete class", destructive: true))
                    {
                        draft = draft with { Classes = draft.Classes.Where(x => x.Id != row.Id).ToArray() };
                        if (editingClass == row.Id) editingClass = null;
                    }
                    ImGui.PopID();
                });
                ImGui.EndTable();
            }
            EndEditorFolderTree(folders);
            NextModeratorEditorColumn();
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
            var index = Array.FindIndex(draft.Classes, c => c.Id == editingClass);
            if (index >= 0)
            {
                var c = draft.Classes[index];
                ImGui.PushID(c.Id.ToString("N"));
                BeginContentCard("ClassEditCard", "Class details");
                var name = c.Name;
                var description = c.Description;
                FocusTreeEntryName(c.Id);
                if (ImGui.InputText("Class name", ref name, 321)) c = c with { Name = name };
                if (ImGui.InputTextMultiline("Description", ref description, 1201, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3)))
                    c = c with { Description = description };
                DrawClassImage(c);
                ImGui.SameLine();
                DrawClassUpload(c, state.PolicyVersion, draft == state.Policy && draft.Classes[index] == c);
                c = DrawClassAccess(c);
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
                var potionSlots = c.PotionSlots;
                if (ImGui.InputInt("Potion slots", ref potionSlots))
                    c = c with { PotionSlots = Math.Clamp(potionSlots, 0, CombatEquip.MaximumPotionSlots) };
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("With multiple classes, the highest potion slot allowance applies.");
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
                var movement = c.MovementModifier;
                if (ImGui.InputInt("Movement modifier", ref movement))
                    c = c with { MovementModifier = Math.Clamp(movement, -SeasonClass.MovementModifierLimit, SeasonClass.MovementModifierLimit) };
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Adds to the season's base movement. Selected class modifiers add together.");
                DrawSectionHeading("Gameplay permissions");
                foreach (var grant in CraftingTypes.ClassGameplayGrants)
                {
                    var enabled = c.Grants.Contains(grant);
                    if (ImGui.Checkbox(ClassGrantName(grant), ref enabled))
                        c = c with { Grants = enabled ? [.. c.Grants, grant] : c.Grants.Where(g => g != grant).ToArray() };
                }
                c = DrawClassCrafting(c);
                c = DrawClassProficiencies(c);
                c = DrawClassSkills(c);
                DrawSectionHeading("Downed behavior");
                var downed = c.DownedBehavior == "stay_standing" ? 1 : 0;
                if (ImGui.Combo("Behavior", ref downed, ["Normal", "Stay Standing (once per week)"], 2))
                    c = c with { DownedBehavior = downed == 0 ? "normal" : "stay_standing" };
                if (downed == 1) ImGui.TextWrapped("The first hit that would drop you to 0 HP leaves you at 1 HP. Shared across classes.");
                EndContentCard();
                ImGui.PopID();
                if (draft.Classes[index] != c)
                {
                    var classes = draft.Classes.ToArray();
                    classes[index] = c;
                    draft = draft with { Classes = classes };
                }
            }
            ImGui.BeginDisabled(draft == state.Policy ||
                draft.Classes.Any(c => c.Visibility == "group" && !c.GroupId.HasValue || PlainText.Error(c.Name, 80) != null || PlainText.Error(c.Description, 300, multiline: true, required: false) != null));
            if (ActionButton("Save class settings"))
                Mutate("PUT", $"api/v2/seasons/{season.Id}/classes/policy", new ClassPolicyEdit(state.PolicyVersion, draft));
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            EndModeratorEditor();
        }
        classDraft = draft;
    }

}

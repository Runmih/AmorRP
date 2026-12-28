using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private sealed record Creation(string List, string Type, Guid Id, string Name, bool Saved = true)
    {
        public Guid Key { get; } = EditorFolders.CreatorKey(List, Id);
    }

    public bool CanOpenCreator => community != null && (CanOpenRecipeCreation || SeasonCapabilities.Editors.Any(CanEdit));
    private string creatorView = "creator";
    private string creatorSearch = "";
    private string creatorType = "";
    private Guid? creatorId;
    private void ResetCreator()
    {
        creatorView = "creator";
        creatorSearch = creatorType = "";
        creatorId = null;
        ClearCreatorSlot();
    }

    private bool CreatorAccess(string type) => type switch
    {
        "Class" => CanEdit("classes.edit"),
        "Effect" => CanEdit("effects.edit"),
        "Skill" => CanEdit("skills.edit"),
        "Spell" => CanEdit("spells.edit"),
        "Enemy" => CanEdit("enemies.edit"),
        "Terrain" => CanEdit("terrain.edit"),
        "Other" => CanEdit("other.edit"),
        _ => Enum.TryParse<CraftingDiscipline>(type, out var discipline) && CanDefine(discipline)
    };

    private IEnumerable<Creation> CreatorEntries()
    {
        foreach (var c in classDraft?.Classes ?? [])
            yield return new("classes", "Class", c.Id, c.Name, classState?.Policy.Classes.Any(x => x.Id == c.Id) == true);
        foreach (var a in skillEditor.Skills)
            yield return new("abilities", a.Kind == "spell" ? "Spell" : "Skill", a.Id, a.Name,
                skillEditor.Saved?.Skills.Any(x => x.Id == a.Id) == true);
        foreach (var e in statusEffects) yield return new("effects", "Effect", e.Id, e.Name);
        foreach (var e in enemyLibrary?.Entries ?? []) yield return new("enemies", "Enemy", e.Id, e.Stats.Name);
        if (terrainDraft is { } tiles)
            for (var i = 1; i < tiles.Tiles.Length; i++)
                yield return new("terrain", "Terrain", TerrainTile.FolderKey(i), tiles.Tiles[i].Name, i < savedTileCount);
        foreach (var item in definitions)
        {
            if (CraftingTypes.IsRewardItem(item.TypeId)) yield return new("other", "Other", item.Id, item.Name);
            else if (CraftingTypes.IsRecipe(item.TypeId) || item.TypeId == CraftingTypes.Tome)
            {
                var kind = Array.Find(Enum.GetValues<CraftingDiscipline>(), d => CraftingTypes.Types(d).Contains(item.TypeId)).ToString();
                if (Owner || kind == "Tomes" && CanEdit("tomes.edit") || !item.Private &&
                    (item.GroupId == null || communityGroups.Any(g => g.Id == item.GroupId && g.IsMember))
                    || creatorSlot != null && creatorSlot.Allowed.Contains(EditorFolders.CreatorKey(kind.ToLowerInvariant(), item.Id)))
                    yield return new(kind.ToLowerInvariant(), kind, item.Id, item.Name);
            }
        }
    }

    private bool CanStartCreation(string type) => type switch
    {
        "Class" => classDraft is { Classes.Length: < 32 },
        "Skill" or "Spell" => skillEditor.Saved != null && skillEditor.Skills.Count < SkillLibraryRules.MaximumSkills,
        "Effect" => statusEffectRefresh.HasLoaded,
        "Terrain" => CanAddTerrain,
        "Enemy" => enemyLibrary != null,
        _ => inventoryRefresh.HasLoaded
    };

    private void OpenCreation(string type, Guid? id)
    {
        if (!CreatorAccess(type)) return;
        ClearCreatorSlot();
        creatorType = type;
        creatorId = id;
        switch (type)
        {
            case "Terrain":
                if (id == null) AddTerrain(null);
                else terrainIndex = Enumerable.Range(1, terrainDraft!.Tiles.Length - 1).First(i => TerrainTile.FolderKey(i) == id);
                creatorId = TerrainTile.FolderKey(terrainIndex);
                break;
            case "Class":
                if (id == null && classDraft is { } draft)
                {
                    var c = new SeasonClass(Guid.NewGuid(), "New class", "", []);
                    classDraft = draft with { Classes = [.. draft.Classes, c] };
                    creatorId = c.Id;
                }
                editingClass = creatorId;
                break;
            case "Skill":
            case "Spell":
                if (id.HasValue) skillEditor.Select(id.Value);
                else skillEditor.Add(type.ToLowerInvariant());
                creatorId = skillEditor.SelectedId;
                break;
            case "Enemy":
                enemyDraftVersion = enemyLibrary!.Version;
                enemyDraft = id.HasValue ? enemyLibrary.Entries.First(x => x.Id == id)
                    : new(Guid.NewGuid(), true, new("New enemy"), new(1, 20, 0), new(1, 6, 0));
                creatorId = enemyDraft.Id;
                break;
            case "Effect":
                statusTestResult = "";
                statusDraft = id.HasValue ? statusEffects.First(e => e.Id == id)
                    : new(Guid.NewGuid(), 0, "", 300, "ac", 2, null, null);
                creatorId = statusDraft.Id;
                break;
            case "Other":
                if (id.HasValue) EditRewardItem(definitions.First(x => x.Id == id));
                else NewRewardItem();
                break;
            default:
                SetRecipeMode(Enum.Parse<CraftingDiscipline>(type));
                if (id.HasValue) SelectRecipe(definitions.First(x => x.Id == id));
                else NewRecipe();
                break;
        }
    }

    private void DrawContentCreator()
    {
        if (!CanOpenCreator) return;
        ReadStatusEffects();
        if (CreatorAccess("Class") || CreatorAccess("Skill") || CreatorAccess("Spell") ||
            CreatorAccess("Enemy") || CanDefineBlacksmith || CanEdit("tomes.edit")) ReadSkillLibrary();
        if (CreatorAccess("Enemy")) ReadEnemies();
        if (CreatorAccess("Terrain")) ReadCreatorTerrain();
        if (!BeginModeratorEditor("Creator")) return;
        if (ImGui.Button("+ Create")) ImGui.OpenPopup("NewCreation");
        if (ImGui.BeginPopup("NewCreation"))
        {
            foreach (var type in new[] { "Class", "Skill", "Spell", "Effect", "Enemy", "Terrain", "Alchemy", "Cooking", "Blacksmithing", "Tomes", "Other" })
                if (CreatorAccess(type) && ImGui.MenuItem(type, "", false, !WriteBlocked && !SeasonReadOnly && CanStartCreation(type)))
                {
                    creatorView = "creator";
                    creatorSearch = "";
                    OpenCreation(type, null);
                }
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##CreatorSearch", "Search content…", ref creatorSearch, 128);
        var picking = creatorSlot;
        if (picking != null)
        {
            if (ImGui.SmallButton("Cancel")) ClearCreatorSlot();
            ImGui.SameLine();
            ImGui.TextColored(InventoryGold, picking.Label);
        }
        var menus = new Dictionary<string, string> { ["creator"] = "Library" };
        if (CreatorAccess("Class")) menus["classes"] = "Player menu · Classes";
        if (CreatorAccess("Enemy")) menus["enemies"] = "Session menu · Enemies";
        foreach (var kind in Enum.GetValues<CraftingDiscipline>())
            if (CanDefine(kind)) menus[kind.ToString().ToLowerInvariant()] = "Crafting menu · " + kind;
        if (!menus.ContainsKey(creatorView) || picking != null) creatorView = "creator";
        if (menus.Count > 1 && picking == null)
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##CreatorView", menus[creatorView]))
            {
                foreach (var menu in menus)
                    if (ImGui.Selectable(menu.Value, creatorView == menu.Key)) creatorView = menu.Key;
                ImGui.EndCombo();
            }
        }
        var folders = BeginEditorFolderTree(creatorView, creatorView == "creator" ? "Library" : "Menu");
        Guid RowKey(Creation item) => creatorView == "creator" ? item.Key : item.Id;
        var entries = CreatorEntries().Where(x => CreatorAccess(x.Type) || picking?.Allowed.Contains(x.Key) == true)
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var current = entries.FirstOrDefault(x => x.Id == creatorId && x.Type == creatorType);
        folders.SelectedEntry = current != null ? RowKey(current) : null;
        folders.SelectedEntryName = current?.Name;
        if (ImGui.BeginTable("CreatorContents", 2, ListRows))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 7);
            bool Visible(Creation x) => creatorSearch.Length == 0 || (x.Name + " " + x.Type + (folders.Data is { } data &&
                data.Placements.TryGetValue(RowKey(x), out var parent) ? FolderNames(data, parent) : ""))
                .Contains(creatorSearch, StringComparison.OrdinalIgnoreCase);
            DrawEditorFolderRows(folders, entries.Where(x => (creatorView == "creator" || x.List == creatorView) && Visible(x)), RowKey, (x, branch) =>
            {
                ImGui.PushID(x.Key.ToString());
                var label = x.Name.Replace("##", "# #") + "###entry";
                if (picking != null)
                {
                    var ok = x.Saved && picking.Allowed.Contains(x.Key);
                    var indent = DrawFolderBranches(branch);
                    ImGui.BeginDisabled(!ok);
                    if (ImGui.Selectable((ok ? "+ " : "· ") + label) && ok) creatorChoice = x.Key;
                    if (ok)
                    {
                        DragCreatorLink(x);
                        if (x.List == "effects" && statusEffects.FirstOrDefault(e => e.Id == x.Id) is { } effect)
                            Wrapped(StatusSummary(effect));
                    }
                    else if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(x.Saved ? "Incompatible or already assigned." : "Save this entry first.");
                    ImGui.EndDisabled();
                    if (indent > 0) ImGui.Unindent(indent);
                }
                else if (SelectEditorTreeEntry(folders, branch, RowKey(x), label, current == x, x.Saved, false) && !WriteBlocked)
                    OpenCreation(x.Type, x.Id);
                ImGui.TableNextColumn();
                ImGui.TextDisabled(x.Type);
                ImGui.PopID();
            }, creatorSearch.Length > 0);
            ImGui.EndTable();
        }
        EndEditorFolderTree(folders);
        NextModeratorEditorColumn();
        creatorSlotSeen = false;
        ImGui.PushID(creatorType);
        ImGui.PushID(creatorId?.ToString() ?? "New");
        if (!CreatorAccess(creatorType)) Wrapped("Choose a creation from the library or use + Create.");
        else
        {
            if (current != null)
            {
                DrawSectionHeading(current.Name + " · " + current.Type);
                DrawCreatorReferences(current);
            }
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
            switch (creatorType)
            {
                case "Class": DrawClassPolicy(); break;
                case "Skill": case "Spell":
                    DrawSkillLibrary();
                    if (skillEditor.Selected is { } ability) creatorType = ability.Kind == "spell" ? "Spell" : "Skill";
                    break;
                case "Effect": DrawStatusEffects(); break;
                case "Enemy": DrawEnemyLibrary(); break;
                case "Terrain":
                    if (terrainDraft is { } tiles) DrawTileEditor(tiles, CombatPath + "/terrain");
                    break;
                case "Other": DrawRewardItemForm(); creatorId = editingRewardItem?.Id; break;
                default: DrawRecipeForm(); creatorId = definitionEditId; break;
            }
            ImGui.EndDisabled();
        }
        ImGui.PopID();
        ImGui.PopID();
        if (!creatorSlotSeen) ClearCreatorSlot();
        EndModeratorEditor();
    }
}

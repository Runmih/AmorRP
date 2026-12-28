using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using System.Numerics;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<TerrainLibrary> terrainRefresh = new(TimeSpan.FromSeconds(30));
    private TerrainLibrary? terrainDraft;
    private int terrainIndex = 1, boardMode, brush = 1, strokeVersion;
    private readonly Dictionary<int, int> stroke = [];
    private PlaySessionEdit? undoStroke;

    private static Vector3 TileRgb(TerrainTile tile)
    {
        var rgb = Convert.ToInt32(tile.Color, 16);
        return new Vector3(rgb >> 16, rgb >> 8 & 255, rgb & 255) / 255;
    }

    private static Vector4 TileColor(PlaySessionView room, int index) =>
        room.Palette?.ElementAtOrDefault(index) is { } tile ? new(TileRgb(tile), 1) : BoardColors.ElementAtOrDefault(index);

    private static FontAwesomeIcon TileIcon(string icon) => icon switch
    {
        "Wall" => FontAwesomeIcon.ThLarge, "Water" => FontAwesomeIcon.Water,
        "Bridge" => FontAwesomeIcon.Road, "Forest" => FontAwesomeIcon.Tree,
        "Fire" => FontAwesomeIcon.Fire, "Trap" => FontAwesomeIcon.ExclamationTriangle,
        "Stairs" => FontAwesomeIcon.LevelUpAlt, "Door" => FontAwesomeIcon.DoorOpen,
        "Skull" => FontAwesomeIcon.Skull, "Star" => FontAwesomeIcon.Star,
        "Camp" => FontAwesomeIcon.Campground, _ => FontAwesomeIcon.Square
    };

    private static void DrawTileIcon(string icon)
    {
        var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        ImGui.PushFont(UiBuilder.IconFont);
        var text = TileIcon(icon).ToIconString();
        ImGui.GetWindowDrawList().AddText(center - ImGui.CalcTextSize(text) / 2, 0xBFFFFFFF, text);
        ImGui.PopFont();
    }

    private void DrawTerrainLibrary()
    {
        if (origin is not { } uri || session is not { } actor) return;
        var path = CombatPath + "/terrain";
        var now = DateTimeOffset.UtcNow;
        if (terrainRefresh.TryCollect(now, dataGeneration, out var result) && terrainDraft == null)
        {
            terrainDraft = result;
            savedTileCount = result.Tiles.Length;
        }
        if (terrainDraft is not { } draft)
        {
            terrainRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<TerrainLibrary>(uri, path, actor.AccessToken, ct));
            DrawRefreshState(terrainRefresh, "Terrain");
            return;
        }
        ReadStatusEffects();
        ImGui.BeginDisabled(!CanAddTerrain);
        if (ImGui.Button("+ Terrain")) AddTerrain(null);
        ImGui.EndDisabled();
        if (draft != terrainDraft || !BeginModeratorEditor("TerrainEditor")) return;
        ImGui.InputTextWithHint("##SearchTerrain", "Search terrain…", ref terrainSearch, 128);
        var folders = BeginEditorFolderTree("terrain", "Terrain");
        if (ImGui.BeginTable("TerrainList", 1, ListRows))
        {
            DrawEditorFolderRows(folders, Enumerable.Range(1, draft.Tiles.Length - 1)
                .Where(i => draft.Tiles[i].Name.Contains(terrainSearch, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => draft.Tiles[i].Name), TerrainTile.FolderKey, (i, branch) =>
            {
                if (SelectEditorTreeEntry(folders, branch, TerrainTile.FolderKey(i), draft.Tiles[i].Name + "###Tile" + i,
                    terrainIndex == i, saved: i < savedTileCount)) terrainIndex = i;
            }, terrainSearch.Length > 0);
            ImGui.EndTable();
        }
        EndEditorFolderTree(folders);
        NextModeratorEditorColumn();
        if (terrainDraft == draft) DrawTileEditor(draft, path);
        EndModeratorEditor();
    }

    private string terrainSearch = "";
    private int savedTileCount;
    private bool CanAddTerrain => terrainDraft is { } d && d.Tiles.Length == savedTileCount && savedTileCount < 32;

    private void AddTerrain(Guid? folder)
    {
        if (!CanAddTerrain || terrainDraft is not { } draft) return;
        terrainIndex = draft.Tiles.Length;
        terrainSearch = "";
        terrainDraft = draft with { Tiles = [.. draft.Tiles, new("New terrain", "Star", "655431", "")], NewFolder = folder };
        if (editorFolders.TryGetValue("terrain", out var state)) state.SelectedEntry = TerrainTile.FolderKey(terrainIndex);
    }

    private void DrawTileEditor(TerrainLibrary draft, string path)
    {
        terrainIndex = Math.Clamp(terrainIndex, 1, draft.Tiles.Length - 1);
        ImGui.PushID(terrainIndex);
        var current = draft.Tiles[terrainIndex];
        var name = current.Name;
        var description = current.Description;
        var color = TileRgb(current);
        var icon = current.Icon;
        BeginContentCard("EditTerrain", "Terrain details");
        if (BeginFormColumns("Appearance", 28, .55f, 2, 1.25f, .8f))
        {
            ImGui.TableNextColumn();
            UiPanels.TintedButton("###Sample", new(ImGui.GetFrameHeight() * 1.6f), new(color, 1));
            DrawTileIcon(icon);
            ImGui.TableNextColumn();
            FieldLabel("Name");
            FocusTreeEntryName(TerrainTile.FolderKey(terrainIndex));
            ImGui.InputText("##Name", ref name, 129);
            ImGui.TableNextColumn();
            FieldLabel("Icon");
            if (ImGui.BeginCombo("##Icon", icon))
            {
                foreach (var option in TerrainLibrary.Icons)
                {
                    UiIcons.Draw(TileIcon(option));
                    ImGui.SameLine();
                    if (ImGui.Selectable(option, option == icon)) icon = option;
                }
                ImGui.EndCombo();
            }
            ImGui.TableNextColumn();
            FieldLabel("Colour");
            ImGui.ColorEdit3("##Color", ref color, ImGuiColorEditFlags.NoInputs);
            ImGui.EndTable();
        }
        FieldLabel("Description");
        ImGui.InputText("##Description", ref description, 641);
        var hex = $"{(int)Math.Round(color.X * 255):X2}{(int)Math.Round(color.Y * 255):X2}{(int)Math.Round(color.Z * 255):X2}";
        DrawSectionHeading("Tile behaviour");
        var mode = current.Mode;
        foreach (var (value, title) in new[] { ("normal", "Normal"), ("automatic", "Automatic"), ("trap", "Trap") })
        {
            if (value != "normal") UiPanels.ContinueLine(ImGui.CalcTextSize(title).X + ImGui.GetFrameHeight() + 12);
            if (ImGui.RadioButton(title, mode == value)) mode = value;
        }
        var always = current.Always;
        var start = current.TurnStart;
        var manual = current.Manual;
        var hidden = current.Hidden;
        var dice = current.Damage;
        if (mode == "automatic")
        {
            always = TileEffects("Always on", "Active while standing here. Removed on leaving.", always, true);
            start = TileEffects("Trigger at turn start", "Applies once each time a player starts their turn here.", start);
        }
        else if (mode == "trap")
        {
            Wrapped("The host controls this trap. Movement never triggers it.");
            ImGui.Checkbox("Hidden when placed", ref hidden);
            var damage = dice != null;
            ImGui.Checkbox("Enable damage roll", ref damage);
            dice = damage ? DrawEnemyDice("Trap damage", dice ?? new(2, 6, 0)) : null;
            manual = TileEffects("Trap effects", "Apply with damage or separately.", manual);
        }
        draft.Tiles[terrainIndex] = new(name, icon, hex, description, mode,
            mode == "automatic" ? always : null, mode == "automatic" ? start : null,
            mode == "trap" ? manual : null, mode == "trap" && hidden, mode == "trap" ? dice : null);
        ImGui.BeginDisabled(string.IsNullOrWhiteSpace(name) || mode == "automatic" && always?.Length is not > 0 && start?.Length is not > 0 ||
            mode == "trap" && (dice?.IsValid == false || dice == null && manual?.Length is not > 0));
        if (ActionButton("Save terrain")) Mutate("PUT", path, draft, activity: "Save terrain");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Reload")) { terrainDraft = null; terrainRefresh.Invalidate(); }
        EndContentCard();
        ImGui.PopID();
    }

    private StatusEffectReference[] TileEffects(string label, string help, StatusEffectReference[]? saved, bool continuous = false)
    {
        var links = saved ?? [];
        ImGui.PushID(label);
        BeginContentCard("TerrainTrigger", label);
        Wrapped(help);
        foreach (var link in links)
        {
            ImGui.PushID(link.Id.ToString());
            if (RowAction(FontAwesomeIcon.Trash, "Remove effect", destructive: true))
                links = links.Where(x => x != link).ToArray();
            ImGui.SameLine();
            var match = statusEffects.FirstOrDefault(e => e.Id == link.Id);
            Wrapped(match == null ? $"Saved effect · revision {link.Revision}" : match.Name +
                (match.Revision == link.Revision ? " · " + StatusSummary(match, continuous) : $" · revision {link.Revision}"));
            ImGui.PopID();
        }
        if (links.Length < 12 && ImGui.Button("+ Add effect")) ImGui.OpenPopup("TileEffects");
        if (ImGui.BeginPopup("TileEffects"))
        {
            var available = statusEffects.Where(e => TerrainTile.Allowed(e, continuous) &&
                (e.Modifier != "recover" || e.Resource is ProgressionRules.Health or ProgressionRules.AbilityPoints)
                && links.All(l => l.Id != e.Id)).ToArray();
            if (available.Length == 0) ImGui.TextDisabled("No compatible effects");
            foreach (var e in available)
                if (ImGui.Selectable(e.Name + "###" + e.Id)) links = [.. links, e.Reference()];
            ImGui.EndPopup();
        }
        EndContentCard();
        ImGui.PopID();
        return links;
    }

    private void DrawBrush(PlaySessionView room)
    {
        if (stroke.Count > 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (CanEditBoard && strokeVersion == room.BoardVersion)
            {
                var old = room.Cells.ToDictionary(c => c.Index);
                undoStroke = new("paint", room.Id, BoardVersion: strokeVersion + 1,
                    Paint: stroke.Keys.Select(i => old.GetValueOrDefault(i) ?? new(i, 0, "")).ToArray());
                ChangePlaySession(new("paint", room.Id, BoardVersion: strokeVersion,
                    Paint: stroke.Select(pair => new PlaySessionCell(pair.Key, pair.Value, "")).ToArray()), "Paint terrain");
            }
            stroke.Clear();
        }
        if (room.Palette is not { } tiles) return;
        brush = Math.Clamp(brush, 0, tiles.Length - 1);
        ImGui.TextColored(InventoryGold, brush == 0 ? "Eraser" : TerrainName(room, brush));
        if (undoStroke is { } undo && undo.BoardVersion == room.BoardVersion && undo.SessionId == room.Id)
        {
            ImGui.SameLine();
            if (ActionButton("Undo stroke")) ChangePlaySession(undo, "Undo terrain");
        }
        for (var i = 0; i < tiles.Length; i++)
        {
            UiPanels.ContinueLine(ImGui.GetFrameHeight());
            if (UiPanels.TintedButton((i == 0 ? "×" : "") + "###Brush" + i, new(ImGui.GetFrameHeight()), TileColor(room, i))) brush = i;
            if (i > 0) DrawTileIcon(tiles[i].Icon);
            if (i == brush) ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.GetColorU32(InventoryGold), 3);
            if (ImGui.IsItemHovered()) UiTooltip.Show(i == 0 ? "Erase terrain" : TerrainName(room, i) + " · " + tiles[i].Description);
        }
    }
}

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
        if (terrainRefresh.TryCollect(now, dataGeneration, out var result)) terrainDraft ??= result;
        if (terrainDraft is not { } draft)
        {
            terrainRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<TerrainLibrary>(uri, path, actor.AccessToken, ct));
            DrawRefreshState(terrainRefresh, "Terrain");
            return;
        }
        DrawSectionHeading("Terrain palette");
        terrainIndex = Math.Clamp(terrainIndex, 1, draft.Tiles.Length - 1);
        for (var i = 1; i < draft.Tiles.Length; i++)
        {
            var tile = draft.Tiles[i];
            UiPanels.ContinueLine(ImGui.GetFrameHeight());
            if (UiPanels.TintedButton("###Tile" + i, new(ImGui.GetFrameHeight()), new(TileRgb(tile), 1))) terrainIndex = i;
            DrawTileIcon(tile.Icon);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(tile.Name);
        }
        if (draft.Tiles.Length < 32 && ImGui.Button("+ Add terrain"))
        {
            terrainIndex = draft.Tiles.Length;
            terrainDraft = draft with { Tiles = [.. draft.Tiles, new("New terrain", "Star", "655431", "")] };
            return;
        }
        var current = draft.Tiles[terrainIndex];
        var name = current.Name;
        var description = current.Description;
        var color = TileRgb(current);
        var icon = current.Icon;
        BeginContentCard("EditTerrain", "Terrain details");
        ImGui.InputText("Name", ref name, 129);
        ImGui.InputText("Description", ref description, 641);
        ImGui.ColorEdit3("Color", ref color);
        if (ImGui.BeginCombo("Icon", icon))
        {
            foreach (var option in TerrainLibrary.Icons)
            {
                UiIcons.Draw(TileIcon(option));
                ImGui.SameLine();
                if (ImGui.Selectable(option, option == icon)) icon = option;
            }
            ImGui.EndCombo();
        }
        var hex = $"{(int)Math.Round(color.X * 255):X2}{(int)Math.Round(color.Y * 255):X2}{(int)Math.Round(color.Z * 255):X2}";
        draft.Tiles[terrainIndex] = new(name, icon, hex, description);
        if (ActionButton("Save terrain")) Mutate("PUT", path, draft, activity: "Save terrain");
        ImGui.SameLine();
        if (ImGui.Button("Reload")) { terrainDraft = null; terrainRefresh.Invalidate(); }
        EndContentCard();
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
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(i == 0 ? "Erase terrain" : TerrainName(room, i) + " · " + tiles[i].Description);
        }
    }
}

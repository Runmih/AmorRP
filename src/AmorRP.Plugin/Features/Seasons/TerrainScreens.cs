using System.Numerics;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Features.Terrain;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using static AmorRP.Plugin.Features.Terrain.TerrainAppearance;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<TerrainLibrary> terrainRefresh = new(TimeSpan.FromSeconds(30));
    private readonly TerrainDraft terrain = new();

    private void ResetTerrainLibrary()
    {
        terrain.Clear();
        terrainRefresh.Reset();
    }

    private void AcceptTerrainLibrary(TerrainLibrary saved)
    {
        terrain.Adopt(saved);
        if (editorFolders.TryGetValue("terrain", out var folders)) folders.Refresh.Invalidate();
        terrainRefresh.Invalidate();
    }

    private void ReadCreatorTerrain()
    {
        if (origin is not { } uri || session is not { } actor) return;
        var path = CombatPath + "/terrain";
        var now = DateTimeOffset.UtcNow;
        if (terrainRefresh.TryCollect(now, dataGeneration, out var result) && !terrain.Loaded)
            terrain.Adopt(result);
        if (terrain.Loaded) return;
        terrainRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<TerrainLibrary>(uri, path, actor.AccessToken, ct));
        DrawRefreshState(terrainRefresh, "Terrain");
    }

    private void AddTerrain(Guid? folder)
    {
        if (terrain.Add(folder) && editorFolders.TryGetValue("terrain", out var state))
            state.SelectedEntry = terrain.SelectedId;
    }

    private void DrawTileEditor()
    {
        if (!terrain.Loaded) return;
        var editor = new TerrainEditor(statusEffects, CreatorEffect, StatusSummary, FocusTreeEntryName);
        switch (editor.Draw(terrain))
        {
            case TerrainAction.Save:
                Mutate("PUT", CombatPath + "/terrain", terrain.Snapshot(), activity: "Save terrain");
                break;
            case TerrainAction.Reload:
                terrain.Clear(keepSelection: true);
                terrainRefresh.Invalidate();
                break;
        }
    }

    private int boardMode, brush = 1, strokeVersion;
    private readonly Dictionary<int, int> stroke = [];
    private PlaySessionEdit? undoStroke;

    private static Vector4 TileColor(PlaySessionView room, int index) =>
        room.Palette?.ElementAtOrDefault(index) is { } tile ? new(TileRgb(tile), 1) : BoardColors.ElementAtOrDefault(index);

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

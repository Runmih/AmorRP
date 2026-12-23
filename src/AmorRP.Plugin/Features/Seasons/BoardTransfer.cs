using System.Text.Json;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private Guid transferRoom;
    private int transferVersion;
    private BoardTemplate? pendingBoard;
    private string[]? legendDraft;
    private string transferMessage = "";
    private const string MapPrefix = "AmorBoard1:";

    private static string TerrainName(PlaySessionView room, int index) =>
        room.TerrainLabels?.ElementAtOrDefault(index) is { Length: > 0 } label ? label : BoardColorNames[index];

    private static void DrawTerrainLegend(PlaySessionView room)
    {
        if (room.TerrainLabels == null) return;
        for (var i = 1; i < BoardColors.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(room.TerrainLabels.ElementAtOrDefault(i))) continue;
            var name = TerrainName(room, i);
            UiPanels.ContinueLine(ImGui.GetFrameHeight() + ImGui.CalcTextSize(name).X + ImGui.GetStyle().ItemSpacing.X);
            ImGui.ColorButton($"##Key{i}", BoardColors[i], ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop);
            ImGui.SameLine();
            ImGui.TextUnformatted(name);
        }
    }

    private void DrawBoardTransfer(PlaySessionView room)
    {
        if (transferRoom != room.Id || transferVersion != room.BoardVersion)
        {
            transferRoom = room.Id;
            transferVersion = room.BoardVersion;
            pendingBoard = null;
            legendDraft = null;
            transferMessage = "";
        }
        BoardTemplate Current() => new(room.Layout, room.Cells, room.TerrainLabels?.ToArray() ?? BoardColorNames.Select(_ => "").ToArray());
        void Apply(BoardTemplate board) =>
            ChangePlaySession(new("template", room.Id, BoardVersion: transferVersion, Template: board), "Update board terrain");
        ImGui.BeginDisabled(!CanEditBoard);
        if (ImGui.Button("Copy board"))
        {
            ImGui.SetClipboardText(MapPrefix + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(Current())));
            transferMessage = "Board copied without pawns or session notes.";
        }
        ImGui.SameLine();
        if (ImGui.Button("Paste board"))
        {
            legendDraft = null;
            pendingBoard = null;
            var value = ImGui.GetClipboardText()?.Trim() ?? "";
            transferMessage = "Invalid board code.";
            if (value.Length <= 300000 && value.StartsWith(MapPrefix, StringComparison.Ordinal))
            {
                try
                {
                    var board = JsonSerializer.Deserialize<BoardTemplate>(Convert.FromBase64String(value[MapPrefix.Length..]));
                    if (board is { Layout: { Columns: >= PlaySessionEdit.MinimumGridSize and <= PlaySessionEdit.MaximumGridSize,
                        RowCount: >= PlaySessionEdit.MinimumGridSize and <= PlaySessionEdit.MaximumGridSize,
                        CellSize: >= PlaySessionEdit.MinimumCellSize and <= PlaySessionEdit.MaximumCellSize },
                        Cells: not null, Labels.Length: PlaySessionEdit.ColorCount } && board.Cells.Length <= board.Layout.CellCount)
                    {
                        pendingBoard = board;
                        transferMessage = "";
                    }
                }
                catch (Exception ex) when (ex is FormatException or JsonException) { }
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Label terrain"))
        {
            legendDraft = Current().Labels;
            pendingBoard = null;
            transferMessage = "";
        }
        if (transferMessage.Length > 0) Wrapped(transferMessage);
        if (pendingBoard is { } map)
        {
            Wrapped($"Replace terrain and cell notes with {map.Layout.Columns} x {map.Layout.RowCount}, {map.Layout.CellSize}px, {map.Cells.Length} marked cells? Pawns stay in place.");
            if (ImGui.Button("Import board")) Apply(map);
            ImGui.SameLine();
            if (ImGui.Button("Cancel import")) pendingBoard = null;
        }
        if (legendDraft is { } draft)
        {
            for (var i = 1; i < draft.Length; i++)
            {
                ImGui.ColorButton($"##Swatch{i}", BoardColors[i], ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop);
                ImGui.SameLine();
                ImGui.InputTextWithHint($"##TerrainName{i}", BoardColorNames[i], ref draft[i], 33);
            }
            if (ImGui.Button("Save labels")) Apply(Current() with { Labels = draft });
            ImGui.SameLine();
            if (ImGui.Button("Cancel labels")) legendDraft = null;
        }
        ImGui.EndDisabled();
    }
}

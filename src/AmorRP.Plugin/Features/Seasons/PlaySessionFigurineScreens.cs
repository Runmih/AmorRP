using System.Numerics;
using System.Runtime.InteropServices;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string BoardDragType = "AmorRP_SessionBoard";
    private enum BoardTool { MovePawn, PlayerPawn, EnemyPawn, Terrain }
    private readonly record struct BoardDrag(Guid Room, int BoardVersion, BoardTool Tool, Guid Id = default, int Version = 0, int Color = 0);
    private PlaySessionFigurine? boardFigurineDraft;
    private string figurineLabel = "";

    private bool CanControlFigurine(PlaySessionFigurine figure, bool host) =>
        session != null && (host || figure.OwnerId == session.Character.Id);

    private static void DrawFigurine(PlaySessionFigurine figure, float cellSize, bool selected = false)
    {
        var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        var radius = cellSize * .42f;
        var draw = ImGui.GetWindowDrawList();
        var enemy = figure.OwnerId == null;
        var fill = ImGui.GetColorU32(enemy ? new Vector4(.48f, .15f, .18f, 1) : new Vector4(.15f, .32f, .52f, 1));
        var rim = ImGui.GetColorU32(enemy ? SessionEnemyOutline : SessionPlayerOutline);
        if (selected)
        {
            var edge = new Vector2(cellSize / 2 - 1);
            draw.AddRect(center - edge, center + edge, ImGui.GetColorU32(InventoryGold), 3, ImDrawFlags.None, 2);
        }

        if (enemy)
        {
            var a = center - new Vector2(0, radius);
            var b = center + new Vector2(radius, 0);
            var c = center + new Vector2(0, radius);
            var d = center - new Vector2(radius, 0);
            draw.AddQuadFilled(a, b, c, d, fill);
            draw.AddQuad(a, b, c, d, rim, 1);
        }
        else
        {
            draw.AddCircleFilled(center, radius, fill);
            draw.AddCircle(center, radius, rim, 0, 1);
        }
        var textSize = ImGui.CalcTextSize(figure.Label);
        var scale = Math.Min(1, Math.Min(radius * (enemy ? 1.55f : 1.85f) / Math.Max(1, textSize.X), radius / Math.Max(1, textSize.Y)));
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * scale, center - textSize * scale / 2,
            ImGui.GetColorU32(ImGuiCol.Text), figure.Label);
    }

    private bool CanEditBoard => !WriteBlocked && !SeasonGameplayUnavailable && !Busy;

    private void DrawBoardTools(PlaySessionView room, bool host)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(InventoryGold, "Pawns");
        UiPanels.ContinueLine(RowActionWidth);
        ImGui.BeginDisabled(room.Encounter != null || !CanEditBoard || (room.Figurines ?? []).Any(item => item.OwnerId == session?.Character.Id));
        RowAction(FontAwesomeIcon.User, "PlayerPawn", active: true, tooltip: "Drag your pawn onto the board");
        SendBoardTool(new(room.Id, room.BoardVersion, BoardTool.PlayerPawn), "Your pawn");
        ImGui.EndDisabled();
        if (!host) return;

        UiPanels.ContinueLine(RowActionWidth);
        var designId = DrawSpawnPicker();
        ImGui.SameLine();
        ImGui.BeginDisabled(!CanEditBoard);
        RowAction(FontAwesomeIcon.Skull, "EnemyPawn", active: true, tooltip: "Drag an enemy pawn onto the board");
        SendBoardTool(new(room.Id, room.BoardVersion, BoardTool.EnemyPawn, designId ?? Guid.Empty), "Enemy pawn");

        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var size = ImGui.GetFrameHeight();
        var labelWidth = ImGui.CalcTextSize("Terrain").X;
        if (UiPanels.FitsOnLine(labelWidth + size + spacing * 2))
        {
            ImGui.SameLine();
            ImGuiP.SeparatorEx(ImGuiSeparatorFlags.Vertical);
            ImGui.SameLine();
        }
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(InventoryGold, "Terrain");
        for (var color = 0; color < BoardColors.Length; color++)
        {
            UiPanels.ContinueLine(size);
            ImGui.PushID(color);
            UiPanels.TintedButton(color == 0 ? "×###Terrain" : "##Terrain", new(size), BoardColors[color]);
            var name = color == 0 ? "Clear terrain color" : TerrainName(room, color);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(name);
            SendBoardTool(new(room.Id, room.BoardVersion, BoardTool.Terrain, Color: color), name);
            ImGui.PopID();
        }
        ImGui.EndDisabled();
    }

    private static void SetBoardPayload(BoardDrag data) =>
        ImGui.SetDragDropPayload(BoardDragType, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref data, 1)));

    private static void SendBoardTool(BoardDrag data, string preview)
    {
        if (!ImGui.BeginDragDropSource()) return;
        SetBoardPayload(data);
        ImGui.TextUnformatted(preview);
        ImGui.EndDragDropSource();
    }

    private void DrawFigurineDrag(PlaySessionView room, PlaySessionFigurine figure, bool host)
    {
        if (!host && room.Encounter is { } battle && battle.Current.Pawn != figure.Id) return;
        if (!CanEditBoard || !CanControlFigurine(figure, host) || !ImGui.BeginDragDropSource()) return;
        SetBoardPayload(new(room.Id, room.BoardVersion, BoardTool.MovePawn, figure.Id, figure.Version));
        var previewSize = ImGui.GetFrameHeight() * 1.8f;
        ImGui.Dummy(new Vector2(previewSize));
        DrawFigurine(figure, previewSize);
        ImGui.EndDragDropSource();
    }

    private unsafe void AcceptBoardDrop(PlaySessionView room, int index, PlaySessionCell? cell, PlaySessionFigurine? figure, bool host)
    {
        if (!CanEditBoard || !ImGui.BeginDragDropTarget()) return;
        var payload = ImGui.AcceptDragDropPayload(BoardDragType);
        if (!payload.IsNull && payload.IsDelivery() && payload.DataSize == sizeof(BoardDrag))
        {
            var drop = *(BoardDrag*)payload.Data;
            if (drop.Room == room.Id && drop.BoardVersion == room.BoardVersion)
            {
                switch (drop.Tool)
                {
                    case BoardTool.MovePawn when figure == null:
                        ChangePlaySession(new("move_figurine", room.Id, BoardVersion: room.BoardVersion, Figurine: new(drop.Id, index, Version: drop.Version), TurnId: room.Encounter?.TurnId), "Move pawn");
                        break;
                    case BoardTool.PlayerPawn when figure == null:
                    case BoardTool.EnemyPawn when figure == null && host:
                        var enemy = drop.Tool == BoardTool.EnemyPawn;
                        ChangePlaySession(new("place_figurine", room.Id, BoardVersion: room.BoardVersion, Figurine: new(Index: index, Enemy: enemy, DesignId: enemy && drop.Id != Guid.Empty ? drop.Id : null)),
                            enemy ? "Place enemy pawn" : "Place your pawn");
                        break;
                    case BoardTool.Terrain when host && drop.Color != (cell?.Color ?? 0):
                        ChangePlaySession(new("cell", room.Id, Cell: new(index, drop.Color, cell?.Text ?? ""), BoardVersion: room.BoardVersion), "Place terrain");
                        break;
                }
            }
        }
        ImGui.EndDragDropTarget();
    }

    private void DrawFigurineOptions(PlaySessionView room, PlaySessionFigurine? figure, bool host)
    {
        if (figure?.Id != boardFigurineDraft?.Id || figure?.Version != boardFigurineDraft?.Version)
        {
            ImGui.TextDisabled("The pawn changed. Reopen this square.");
            return;
        }
        if (figure is not { } item || !CanControlFigurine(item, host)) return;

        ImGui.TextUnformatted(item.OwnerId == null ? "Enemy pawn" : "Player pawn");
        if (host && item.Enemy != null && ImGui.Button("Control enemy"))
        {
            OpenEnemyControls(item);
            ImGui.CloseCurrentPopup();
        }
        ImGui.InputTextWithHint("##FigurineLabel", "Short label (optional)", ref figurineLabel, 21);
        ImGui.BeginDisabled(item.Label == figurineLabel.Trim()
            || PlainText.Error(figurineLabel.Trim(), PlaySessionEdit.MaximumFigurineLabel, required: false) != null);
        if (ActionButton("Save label"))
            SubmitFigurine(room, "label_figurine", new(Id: item.Id, Label: figurineLabel, Version: item.Version), "Label pawn");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ActionButton("Remove pawn"))
            SubmitFigurine(room, "remove_figurine", new(Id: item.Id, Version: item.Version), "Remove pawn");
        ImGui.Separator();
    }

    private void SubmitFigurine(PlaySessionView room, string kind, PlaySessionFigurineEdit edit, string activity)
    {
        ChangePlaySession(new(kind, room.Id, Figurine: edit), activity);
        ImGui.CloseCurrentPopup();
    }
}

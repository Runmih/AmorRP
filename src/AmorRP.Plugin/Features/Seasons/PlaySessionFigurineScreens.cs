using System.Numerics;
using System.Runtime.InteropServices;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string FigurineDragType = "AmorRP_Figurine";
    private readonly record struct FigurineDrag(Guid Room, Guid Id, int Version);
    private PlaySessionFigurine? boardFigurineDraft;
    private string figurineLabel = "";

    private bool CanControlFigurine(PlaySessionFigurine figure, bool host) =>
        session != null && (host || figure.OwnerId == session.Character.Id);

    private static void DrawFigurine(PlaySessionFigurine figure, float cellSize)
    {
        var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        var radius = cellSize * .42f;
        var draw = ImGui.GetWindowDrawList();
        var enemy = figure.OwnerId == null;
        var fill = ImGui.GetColorU32(enemy ? new Vector4(.48f, .15f, .18f, 1) : new Vector4(.15f, .32f, .52f, 1));
        var rim = ImGui.GetColorU32(enemy ? new Vector4(.96f, .57f, .60f, 1) : new Vector4(.53f, .76f, .98f, 1));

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

    private void DrawFigurineDrag(PlaySessionView room, PlaySessionFigurine? figure, int target, bool host)
    {
        if (WriteBlocked || SeasonReadOnly) return;
        if (figure != null)
        {
            if (!CanControlFigurine(figure, host) || !ImGui.BeginDragDropSource()) return;
            var data = new FigurineDrag(room.Id, figure.Id, figure.Version);
            ImGui.SetDragDropPayload(FigurineDragType, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref data, 1)));
            var previewSize = ImGui.GetFrameHeight() * 1.8f;
            ImGui.Dummy(new Vector2(previewSize));
            DrawFigurine(figure, previewSize);
            ImGui.EndDragDropSource();
            return;
        }
        AcceptFigurineDrop(room, target);
    }

    private unsafe void AcceptFigurineDrop(PlaySessionView room, int target)
    {
        if (!ImGui.BeginDragDropTarget()) return;
        var payload = ImGui.AcceptDragDropPayload(FigurineDragType);
        if (!payload.IsNull && payload.IsDelivery() && payload.DataSize == sizeof(FigurineDrag))
        {
            var move = *(FigurineDrag*)payload.Data;
            if (move.Room == room.Id)
                ChangePlaySession(new("move_figurine", room.Id, Figurine: new(move.Id, target, Version: move.Version)), "Move figurine");
        }
        ImGui.EndDragDropTarget();
    }

    private void DrawFigurineOptions(PlaySessionView room, PlaySessionFigurine? figure, bool host)
    {
        if (figure != boardFigurineDraft)
        {
            ImGui.TextDisabled("The figurine changed. Reopen this square.");
            return;
        }

        var placePlayer = figure == null && session != null && !(room.Figurines ?? []).Any(item => item.OwnerId == session.Character.Id);
        if (figure is { } current)
        {
            ImGui.TextUnformatted(current.OwnerId == null ? "Enemy figurine" : "Player figurine");
            if (!CanControlFigurine(current, host)) return;
        }
        else if (!placePlayer && !host) return;

        ImGui.InputTextWithHint("##FigurineLabel", "Short label (optional)", ref figurineLabel, 21);
        ImGui.BeginDisabled(PlainText.Error(figurineLabel.Trim(), PlaySessionEdit.MaximumFigurineLabel, required: false) != null);
        if (figure is { } item)
        {
            ImGui.BeginDisabled(item.Label == figurineLabel.Trim());
            if (ActionButton("Save label"))
                SubmitFigurine(room, "label_figurine", new(Id: item.Id, Label: figurineLabel, Version: item.Version), "Label figurine");
            ImGui.EndDisabled();
        }
        else
        {
            if (placePlayer && ActionButton("Place my figurine"))
                SubmitFigurine(room, "place_figurine", new(Index: boardIndex, Label: figurineLabel), "Place player figurine");
            if (host)
            {
                if (placePlayer) ImGui.SameLine();
                if (ActionButton("Place enemy"))
                    SubmitFigurine(room, "place_figurine", new(Index: boardIndex, Label: figurineLabel, Enemy: true), "Place enemy figurine");
            }
        }
        ImGui.EndDisabled();
        if (figure is { } occupied)
        {
            ImGui.SameLine();
            if (ActionButton("Remove figurine"))
                SubmitFigurine(room, "remove_figurine", new(Id: occupied.Id, Version: occupied.Version), "Remove figurine");
        }
        ImGui.Separator();
    }

    private void SubmitFigurine(PlaySessionView room, string kind, PlaySessionFigurineEdit edit, string activity)
    {
        ChangePlaySession(new(kind, room.Id, Figurine: edit), activity);
        ImGui.CloseCurrentPopup();
    }
}

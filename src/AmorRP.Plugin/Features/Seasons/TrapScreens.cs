using AmorRP.Contracts.Roleplay;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private (Guid Room, int Index, int Color)? selectedTrap;
    private Guid? trapTarget;
    private bool attachTrapEffects;

    private bool DrawTrapControls(PlaySessionView room)
    {
        if (selectedTrap is not { } key || key.Room != room.Id || room.HostId != session?.Character.Id ||
            room.Cells.FirstOrDefault(c => c.Index == key.Index && c.Color == key.Color) is not { } cell ||
            room.Palette?.ElementAtOrDefault(cell.Color) is not { Mode: "trap" } tile)
        {
            selectedTrap = null;
            return false;
        }
        void Send(string action, Guid? target = null) =>
            ChangePlaySession(new("trap", room.Id, BoardVersion: room.BoardVersion,
                Trap: new(cell.Index, action, target, attachTrapEffects)), $"Trap · {tile.Name} · {action}");

        if (ImGui.Button("Back to actions")) selectedTrap = null;
        DrawSectionHeading($"{tile.Name} · {(char)('A' + cell.Index % room.GridSize)}{1 + cell.Index / room.GridSize}");
        var visible = cell.Revealed ?? !tile.Hidden;
        ImGui.BeginDisabled(!CanEditBoard);
        if (ImGui.Checkbox("Visible to players", ref visible)) Send(visible ? "reveal" : "hide");
        if (tile.Damage is { } dice)
        {
            if (ActionButton($"Roll damage · {dice}")) Send("roll");
            ImGui.TextUnformatted(cell.LastRoll is { } roll ? $"Last roll · {roll}" : "No damage rolled yet");
        }
        DrawSectionHeading("Apply to");
        var pawns = room.Figurines ?? [];
        string Name(PlaySessionFigurine p) => p.Label + " · " + (p.Enemy?.Name ?? room.Players.FirstOrDefault(x => x.Id == p.OwnerId)?.Name);
        var chosen = pawns.FirstOrDefault(p => p.Id == trapTarget);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##TrapTarget", chosen == null ? "Choose a target" : Name(chosen)))
        {
            foreach (var p in pawns)
                if (ImGui.Selectable(Name(p) + "###" + p.Id, trapTarget == p.Id)) trapTarget = p.Id;
            ImGui.EndCombo();
        }
        var hasEffects = tile.Manual is { Length: > 0 };
        if (hasEffects)
        {
            ReadStatusEffects();
            if (tile.Damage != null) ImGui.Checkbox("Include effects with damage", ref attachTrapEffects);
            foreach (var link in tile.Manual!)
                Wrapped(statusEffects.FirstOrDefault(x => x.Id == link.Id)?.Name ?? "Attached effect");
        }
        ImGui.BeginDisabled(chosen == null);
        if (tile.Damage != null)
        {
            ImGui.BeginDisabled(cell.LastRoll == null);
            if (ActionButton($"Full · {cell.LastRoll?.ToString() ?? "—"}")) Send("full", trapTarget);
            ImGui.SameLine();
            if (ActionButton($"Half · {(cell.LastRoll / 2)?.ToString() ?? "—"}")) Send("half", trapTarget);
            ImGui.EndDisabled();
        }
        if (hasEffects && ActionButton("Apply effects only")) Send("effects", trapTarget);
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        return true;
    }
}

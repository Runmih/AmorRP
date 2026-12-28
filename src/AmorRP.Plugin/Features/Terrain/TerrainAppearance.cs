using System.Numerics;
using AmorRP.Contracts.Roleplay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Terrain;

internal static class TerrainAppearance
{
    public static Vector3 TileRgb(TerrainTile tile)
    {
        var rgb = Convert.ToInt32(tile.Color, 16);
        return new Vector3(rgb >> 16, rgb >> 8 & 255, rgb & 255) / 255;
    }

    public static FontAwesomeIcon TileIcon(string icon) => icon switch
    {
        "Wall" => FontAwesomeIcon.ThLarge, "Water" => FontAwesomeIcon.Water,
        "Bridge" => FontAwesomeIcon.Road, "Forest" => FontAwesomeIcon.Tree,
        "Fire" => FontAwesomeIcon.Fire, "Trap" => FontAwesomeIcon.ExclamationTriangle,
        "Stairs" => FontAwesomeIcon.LevelUpAlt, "Door" => FontAwesomeIcon.DoorOpen,
        "Skull" => FontAwesomeIcon.Skull, "Star" => FontAwesomeIcon.Star,
        "Camp" => FontAwesomeIcon.Campground, _ => FontAwesomeIcon.Square
    };

    public static void DrawTileIcon(string icon)
    {
        var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        ImGui.PushFont(UiBuilder.IconFont);
        var text = TileIcon(icon).ToIconString();
        ImGui.GetWindowDrawList().AddText(center - ImGui.CalcTextSize(text) / 2, 0xBFFFFFFF, text);
        ImGui.PopFont();
    }
}

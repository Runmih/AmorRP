using AmorRP.Core.Combat;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static readonly (int Minimum, string Name, string Description)[] AbilityTiers =
    [
        (CombatRules.BaseScore, "Below average", "This ability is a weak spot."),
        (10, "Commoner", "Everyday ability."),
        (12, "Trained", "Capable and practiced."),
        (14, "Veteran", "Stands out among trained people."),
        (16, "Heroic", "Exceptional even among veterans."),
        (20, "Legendary", "The kind of ability people tell stories about."),
        (24, "Godlike", "Supernatural ability.")
    ];

    private static void DrawAbilityTier(int score)
    {
        var tier = Math.Max(0, Array.FindLastIndex(AbilityTiers, entry => entry.Minimum <= score));
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        Wrapped(AbilityTiers[tier].Name);
        ImGui.PopStyleColor();
        if (!ImGui.IsItemHovered()) return;

        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetFontSize() * 29);
        ImGui.TextWrapped("Tiers describe what an ability score represents in roleplay.");
        ImGui.TextColored(InventoryGold, $"{AbilityTiers[tier].Name} · Score {score}");
        ImGui.TextWrapped(AbilityTiers[tier].Description);
        ImGui.Separator();
        for (var i = 0; i < AbilityTiers.Length; i++)
        {
            var upper = i == AbilityTiers.Length - 1 ? 30 : AbilityTiers[i + 1].Minimum - 1;
            var range = $"{AbilityTiers[i].Minimum}–{upper}";
            var line = $"{range}   {AbilityTiers[i].Name}";
            if (i == tier) ImGui.TextColored(InventoryGold, line);
            else ImGui.TextUnformatted(line);
        }
        ImGui.Separator();
        ImGui.TextWrapped($"Point buy caps new scores at {CombatRules.PointBuyMaximum}.");
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }
}

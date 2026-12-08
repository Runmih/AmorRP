using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private (Guid Season, Guid Character)? craftingLimitsTarget;
    private MemberCraftingLimits craftingLimitsDraft = new(), savedCraftingLimits = new();
    private string craftingLimitsEtag = "";

    private void DrawMemberCraftingLimits(Member target)
    {
        if (!ImGui.CollapsingHeader("Crafting limits")) return;
        var saved = target.CraftingLimits ?? new MemberCraftingLimits();
        if (craftingLimitsTarget != (community!.Id, target.Character.Id) || craftingLimitsDraft == savedCraftingLimits
            || craftingLimitsDraft == saved)
            LoadMemberCraftingLimits(target, saved);

        var stale = craftingLimitsEtag != target.Etag;
        if (stale && ImGui.Button("Reload crafting limits")) LoadMemberCraftingLimits(target, saved);
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || stale);
        var max = serviceLimits?.MaxWeeklyPotionPoints ?? 1000000;
        craftingLimitsDraft = new(
            DrawCraftingLimit("Alchemy", craftingLimitsDraft.Alchemy, max),
            DrawCraftingLimit("Cooking", craftingLimitsDraft.Cooking, max),
            DrawCraftingLimit("Gathering and Hunting", craftingLimitsDraft.Gathering, max),
            DrawCraftingLimit("Blacksmithing", craftingLimitsDraft.Blacksmithing, max));
        ImGui.BeginDisabled(craftingLimitsDraft == saved);
        if (ActionButton("Save crafting limits"))
            Mutate("PUT", $"api/v2/seasons/{community!.Id}/members/{target.Character.Id}/crafting-limits",
                craftingLimitsDraft, craftingLimitsEtag, activity: $"Save crafting limits for {target.Character.DisplayName}");
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private void LoadMemberCraftingLimits(Member target, MemberCraftingLimits limits)
    {
        craftingLimitsTarget = (community!.Id, target.Character.Id);
        craftingLimitsEtag = target.Etag;
        craftingLimitsDraft = savedCraftingLimits = limits;
    }

    private static int? DrawCraftingLimit(string label, int? value, int maximum)
    {
        ImGui.PushID(label);
        var custom = value.HasValue;
        if (ImGui.Checkbox("Override " + label, ref custom)) value = custom ? 0 : null;
        if (custom)
        {
            var points = value.GetValueOrDefault();
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
            if (ImGui.InputInt("##points", ref points)) value = Math.Clamp(points, 0, maximum);
        }
        ImGui.PopID();
        return value;
    }
}

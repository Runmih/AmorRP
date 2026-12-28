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
        var saved = target.CraftingLimits ?? new MemberCraftingLimits();
        if (craftingLimitsTarget != (community!.Id, target.Character.Id) || craftingLimitsDraft == savedCraftingLimits
            || craftingLimitsDraft == saved)
            LoadMemberCraftingLimits(target, saved);

        var stale = craftingLimitsEtag != target.Etag;
        if (stale && ImGui.Button("Reload crafting bonuses")) LoadMemberCraftingLimits(target, saved);
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || stale);
        var max = serviceLimits?.MaxWeeklyPotionPoints ?? 1000000;
        var basis = saved.Base ?? new ResourcePoints(0, 0, 0, 0, 0);
        var upgrades = saved.Permanent ?? new ResourcePoints(0, 0, 0, 0, 0);
        Wrapped("Weekly points · Base comes from classes, or the season's writing allowance. Set a moderator bonus to 0 to remove it.");
        if (ImGui.BeginTable("WeeklyBonuses", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Resource", ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableSetupColumn("Base");
            ImGui.TableSetupColumn("Permanent");
            ImGui.TableSetupColumn("Moderator");
            ImGui.TableSetupColumn("Total");
            ImGui.TableHeadersRow();
            craftingLimitsDraft = craftingLimitsDraft with
            {
                Alchemy = Row("Alchemy", basis.Alchemy, upgrades.Alchemy, craftingLimitsDraft.Alchemy),
                Cooking = Row("Cooking", basis.Cooking, upgrades.Cooking, craftingLimitsDraft.Cooking),
                Blacksmithing = Row("Blacksmithing", basis.Blacksmithing, upgrades.Blacksmithing, craftingLimitsDraft.Blacksmithing),
                Gathering = Row("Adventuring", basis.Gathering, upgrades.Gathering, craftingLimitsDraft.Gathering),
                Writing = Row("Writing", basis.Writing, 0, craftingLimitsDraft.Writing)
            };
            ImGui.EndTable();
        }
        int? Row(string label, int points, int permanent, int? bonus)
        {
            ImGui.TableNextColumn(); ImGui.TextUnformatted(label);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(points.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"+{permanent}");
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1);
            var value = bonus.GetValueOrDefault();
            if (ImGui.InputInt("##" + label, ref value, 0, 0)) bonus = Math.Clamp(value, 0, max);
            ImGui.TableNextColumn(); ImGui.TextColored(InventoryGold, ((long)points + permanent + bonus.GetValueOrDefault()).ToString());
            return bonus;
        }
        ImGui.BeginDisabled(craftingLimitsDraft == saved);
        if (ActionButton("Save crafting bonuses"))
            Mutate("PUT", $"api/v2/seasons/{community!.Id}/members/{target.Character.Id}/crafting-limits",
                craftingLimitsDraft with { Base = null, Permanent = null }, craftingLimitsEtag, activity: $"Save crafting bonuses for {target.Character.DisplayName}");
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private void LoadMemberCraftingLimits(Member target, MemberCraftingLimits limits)
    {
        craftingLimitsTarget = (community!.Id, target.Character.Id);
        craftingLimitsEtag = target.Etag;
        craftingLimitsDraft = savedCraftingLimits = limits;
    }
}

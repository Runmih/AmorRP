using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private string rewardCategory = "All", giveFilter = "";
    private string inventoryCategory = "All", inventoryFilter = "";

    private void DrawMemberItemFilters(ref string filter, ref string active)
    {
        LimitedInput("##GiveFilter", ref filter, 80, hint: "Search by item name or category…");
        foreach (var category in new[] { "All", "Alchemy", "Cooking", "Blacksmithing", "Tomes", "Other" })
        {
            if (category != "All" && Services.Ui.UiPanels.FitsOnLine(ImGui.CalcTextSize(category).X + 2 * ImGui.GetStyle().FramePadding.X))
                ImGui.SameLine();
            if (active == category) ImGui.PushStyleColor(ImGuiCol.Button, Services.Ui.PluginTheme.SelectedButton);
            var click = ImGui.Button(category);
            if (active == category) ImGui.PopStyleColor();
            if (click) active = category;
        }
    }

    private static string MemberItemCategory(string type) => type == CraftingTypes.Tome ? "Tomes" :
            CraftingTypes.IsRewardItem(type) ? "Other" : CraftingTypes.IsGear(type) ? "Blacksmithing" :
            CraftingTypes.IsCooking(type) ? "Cooking" : CraftingTypes.IsRecipe(type) ? "Alchemy" : "Other";


    private readonly BackgroundRefresh<Dictionary<Guid, long>> rewardCountRefresh = new(TimeSpan.FromSeconds(10));
    private Dictionary<Guid, long>? rewardCounts;
    private Guid rewardDefinition;
    private Guid? rewardRecipient;
    private int rewardQuantity = 1;
    private string rewardItemFilter = "";
    private bool CanGiveItemRewards => Owner || community?.MyCapabilities.Contains(ItemReward.Permission) == true;

    private void DrawItemReward(Member target)
    {
        if (rewardRecipient != target.Character.Id)
        {
            rewardCounts = null;
            rewardCountRefresh.Reset();
            rewardRecipient = target.Character.Id;
            rewardDefinition = Guid.Empty;
            rewardQuantity = 1;
        }
        var now = DateTimeOffset.UtcNow;
        if (rewardCountRefresh.TryCollect(now, dataGeneration, out var counts)) rewardCounts = counts;
        if (origin is { } uri && session is { } actor && community is { } season)
        {
            var path = $"api/v2/seasons/{season.Id}/inventory/rewards/{target.Character.Id}";
            rewardCountRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<Dictionary<Guid, long>>(uri, path, actor.AccessToken, ct));
        }
        DrawMemberItemFilters(ref giveFilter, ref rewardCategory);
        var matches = definitions.Where(x => !x.Retired && (rewardCategory == "All" || rewardCategory == MemberItemCategory(x.TypeId))
            && (x.Name + " " + MemberItemCategory(x.TypeId)).Contains(giveFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!matches.Any(x => x.Id == rewardDefinition)) rewardDefinition = Guid.Empty;
        ImGui.TextDisabled($"{matches.Length} items");
        var columns = BeginFormColumns("RewardBrowser", 25, 1.4f, 1);
        if (columns) ImGui.TableNextColumn();
        ImGui.BeginChild("RewardResults", new(0, ImGui.GetTextLineHeightWithSpacing() * 13), true);
        foreach (var entry in matches)
        {
            if (ImGui.Selectable(entry.Name.Replace("##", "# #") + "###give" + entry.Id, rewardDefinition == entry.Id))
            {
                rewardDefinition = entry.Id;
                rewardQuantity = 1;
            }
            ImGui.TextDisabled(MemberItemCategory(entry.TypeId));
            ImGui.Separator();
        }
        ImGui.EndChild();
        if (columns) ImGui.TableNextColumn();
        var selected = matches.FirstOrDefault(x => x.Id == rewardDefinition);
        if (selected == null)
        {
            ImGui.TextDisabled("Select an item.");
            if (columns) ImGui.EndTable();
            return;
        }
        Wrapped(selected.Name);
        Wrapped(selected.Description);
        if (rewardCounts != null)
        {
            var owned = rewardCounts.GetValueOrDefault(selected.Id);
            Wrapped($"Owned: {owned} · After: {owned + Math.Max(0, rewardQuantity)}");
        }
        else ImGui.TextDisabled(rewardCountRefresh.Error == null ? "Checking inventory…" : "Count unavailable");
        FieldLabel("Quantity");
        ImGui.InputInt("##RewardQuantity", ref rewardQuantity);
        var valid = rewardQuantity >= 1 && rewardQuantity <= (serviceLimits?.MaxCreationQuantity ?? 100);
        ImGui.BeginDisabled(!valid);
        if (ActionButton("Send item") && valid)
            Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/rewards",
                new ItemReward(target.Character.Id, selected.Id, selected.Revision, rewardQuantity));
        ImGui.EndDisabled();
        if (columns) ImGui.EndTable();
    }

    private Guid DrawRewardItemPicker(string id, Guid current)
    {
        var selected = definitions.FirstOrDefault(definition => definition.Id == current);
        if (!ImGui.BeginCombo(id, selected?.Name ?? "Choose an item")) return current;
        LimitedInput("##RewardItemSearch", ref rewardItemFilter, 80, hint: "Find an item…");
        foreach (var definition in definitions.Where(definition => !definition.Retired
                     && definition.Name.Contains(rewardItemFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                 .OrderBy(definition => definition.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (ImGui.Selectable(definition.Name + "###reward" + definition.Id, definition.Id == current))
            {
                current = definition.Id;
                rewardItemFilter = "";
            }
        }
        ImGui.EndCombo();
        return current;
    }
}

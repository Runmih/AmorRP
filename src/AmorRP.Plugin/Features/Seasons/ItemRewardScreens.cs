using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private Guid rewardDefinition;
    private Guid? rewardRecipient;
    private int rewardQuantity = 1;
    private string rewardItemFilter = "";
    private bool CanGiveItemRewards => Owner || community?.MyCapabilities.Contains(ItemReward.Permission) == true;

    private void DrawItemReward(Member target)
    {
        if (rewardRecipient != target.Character.Id)
        {
            rewardRecipient = target.Character.Id;
            rewardDefinition = Guid.Empty;
            rewardQuantity = 1;
        }
        DrawSectionHeading("GM item reward");
        rewardDefinition = DrawRewardItemPicker("Item to send", rewardDefinition);
        FieldLabel("Quantity");
        ImGui.InputInt("##RewardQuantity", ref rewardQuantity);
        var item = definitions.FirstOrDefault(definition => definition.Id == rewardDefinition && !definition.Retired);
        var valid = item != null && rewardQuantity >= 1 && rewardQuantity <= (serviceLimits?.MaxCreationQuantity ?? 100);
        ImGui.BeginDisabled(!valid);
        if (ActionButton("Send item") && valid)
            Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/rewards",
                new ItemReward(target.Character.Id, item!.Id, item.Revision, rewardQuantity));
        ImGui.EndDisabled();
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

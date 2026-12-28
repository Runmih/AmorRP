using AmorRP.Contracts.Seasons;
using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Features.Inventory;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private Guid? memberInventoryRequestedFor;
    private static string MemberInventoryPath(Guid seasonId, Guid memberId) =>
        $"api/v2/seasons/{seasonId}/members/{memberId}/holdings?{InventoryCompanionQuery.VisibleHoldingFilter}";

    private void LoadMemberInventory(Member target)
    {
        memberInventoryRequestedFor = target.Character.Id;
        var id = community!.Id; var token = session!.AccessToken;
        Start(async ct => {
            var page = (await LoadInspectorAsync(origin!, token, id, target.Character.Id, ct)).Page;
            return () => {
                if (community?.Id != id || memberSelection != target.Character.Id) return;
                memberHoldings = page.Items; memberInventoryFor = target.Character.Id;
            };
        }, "Reading member item summaries…");
    }
    private void DrawMemberInventory(Member target)
    {
        if (!(Owner || community!.MyCapabilities.Contains("inventory.remove"))) return;
        if (inspectorRefresh.Error != null) DrawRefreshState(inspectorRefresh, "Member items");
        if (memberInventoryRequestedFor != target.Character.Id) LoadMemberInventory(target);
        Wrapped("Item summaries only. Written contents stay private to the holder.");
        if (memberInventoryFor != target.Character.Id) { Wrapped("Waiting for this member's item summaries. Any error appears in the action/status area above."); return; }
        DrawMemberItemFilters(ref inventoryFilter, ref inventoryCategory);
        var matches = memberHoldings.Where(x => (inventoryCategory == "All" || inventoryCategory == MemberItemCategory(x.TypeId))
            && (x.Name + " " + MemberItemCategory(x.TypeId)).Contains(inventoryFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        ImGui.TextDisabled($"{matches.Length} items");
        if (!BeginFormColumns("InventoryBrowser", 25, 1, 1.2f)) return;
        ImGui.TableNextColumn();
        ImGui.BeginChild("MemberHoldings", new(0, ImGui.GetTextLineHeightWithSpacing() * 13), true);
        foreach (var row in matches)
        {
            if (ImGui.Selectable(row.Name.Replace("##", "# #") + "###holding" + row.Id, row.Id == memberHoldingSelection))
            {
                memberHoldingSelection = row.Id;
                removeQuantity = 1;
                removeItemsConfirmed = false;
                itemRemovalReason = "";
            }
            ImGui.TextDisabled($"{MemberItemCategory(row.TypeId)} · {row.Quantity} owned");
            ImGui.Separator();
        }
        ImGui.EndChild();
        ImGui.TableNextColumn();
        var item = matches.FirstOrDefault(x => x.Id == memberHoldingSelection);
        if (item == null || item.Version != confirmedHoldingVersion)
        {
            confirmedHoldingVersion = item?.Version;
            removeItemsConfirmed = false;
        }
        DrawInventoryRemoval(target, item);
        ImGui.EndTable();
    }

    private int? confirmedHoldingVersion;
    private void DrawInventoryRemoval(Member target, Holding? item)
    {
        if (item == null) { Wrapped(memberHoldingSelection.HasValue ? "The selected item is no longer in this inventory. Check the filters or select another row." : "Select the item you want to remove from the list."); return; }
        ImGui.Separator(); Wrapped($"Selected: {item.Name} · held by {target.Character.DisplayName}");
        Wrapped($"{item.Available} available · {item.Reserved} reserved");
        if (target.Status != "active") { Wrapped("This member is inactive. Their retained items cannot be changed."); return; }
        FieldLabel("Quantity to remove"); if (ImGui.InputInt("##MemberRemoveQuantity", ref removeQuantity)) removeItemsConfirmed = false;
        if (ImGui.Button("Full available stack")) { removeQuantity = item.Available; removeItemsConfirmed = false; }
        if (removeQuantity > 0 && removeQuantity <= item.Available)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"Remaining: {item.Quantity - removeQuantity}");
        }
        var quantityError = item.Available == 0 ? "All copies are reserved for trading. End that trade before removing them."
            : removeQuantity < 1 || removeQuantity > item.Available ? $"Choose between 1 and {item.Available} copies." : null;
        FieldNote("MemberRemoveQuantity", quantityError, $"Remove {removeQuantity} × {item.Name} from {target.Character.DisplayName}");
        FieldLabel("Reason for removal"); LimitedInput("##MemberRemoveReason", ref itemRemovalReason, 500, countCodeUnits: true);
        var reasonValid = !string.IsNullOrWhiteSpace(itemRemovalReason) && itemRemovalReason.Length <= 500 && !itemRemovalReason.Any(c => char.IsControl(c) && c != '\n');
        FieldNote("MemberRemoveReason", reasonValid ? null : "A reason of at most 500 characters is required.", "The reason and both characters appear in season history. No allowance is refunded.");
        ImGui.Checkbox("I confirm removal of this selected quantity", ref removeItemsConfirmed);
        ImGui.BeginDisabled(!removeItemsConfirmed || !reasonValid || quantityError != null);
        if (ActionButton("Delete selected quantity")) Mutate("PATCH", $"api/v2/seasons/{community!.Id}/members/{target.Character.Id}/holdings/{item.Id}", new HoldingChange(item.Version, item.Quantity - removeQuantity, itemRemovalReason));
        ImGui.EndDisabled();
    }
}

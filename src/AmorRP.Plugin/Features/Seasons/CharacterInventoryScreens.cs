using System.Numerics;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<CompanionInventoryRead> characterInventoryRefresh = new(TimeSpan.FromSeconds(15));
    private HoldingPage characterInventory = new([], null, "0");
    private HoldingDetails? characterInventoryDetails;
    private Guid? characterInventorySelection;
    private bool HasCharacterInventoryOverflow => characterInventory.Items.Length > InventorySlots.Capacity
        || characterInventory.NextCursor != null;

    private void ResetCharacterInventory()
    {
        characterInventoryRefresh.Reset();
        characterInventory = new([], null, "0");
        characterInventoryDetails = null;
        characterInventorySelection = null;
    }

    private void RefreshCharacterInventory()
    {
        if (origin is not { } uri || session is not { } actor || community is not { } season || !serviceCompatible) return;
        var now = DateTimeOffset.UtcNow;
        if (characterInventoryRefresh.TryCollect(now, dataGeneration, out var state))
        {
            characterInventory = state.Page;
            characterInventoryDetails = state.Details;
            if (state.Details == null) characterInventorySelection = null;
        }
        if (SessionRenewalInProgress) return;
        var limit = Math.Clamp(serviceLimits?.MaxPageSize ?? InventorySlots.Capacity, 1, InventorySlots.Capacity);
        var query = $"sort=name&limit={limit}&typeIds=" + string.Join(",", CraftingTypes.Inventory);
        var item = characterInventorySelection;
        characterInventoryRefresh.Start(now, dataGeneration, requests.Token,
            ct => LoadInventoryCompanionAsync(uri, actor.AccessToken, season.Id, query, item, InventorySlots.Capacity, ct));
    }

    private void DrawCharacterInventory(float height)
    {
        RefreshCharacterInventory();
        BeginCharacterPanel("CharacterInventory", height);
        ImGui.TextColored(InventoryGold, "Inventory");
        if (characterInventoryRefresh.HasLoaded)
        {
            var more = HasCharacterInventoryOverflow ? "+" : "";
            var count = $"{Math.Min(characterInventory.Items.Length, InventorySlots.Capacity)}{more} / {InventorySlots.Capacity}";
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(count).X));
            ImGui.TextDisabled(count);
        }
        ImGui.Separator();
        DrawRefreshState(characterInventoryRefresh, "Inventory");

        const int columns = 6;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var cell = Math.Clamp((ImGui.GetContentRegionAvail().X - gap * (columns - 1)) / columns, 1, ImGui.GetFrameHeight() * 1.7f);
        for (var index = 0; index < InventorySlots.Capacity; index++)
        {
            StartTradeCell(index, columns);
            ImGui.PushID(index);
            if (index < characterInventory.Items.Length)
            {
                var item = characterInventory.Items[index];
                var selected = characterInventorySelection == item.Id;
                if (selected) ImGui.PushStyleColor(ImGuiCol.Button, InventoryGold * new Vector4(.55f, .55f, .55f, 1));
                var clicked = DrawItemSlot(item.TypeId, item.Available, "###CharacterItem", cell);
                if (selected) ImGui.PopStyleColor();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{item.Name}\nAvailable: {item.Available}");
                if (clicked)
                {
                    characterInventorySelection = selected ? null : item.Id;
                    characterInventoryDetails = null;
                    characterInventoryRefresh.Invalidate();
                }
            }
            else
            {
                ImGui.BeginDisabled();
                ImGui.Button("##EmptyCharacterSlot", new Vector2(cell));
                ImGui.EndDisabled();
            }
            ImGui.PopID();
        }
        if (ImGui.SmallButton("Open inventory")) OpenWorkspace(WorkspaceKind.Inventory);
        if (HasCharacterInventoryOverflow) ImGui.TextDisabled("Remaining stacks are in the full inventory.");
        EndCharacterPanel();
    }

    private void DrawCharacterInventoryDetails()
    {
        if (characterInventorySelection == null) return;
        if (characterInventoryDetails is not { } details)
        {
            ImGui.TextDisabled("Loading item details…");
            return;
        }
        ImGui.Spacing();
        DrawSectionHeading("Selected item");
        var item = details.Holding;
        var potion = CraftingTypes.Alchemy.Contains(item.TypeId);
        if (CanEditLoadout && item.Available > 0 && (CraftingTypes.IsGear(item.TypeId) ||
                potion && combatSheet?.Potions is { Length: > 0 }))
        {
            if (ActionButton(potion ? "Equip potion" : "Equip gear")) EquipInventoryItem(item, potion);
            if (loadoutError.Length > 0) Wrapped(loadoutError);
        }
        var discard = DrawDetails(details);
        DrawDiscardDialog(item, discard);
    }
}

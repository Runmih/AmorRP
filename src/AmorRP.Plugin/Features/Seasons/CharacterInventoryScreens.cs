using System.Net;
using System.Numerics;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Features.Inventory;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<CharacterInventoryRead> characterInventoryRefresh = new(TimeSpan.FromSeconds(15));
    private readonly List<string?> characterInventoryCursors = [null];
    private HoldingPage characterInventory = new([], null, "0");
    private HoldingDetails? characterInventoryDetails;
    private Guid? characterInventorySelection;
    private sealed record CharacterInventoryRead(HoldingPage Page, HoldingDetails? Details);

    private void ResetCharacterInventory()
    {
        characterInventoryCursors.Clear();
        characterInventoryCursors.Add(null);
        loadoutError = "";
        ClearCharacterInventoryPage();
    }

    private void ClearCharacterInventoryPage()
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
        var item = characterInventorySelection;
        var cursor = characterInventoryCursors[^1];
        characterInventoryRefresh.Start(now, dataGeneration, requests.Token,
            ct => ReadCharacterInventoryAsync(uri, actor.AccessToken, season.Id, limit, cursor, item, ct));
    }

    private async Task<CharacterInventoryRead> ReadCharacterInventoryAsync(Uri uri, string token, Guid seasonId,
        int limit, string? cursor, Guid? selectedItem, CancellationToken ct)
    {
        var path = $"api/v2/seasons/{seasonId}/inventory";
        var query = "?backpack=true&sort=name&typeIds=" + string.Join(",", InventoryCompanionQuery.VisibleInventoryTypes);
        var rows = new List<Holding>(InventorySlots.Capacity);
        HoldingPage page;
        do
        {
            var pageSize = Math.Min(limit, InventorySlots.Capacity - rows.Count);
            var after = cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor);
            page = await client.GetAsync<HoldingPage>(uri, $"{path}{query}&limit={pageSize}{after}", token, ct);
            rows.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (rows.Count < InventorySlots.Capacity && cursor != null);

        HoldingDetails? details = null;
        if (selectedItem is { } id && rows.Any(row => row.Id == id))
        {
            try { details = await client.GetAsync<HoldingDetails>(uri, $"{path}/{id}", token, ct); }
            catch (FoundationApiException error) when (error.Status == HttpStatusCode.NotFound) { }
        }
        return new(page with { Items = rows.ToArray() }, details);
    }

    private void ApplyCharacterInventoryChange(Holding item)
    {
        characterInventory = characterInventory with { Items = characterInventory.Items
            .Where(row => row.Id != item.Id || item.Quantity > 0).Select(row => row.Id == item.Id ? item : row).ToArray() };
        if (characterInventoryDetails?.Holding.Id != item.Id) return;
        characterInventoryDetails = item.Quantity == 0 ? null : characterInventoryDetails with { Holding = item };
        if (item.Quantity == 0) characterInventorySelection = null;
    }

    private void DrawCharacterInventory(float height)
    {
        RefreshCharacterInventory();
        BeginCharacterPanel("CharacterInventory", height);
        ImGui.TextColored(InventoryGold, "Inventory");
        if (characterInventoryRefresh.HasLoaded)
        {
            var count = characterInventoryCursors.Count > 1 ? $"Overflow {characterInventoryCursors.Count - 1}"
                : $"{characterInventory.Items.Length}{(characterInventory.NextCursor != null ? "+" : "")} / {InventorySlots.Capacity}";
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(count).X));
            ImGui.TextDisabled(count);
        }
        ImGui.Separator();
        DrawRefreshState(characterInventoryRefresh, "Inventory");

        var available = ImGui.GetContentRegionAvail();
        var spacing = ImGui.GetStyle().ItemSpacing;
        var gridWidth = MathF.Floor((available.X - spacing.X) * .45f);
        if (ImGui.BeginChild("CharacterInventoryGrid", new(Math.Max(1, gridWidth), 0), false))
        {
            DrawCharacterInventoryGrid();
            DrawCharacterInventoryPages();
        }
        ImGui.EndChild();
        ImGui.SameLine();
        if (UiPanels.BeginSurface("CharacterInventoryInfo", Vector2.Zero))
        {
            DrawSectionHeading("Item information");
            DrawCharacterInventoryDetails();
            if (loadoutError.Length > 0) Wrapped(loadoutError);
        }
        UiPanels.EndSurface();
        EndCharacterPanel();
    }

    private void DrawCharacterInventoryGrid()
    {
        var available = ImGui.GetContentRegionAvail();
        var spacing = ImGui.GetStyle().ItemSpacing;
        if (characterInventoryCursors.Count > 1 || characterInventory.NextCursor != null)
            available.Y -= ImGui.GetFrameHeightWithSpacing();
        var maximumCell = MathF.Floor(ImGui.GetFrameHeight() * 1.65f);
        const int preferredColumns = 6;
        var columns = 1;
        var cell = 1f;
        for (var candidate = 2; candidate <= 10; candidate++)
        {
            var rows = (InventorySlots.Capacity + candidate - 1) / candidate;
            var width = (available.X - spacing.X * (candidate - 1)) / candidate;
            var height = (available.Y - spacing.Y * (rows - 1)) / rows;
            var size = Math.Min(maximumCell, MathF.Floor(Math.Min(width, height)));
            if (size < cell || (size == cell && candidate > preferredColumns)) continue;
            columns = candidate;
            cell = size;
        }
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
                var hovered = ImGui.IsItemHovered();
                var potion = CraftingTypes.Alchemy.Contains(item.TypeId);
                if (potion || CraftingTypes.IsGear(item.TypeId)) DrawLoadoutSource(item, potion);
                if (hovered) ImGui.SetTooltip($"{item.Name}\nAvailable: {item.Available}");
                if (clicked)
                {
                    characterInventorySelection = selected ? null : item.Id;
                    characterInventoryDetails = null;
                    loadoutError = "";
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
    }

    private void DrawCharacterInventoryPages()
    {
        var hasPrevious = characterInventoryCursors.Count > 1;
        if (hasPrevious && ImGui.SmallButton("Previous"))
        {
            characterInventoryCursors.RemoveAt(characterInventoryCursors.Count - 1);
            ClearCharacterInventoryPage();
            return;
        }
        if (characterInventory.NextCursor is not { } next) return;
        if (hasPrevious) ImGui.SameLine();
        if (ImGui.SmallButton(hasPrevious ? "Next" : "View overflow"))
        {
            characterInventoryCursors.Add(next);
            ClearCharacterInventoryPage();
        }
    }

    private void DrawCharacterInventoryDetails()
    {
        if (characterInventorySelection == null)
        {
            ImGui.TextDisabled("Select an item.");
            return;
        }
        if (characterInventoryDetails is not { } details)
        {
            if (characterInventoryRefresh.Error == null) ImGui.TextDisabled("Loading item details…");
            return;
        }
        var item = details.Holding;
        var potion = CraftingTypes.Alchemy.Contains(item.TypeId);
        if (CanEditLoadout && item.Available > 0 && (CraftingTypes.IsGear(item.TypeId) ||
                potion && combatSheet?.Potions is { Length: > 0 }))
        {
            if (ActionButton(potion ? "Equip potion" : "Equip gear")) EquipInventoryItem(item, potion);
        }
        var discard = DrawDetails(details);
        DrawDiscardDialog(item, discard);
    }
}

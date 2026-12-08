using System.Numerics;
using AmorRP.Plugin.Services.Ui;
using System.Net;
using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Features.Inventory;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Identity;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static readonly Vector4 InventoryGold = PluginTheme.Accent;
    private readonly InventoryCompanionQuery companionQuery = new();
    private readonly BackgroundRefresh<CompanionInventoryRead> companionInventoryRefresh = new(TimeSpan.FromMinutes(1));
    private HoldingPage companionHoldings = new([], null, "0");
    private HoldingDetails? companionDetails;
    private Guid? companionSelection;
    private string companionSearch = "";
    private bool companionVisible;
    private long companionViewVersion;
    private sealed record CompanionInventoryRead(HoldingPage Page, HoldingDetails? Details);

    public void SetInventoryVisible(bool visible)
    {
        if (visible && !companionVisible)
        {
            companionInventoryRefresh.Invalidate();
            myBillsRefresh.Invalidate();
            refreshNeeded = true;
        }
        companionVisible = visible;
    }

    private void ResetInventoryCompanion()
    {
        companionInventoryRefresh.Reset(); companionQuery.Reset();
        companionHoldings = new([], null, "0"); companionDetails = null;
        companionSelection = null; companionSearch = loadoutError = ""; companionViewVersion++;
    }

    private void CollectInventoryCompanion(DateTimeOffset now)
    {
        if (!companionInventoryRefresh.TryCollect(now, dataGeneration, out var state)) return;
        companionHoldings = state.Page; companionDetails = state.Details;
        if (companionSelection.HasValue && state.Details == null) companionSelection = null;
    }

    private void StartInventoryCompanion(DateTimeOffset now, Uri uri, string token, Guid communityId, CancellationToken ct)
    {
        if (!companionVisible || !companionQuery.CanLoad || Busy) return;
        var query = companionQuery.Build(); var selectedItem = companionSelection; var count = companionHoldings.Items.Length;
        companionInventoryRefresh.Start(now, dataGeneration, ct,
            c => LoadInventoryCompanionAsync(uri, token, communityId, query, selectedItem, count, c));
    }

    private async Task<CompanionInventoryRead> LoadInventoryCompanionAsync(Uri uri, string token, Guid id,
        string query, Guid? selectedItem, int requestedCount, CancellationToken ct)
    {
        var prefix = $"api/v2/seasons/{id}/inventory";
        var page = await client.GetAsync<HoldingPage>(uri, prefix + "?" + query, token, ct);
        var rows = page.Items.ToList();
        while (rows.Count < requestedCount && page.NextCursor != null)
        {
            page = await client.GetAsync<HoldingPage>(uri, prefix + "?" + query + "&cursor=" + Uri.EscapeDataString(page.NextCursor), token, ct);
            rows.AddRange(page.Items);
        }
        HoldingDetails? selectedDetails = null;
        if (selectedItem.HasValue)
        {
            try { selectedDetails = await client.GetAsync<HoldingDetails>(uri, prefix + "/" + selectedItem, token, ct); }
            catch (FoundationApiException error) when (error.Status == HttpStatusCode.NotFound) { }
        }
        return new(page with { Items = rows.ToArray() }, selectedDetails);
    }

    private void ApplyCompanionFilters()
    {
        companionQuery.Search = companionSearch;
        loadoutError = "";
        companionSelection = null; companionDetails = null; companionViewVersion++;
        companionHoldings = new([], null, "0"); companionInventoryRefresh.Reset();
    }

    private void DrawInventoryWorkspace()
    {
        ImGui.TextColored(InventoryGold, "INVENTORY");
        DrawSeasonState();
        if (community == null)
        {
            ImGui.Spacing(); DrawNoSeason();

            return;
        }

        ImGui.BeginChild("CompanionItems", System.Numerics.Vector2.Zero, false);
        DrawCompanionBrowser();
        ImGui.EndChild();
        DrawSharedDialogsOnce();
    }

    private void DrawCompanionBrowser()
    {
        if (ImGui.BeginTabBar("CompanionItemFamilies", ImGuiTabBarFlags.FittingPolicyScroll))
        {
            foreach (var section in Enum.GetValues<InventoryCompanionSection>().Where(section => section is InventoryCompanionSection.All or InventoryCompanionSection.Consumables or InventoryCompanionSection.Equipment or InventoryCompanionSection.Alchemy))
            {
                if (!ImGui.BeginTabItem(section == InventoryCompanionSection.Alchemy ? "Potions###Alchemy" : section.ToString())) continue;
                if (companionQuery.Section != section)
                { companionQuery.Section = section; companionQuery.Type = ""; ApplyCompanionFilters(); }
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        UiIcons.SearchLabel();
        ImGui.SetNextItemWidth(Math.Max(80, ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() * 1.6f));
        var entered = ImGui.InputTextWithHint("##CompanionSearch", "Search items…", ref companionSearch, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        if (entered || ImGui.IsItemDeactivatedAfterEdit()) ApplyCompanionFilters();
        ImGui.SameLine();
        if (UiIcons.ClearButton("Reset inventory filters"))
        { companionSearch = companionQuery.Type = ""; companionQuery.Sort = 0; ApplyCompanionFilters(); }

        if (ImGui.BeginTable("CompanionFilters", 2, ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1);
            var types = new[] { "" }.Concat(companionQuery.Types).ToArray();
            var names = types.Select(x => x.Length == 0 ? "All item types" : TypeName(x)).ToArray();
            var type = Math.Max(0, Array.IndexOf(types, companionQuery.Type));
            if (ImGui.Combo("##CompanionType", ref type, names, names.Length))
            { companionQuery.Type = types[type]; ApplyCompanionFilters(); }
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1);
            var sorting = companionQuery.Sort;
            if (ImGui.Combo("##CompanionSort", ref sorting, new[] { "Sort: name", "Sort: type", "Sort: category" }, 3))
            { companionQuery.Sort = sorting; ApplyCompanionFilters(); }
            ImGui.EndTable();
        }
        var potions = companionQuery.Section == InventoryCompanionSection.Alchemy;
        var gear = companionQuery.Section == InventoryCompanionSection.Equipment;
        if (!potions && !gear)
        {
            DrawCompanionContents(false, false);
            return;
        }

        if (ImGui.BeginTable("Loadout", 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("Inventory", ImGuiTableColumnFlags.WidthStretch, .56f);
            ImGui.TableSetupColumn("Equipped", ImGuiTableColumnFlags.WidthStretch, .44f);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            DrawSectionHeading(potions ? "Potion inventory" : "Gear Inventory");
            ImGui.TableNextColumn();
            DrawSectionHeading(potions ? "Equipped potions" : "Equipped Gear");
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.BeginChild("LoadoutInventory", new(0, 0), true);
            DrawCompanionContents(potions, gear);
            ImGui.EndChild();
            ImGui.TableNextColumn();
            DrawEquippedPane(potions);
            ImGui.EndTable();
        }
    }

    private void DrawCompanionContents(bool potions, bool gear)
    {
        DrawRefreshState(companionInventoryRefresh, "Inventory");
        if (!companionInventoryRefresh.HasLoaded && companionHoldings.Items.Length == 0) return;
        var available = ImGui.GetContentRegionAvail().Y;
        var listHeight = companionSelection.HasValue ? Math.Max(ImGui.GetFrameHeight() * 2, available * .48f) : 0;
        ImGui.BeginChild("CompanionItemList", new(0, listHeight), !potions && !gear);
        if (potions || gear) DrawLoadoutGrid(potions);
        else if (ImGui.BeginTable("CompanionHoldings", 3, ListRows))
        {
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Available", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Available").X);
            ImGui.TableHeadersRow();
            foreach (var item in companionHoldings.Items)
            {
                ImGui.PushID(item.Id.ToString()); ImGui.TableNextRow(); ImGui.TableNextColumn();
                if (SelectListRow(item.Name + "###CompanionHolding", companionSelection == item.Id, fullWidth: true))
                {
                    SelectCompanionHolding(item.Id);
                }
                ImGui.TableNextColumn(); DrawItemTypeIcon(item.TypeId); ImGui.SameLine(); ImGui.TextUnformatted(TypeName(item.TypeId));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(item.Available.ToString("N0"));
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (companionHoldings.Items.Length == 0)
        { ImGui.Spacing(); Wrapped("No matching items. Try another tab or clear your filters."); }
        if (companionHoldings.NextCursor != null && ActionButton("Load more items", mutation: false)) LoadMoreCompanionItems();
        ImGui.EndChild();
        var openDiscard = false;
        if (companionSelection.HasValue)
        {
            ImGui.BeginChild("CompanionItemDetails", new(0, 0), true);
            ImGui.PushItemWidth(-1);
            if (companionDetails == null) Wrapped("Loading item details…");
            openDiscard = DrawDetails(companionDetails);
            ImGui.PopItemWidth();
            ImGui.EndChild();
        }
        DrawDiscardDialog(companionDetails?.Holding, openDiscard);
    }

    private void DrawLoadoutGrid(bool potions)
    {
        var cell = ImGui.GetFrameHeight() * 1.65f;
        var columns = TradeColumns(cell);
        for (var i = 0; i < companionHoldings.Items.Length; i++)
        {
            var stack = companionHoldings.Items[i];
            StartTradeCell(i, columns);
            ImGui.PushID(stack.Id.ToString());
            var selected = companionSelection == stack.Id;
            if (selected) ImGui.PushStyleColor(ImGuiCol.Button, InventoryGold * new Vector4(.55f, .55f, .55f, 1));
            if (DrawItemSlot(stack.TypeId, stack.Available, "###PotionSlot")) SelectCompanionHolding(stack.Id);
            var hovered = ImGui.IsItemHovered();
            DrawLoadoutSource(stack, potions);
            if (selected) ImGui.PopStyleColor();
            if (hovered) ImGui.SetTooltip($"{stack.Name}\nAvailable: {stack.Available}");
            ImGui.PopID();
        }
        DrawEmptyTradeCells(companionHoldings.Items.Length, 20, columns, cell);
    }

    private void SelectCompanionHolding(Guid id)
    {
        companionSelection = companionSelection == id ? null : id;
        companionDetails = null;
        companionInventoryRefresh.Invalidate();
    }

    private void LoadMoreCompanionItems()
    {
        var query = companionQuery.Build(); var id = community!.Id; var cursor = companionHoldings.NextCursor;
        var uri = origin!; var token = session!.AccessToken;
        var viewVersion = companionViewVersion;
        companionInventoryRefresh.Invalidate();
        Start(async ct =>
        {
            var page = await client.GetAsync<HoldingPage>(uri, $"api/v2/seasons/{id}/inventory?{query}&cursor=" + Uri.EscapeDataString(cursor!), token, ct);
            return () =>
            {
                if (community?.Id != id || companionViewVersion != viewVersion || !companionQuery.CanLoad || companionQuery.Build() != query || companionHoldings.NextCursor != cursor) return;
                companionHoldings = page with { Items = companionHoldings.Items.Concat(page.Items).DistinctBy(x => x.Id).ToArray() };
            };
        }, "Loading more items…");
    }
}

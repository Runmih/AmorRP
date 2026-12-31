using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Shop;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string ShopOrderPopup = "Buy product";
    private readonly BackgroundRefresh<ShopProducts> shopRefresh = new(TimeSpan.FromSeconds(15));
    private ShopProduct[] shopProducts = [];
    private const string SlaveSettingsLabel = "Slave Settings";
    private static readonly Guid SlaveSettingsKey = EditorFolders.CreatorKey("shop.slave-settings", Guid.Empty);
    private enum ShopEditor { ResetPotion, SlaveSettings, Listing }
    private ShopEditor shopEditor;
    private string shopSearch = "";
    private Guid? shopSelection, shopGroup, shopDefinition;
    private ShopProduct? editingProduct;
    private int shopQuantity = 1, shopStock, shopBuyerLimit = 1, shopBuyer;
    private bool shopLimitedStock, shopLimitedBuyer, shopListed = true;
    private string shopPrice = "", shopReceipt = "";
    private string ShopPath => $"api/v2/seasons/{community!.Id}/shop";

    private void ClearShop()
    {
        shopRefresh.Reset();
        ClearPermits();
        shopSearch = "";
        shopEditor = ShopEditor.ResetPotion;
        shopProducts = [];
        shopSelection = shopGroup = null;
        shopQuantity = 1;
        shopReceipt = "";
        LoadShopDraft(null);
    }

    private void DrawShop(bool management = false)
    {
        var now = DateTimeOffset.UtcNow;
        if (shopRefresh.TryCollect(now, dataGeneration, out var loaded)) shopProducts = loaded.Products;
        if (origin is { } uri && session is { } actor && !SessionRenewalInProgress)
        {
            var path = ShopPath + "/products";
            shopRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<ShopProducts>(uri, path, actor.AccessToken, ct));
        }
        DrawRefreshState(shopRefresh, "Shop");
        if (shopReceipt.Length > 0) Wrapped(shopReceipt);
        if (management)
        {
            if (Owner)
            {
                DrawSectionHeading("Shop products");
                DrawShopManagement(now);
            }
            return;
        }
        ReadPermitShop();
        if (!ImGui.BeginTabBar("SeasonShopTabs")) return;
        if (ImGui.BeginTabItem("Products"))
        {
            RefreshResetPotion(now);
            DrawShopProducts();
            ImGui.EndTabItem();
        }
        if (permitShop?.Policy.Enabled == true && ImGui.BeginTabItem("Slave", permitTabRequested ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
        {
            permitTabRequested = false;
            DrawPermits();
            ImGui.EndTabItem();
        }
        if (Owner && ImGui.BeginTabItem("Manage products"))
        {
            DrawShopManagement(now);
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawShopProducts()
    {
        var listed = shopProducts.Where(x => x.Listed).ToArray();
        var count = listed.Length + (resetPotion is { Listed: true } ? 1 : 0);
        if (count == 0)
        {
            if (shopRefresh.HasLoaded && resetPotionRefresh.HasLoaded) Wrapped("No products available.");
            return;
        }

        var available = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var font = ImGui.GetFontSize();
        var columns = Math.Clamp((int)((available + gap) / (font * 20 + gap)), 1, Math.Min(3, count));
        var cardWidth = Math.Max(1, Math.Min(font * 24, (available - gap * (columns - 1)) / columns));
        var index = 0;
        if (resetPotion is { Listed: true } reset)
        {
            var details = $"Owned {reset.Owned:N0}";
            if (reset.PerCharacterLimit > 0) details += $" · Purchased this season {reset.Purchased:N0}/{reset.PerCharacterLimit:N0}";
            var atLimit = reset.PerCharacterLimit > 0 && reset.Purchased >= reset.PerCharacterLimit;
            if (DrawShopCard("ResetPotionProduct", cardWidth, FontAwesomeIcon.Flask, reset.Name ?? "Character Reset Potion",
                reset.Description,
                details, ShopPriceLabel(reset.Price), atLimit ? "Limit reached" : "Buy", atLimit))
            {
                shopReceipt = "";
                Mutate("POST", ResetPotionPath + "/purchases", new ResetPotionBuy(reset.Version));
            }
            index++;
        }

        foreach (var product in listed)
        {
            if (index % columns != 0) ImGui.SameLine();
            index++;
            var details = product.Stock is { } stock ? $"{stock:N0} in stock" : "";
            if (product.BuyerLimit is { } limit)
                details += (details.Length > 0 ? " · " : "") + $"Limit {limit:N0} per buyer";
            var validPrice = WholeUnits.TryNormalize(product.Price, out _, out var price) && price > 0;
            if (DrawShopCard(product.Id.ToString(), cardWidth, FontAwesomeIcon.ShoppingBag, product.Name, product.Description,
                details, validPrice ? ShopPriceLabel(price) : "Price unavailable", product.Stock == 0 ? "Sold out" : "Buy",
                !validPrice || product.Stock == 0))
            {
                shopSelection = product.Id;
                shopGroup = null;
                shopQuantity = 1;
                ImGui.OpenPopup(ShopOrderPopup);
            }
        }
        DrawShopOrder(listed.FirstOrDefault(product => product.Id == shopSelection));
    }

    private string ShopPriceLabel(long amount)
    {
        var currency = community!.Currency.Name;
        return $"{amount:N0} {(amount == 1 && currency == "Coins" ? "Coin" : currency)}";
    }

    private bool DrawShopCard(string id, float width, FontAwesomeIcon icon, string name, string description,
        string details, string price, string button, bool unavailable)
    {
        var padding = ImGui.GetFontSize() * .72f;
        var innerWidth = Math.Max(1, width - padding * 2 - 2);
        var style = ImGui.GetStyle();
        var gap = style.ItemSpacing;
        var buttonWidth = ImGui.CalcTextSize(button).X + style.FramePadding.X * 2;
        var priceSize = ImGui.CalcTextSize(price, false, innerWidth);
        var sharedLine = priceSize.X + gap.X + buttonWidth <= innerWidth && priceSize.Y <= ImGui.GetTextLineHeight();
        ImGui.PushFont(UiBuilder.IconFont);
        var iconSize = ImGui.CalcTextSize(icon.ToIconString());
        ImGui.PopFont();
        var titleWidth = Math.Max(1, innerWidth - iconSize.X - gap.X);
        var height = padding * 2 + Math.Max(iconSize.Y, ImGui.CalcTextSize(name, false, titleWidth).Y)
            + ImGui.GetFrameHeight() + gap.Y * 4 + 3;
        if (!sharedLine) height += priceSize.Y + style.FramePadding.Y * 2 + gap.Y;
        if (!string.IsNullOrWhiteSpace(description)) height += ImGui.CalcTextSize(description, false, innerWidth).Y + gap.Y;
        if (details.Length > 0) height += ImGui.CalcTextSize(details, false, innerWidth).Y + gap.Y;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padding));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, ImGui.GetFontSize() * .25f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(.112f, .089f, .063f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(.46f, .36f, .22f, .75f));
        var pressed = false;
        if (ImGui.BeginChild(id, new Vector2(width, height), true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
            UiIcons.Draw(icon);
            ImGui.SameLine();
            Wrapped(name);
            ImGui.PopStyleColor();
            if (!string.IsNullOrWhiteSpace(description)) Wrapped(description);
            if (details.Length > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
                Wrapped(details);
                ImGui.PopStyleColor();
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            var start = ImGui.GetCursorPosX();
            var right = start + Math.Max(0, ImGui.GetContentRegionAvail().X - buttonWidth);
            ImGui.AlignTextToFramePadding();
            ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
            Wrapped(price);
            ImGui.PopStyleColor();
            if (sharedLine) ImGui.SameLine();
            ImGui.SetCursorPosX(right);
            ImGui.BeginDisabled(unavailable);
            pressed = ActionButton(button);
            ImGui.EndDisabled();
        }
        ImGui.EndChild();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
        return pressed;
    }

    private void DrawShopOrder(ShopProduct? selected)
    {
        if (!ImGui.BeginPopupModal(ShopOrderPopup, ImGuiWindowFlags.AlwaysAutoResize)) return;
        if (selected == null)
        {
            Wrapped("This product is no longer available.");
            if (ImGui.Button("Close")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        Wrapped(selected.Name);
        var groups = selected.Buyer == "character" ? [] : communityGroups.Where(group => CanGroupAction(group, GroupCapabilities.TreasuryWithdraw))
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.Buyer != "character")
        {
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 16);
            if (ImGui.BeginCombo("Pay from", groups.FirstOrDefault(group => group.Id == shopGroup)?.Name
                ?? (selected.Buyer == "either" ? "Personal balance" : "Choose a group treasury")))
            {
                if (selected.Buyer == "either" && ImGui.Selectable("Personal balance", shopGroup == null)) shopGroup = null;
                foreach (var group in groups)
                    if (ImGui.Selectable(group.Name + "###shopBuyer" + group.Id, shopGroup == group.Id)) shopGroup = group.Id;
                ImGui.EndCombo();
            }
            if (selected.Buyer == "group" && groups.Length == 0) Wrapped("This listing requires permission to spend from a group treasury.");
        }
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
        ImGui.InputInt("Quantity", ref shopQuantity);
        var max = serviceLimits?.MaxCreationQuantity ?? 100;
        var fromGroup = selected.Buyer != "character" ? shopGroup : null;
        var validBuyer = fromGroup is { } id ? groups.Any(group => group.Id == id) : selected.Buyer != "group";
        var validQuantity = shopQuantity > 0 && shopQuantity <= max && (selected.Stock == null || shopQuantity <= selected.Stock);
        var validPrice = WholeUnits.TryNormalize(selected.Price, out _, out var unitPrice) && unitPrice > 0;
        var total = (Int128)unitPrice * shopQuantity;
        if (validQuantity && validPrice && total <= long.MaxValue) Wrapped("Total " + ShopPriceLabel((long)total));
        if (fromGroup.HasValue) Wrapped("Purchased items go to your character’s inventory.");
        ImGui.BeginDisabled(!validBuyer || !validQuantity || !validPrice || total > long.MaxValue);
        if (ActionButton("Buy"))
        {
            shopReceipt = "";
            Mutate("POST", ShopPath + "/purchases", new ShopBuy(selected.Id, selected.Version, shopQuantity, fromGroup));
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void LoadShopDraft(ShopProduct? product)
    {
        editingProduct = product;
        shopDefinition = product?.DefinitionId;
        shopPrice = product?.Price ?? "";
        shopStock = product?.Stock ?? 0;
        shopBuyerLimit = product?.BuyerLimit ?? 1;
        shopLimitedStock = product?.Stock != null;
        shopLimitedBuyer = product?.BuyerLimit != null;
        shopListed = product?.Listed ?? true;
        shopBuyer = product?.Buyer switch { "group" => 1, "either" => 2, _ => 0 };
    }

    private void DrawShopManagement(DateTimeOffset now)
    {
        RefreshResetPotion(now);
        if (!ImGui.BeginTable("ShopEditorRows", 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("Library", ImGuiTableColumnFlags.WidthStretch, 0.36f);
        ImGui.TableSetupColumn("Product settings", ImGuiTableColumnFlags.WidthStretch, 0.64f);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        if (ImGui.Button("New listing"))
        {
            shopEditor = ShopEditor.Listing;
            LoadShopDraft(null);
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ShopSearch", "Search products…", ref shopSearch, 128);
        var folders = BeginEditorFolderTree("shop", "Library");
        (folders.SelectedEntry, folders.SelectedEntryName) = shopEditor switch
        {
            ShopEditor.ResetPotion => (EditorFolders.ResetPotionKey, resetPotion?.Name),
            ShopEditor.SlaveSettings => (SlaveSettingsKey, SlaveSettingsLabel),
            _ => (editingProduct?.Id, editingProduct?.Name)
        };
        if (ImGui.BeginTable("ShopContents", 1, ListRows))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
            var entries = shopProducts.Select(x => (x.Id, x.Name, x.Listed)).ToList();
            if (resetPotion is { } reset)
                entries.Insert(0, (EditorFolders.ResetPotionKey, reset.Name ?? "Character Reset Potion", reset.Listed));
            entries.Insert(0, (SlaveSettingsKey, SlaveSettingsLabel, true));
            bool Matches(Guid id, string name) => shopSearch.Length == 0 || name.Contains(shopSearch, StringComparison.OrdinalIgnoreCase)
                || folders.Data is { } data && data.Placements.TryGetValue(id, out var parent)
                    && FolderTreeView.FolderNames(data, parent).Contains(shopSearch, StringComparison.OrdinalIgnoreCase);
            FolderView.DrawRows(folders, entries.Where(x => Matches(x.Id, x.Name)), x => x.Id, (x, branch) =>
            {
                var label = x.Name.Replace("##", "# #") + (x.Listed ? "" : " · hidden") + "###editShop" + x.Id;
                if (!FolderView.SelectEntry(folders, branch, x.Id, label, folders.SelectedEntry == x.Id,
                    saved: x.Id != SlaveSettingsKey, canRename: false)) return;
                if (x.Id == SlaveSettingsKey) shopEditor = ShopEditor.SlaveSettings;
                else if (x.Id == EditorFolders.ResetPotionKey) shopEditor = ShopEditor.ResetPotion;
                else
                {
                    shopEditor = ShopEditor.Listing;
                    LoadShopDraft(shopProducts.First(p => p.Id == x.Id));
                }
            }, shopSearch.Length > 0);
            ImGui.EndTable();
        }
        FolderView.End(folders);
        ImGui.TableNextColumn();
        if (shopEditor == ShopEditor.SlaveSettings) DrawSlaveSettings();
        else if (shopEditor == ShopEditor.ResetPotion) DrawResetPotionSettings();
        else DrawShopEditor();
        ImGui.EndTable();
    }

    private void DrawShopEditor()
    {
        if (editingProduct is { } product && RowAction(FontAwesomeIcon.Trash, "Delete listing", destructive: true))
            Mutate("DELETE", ShopPath + "/products/" + product.Id, null, product.Etag);
        var chosen = definitions.FirstOrDefault(row => row.Id == shopDefinition);
        ImGui.BeginDisabled(editingProduct != null);
        if (ImGui.BeginCombo("Item", chosen?.Name ?? editingProduct?.Name ?? "Choose an item"))
        {
            foreach (var row in definitions.Where(x => !x.Retired && x.GroupId == null && CraftingTypes.IsRecipe(x.TypeId)))
                if (ImGui.Selectable(row.Name + "###shopDefinition" + row.Id, shopDefinition == row.Id)) shopDefinition = row.Id;
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        ImGui.InputText("Price", ref shopPrice, 21, ImGuiInputTextFlags.CharsDecimal);
        ImGui.Combo("Buyer", ref shopBuyer, ["Character", "Group", "Either"], 3);
        ImGui.Checkbox("Limited stock", ref shopLimitedStock);
        if (shopLimitedStock) ImGui.InputInt("Stock", ref shopStock);
        ImGui.Checkbox("Limit purchases per buyer", ref shopLimitedBuyer);
        if (shopLimitedBuyer) ImGui.InputInt("Buyer limit", ref shopBuyerLimit);
        ImGui.Checkbox("Visible in shop", ref shopListed);
        var stale = editingProduct != null && shopProducts.FirstOrDefault(x => x.Id == editingProduct.Id) is { } current
            && current.Etag != editingProduct.Etag;
        if (stale) Wrapped("The listing changed. Select it again before saving.");
        var valid = WholeUnits.TryNormalize(shopPrice, out var price, out var units) && units > 0 && shopDefinition.HasValue
            && (!shopLimitedStock || shopStock >= 0) && (!shopLimitedBuyer || shopBuyerLimit > 0);
        ImGui.BeginDisabled(!valid || stale);
        if (ActionButton("Save listing"))
        {
            var body = new ShopProductWrite(shopDefinition!.Value, price, shopBuyer switch { 1 => "group", 2 => "either", _ => "character" },
                shopLimitedStock ? shopStock : null, shopLimitedBuyer ? shopBuyerLimit : null, shopListed);
            Mutate(editingProduct == null ? "POST" : "PUT", ShopPath + "/products" + (editingProduct == null ? "" : "/" + editingProduct.Id), body, editingProduct?.Etag);
        }
        ImGui.EndDisabled();

    }

    private void ApplyShopSuccess(CommandRequest request, string json)
    {
        if (request.Operation.Kind == CommandKind.DeleteShopProduct)
        {
            var id = ReadCommand<Guid>(json);
            shopProducts = shopProducts.Where(product => product.Id != id).ToArray();
            if (editingProduct?.Id == id) LoadShopDraft(null);
            if (shopSelection == id) shopSelection = null;
        }
        else if (request.Operation.Kind == CommandKind.BuyShopProduct)
        {
            var purchase = ReadCommand<ShopPurchase>(json);
            shopReceipt = $"Purchased {purchase.Quantity} × {purchase.Name} for {purchase.Total} {community!.Currency.Name}.";
        }
        else
        {
            var product = ReadCommand<ShopProduct>(json);
            shopProducts = shopProducts.Where(x => x.Id != product.Id).Append(product).OrderBy(x => x.Name).ToArray();
            LoadShopDraft(product);
        }
        shopRefresh.Invalidate();
    }
}

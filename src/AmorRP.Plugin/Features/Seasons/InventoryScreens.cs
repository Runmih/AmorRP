using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using AmorRP.Plugin.Services.Ui;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private Category[] categories = [];
    private Definition[] definitions = [];
    private static readonly Vector4 InventoryGold = PluginTheme.Accent;
    private static readonly string ConsumableQuery = "typeIds=" + string.Join(",", CraftingTypes.Consumables) + "&sort=name";
    private Holding[] compact = [], memberHoldings = [];
    private Quotas? quotas;
    private HoldingDetails? details;
    private Guid? holdingSelection;
    private string? compactCursor, memberHoldingCursor;
    private Guid? memberInventoryFor, memberHoldingSelection;
    private Holding? discardTarget;
    private int discardQuantity = 1, removeQuantity = 1;
    private string itemRemovalReason = "";
    private bool removeItemsConfirmed;
    private HashSet<Guid> pinned = [];
    private sealed record InventoryState(Category[] Categories, Definition[] Definitions, HoldingPage Compact, Quotas Quotas, HoldingDetails? Details);
    private async Task<InventoryState> LoadInventoryAsync(Uri uri, string token, Guid id, Guid? requestedSelection, int requestedCount, CancellationToken ct)
    {
        var prefix = $"api/v2/seasons/{id}/";
        var cats = new List<Category>(); string? cursor = null;
        do { var page = await client.GetAsync<CategoryPage>(uri, prefix + "categories" + (cursor == null ? "" : "?cursor=" + Uri.EscapeDataString(cursor)), token, ct); cats.AddRange(page.Items); cursor = page.NextCursor; } while (cursor != null);
        var recipes = new List<Definition>(); cursor = null;
        do { var page = await client.GetAsync<DefinitionPage>(uri, prefix + "item-definitions" + (cursor == null ? "" : "?cursor=" + Uri.EscapeDataString(cursor)), token, ct); recipes.AddRange(page.Items); cursor = page.NextCursor; } while (cursor != null);
        var potions = await client.GetAsync<HoldingPage>(uri, prefix + "inventory?" + ConsumableQuery, token, ct);
        var rows = potions.Items.ToList();
        while (rows.Count < requestedCount && potions.NextCursor is { } next)
        {
            potions = await client.GetAsync<HoldingPage>(uri, prefix + "inventory?" + ConsumableQuery + "&cursor=" + Uri.EscapeDataString(next), token, ct);
            rows.AddRange(potions.Items);
        }
        potions = potions with { Items = rows.ToArray() };
        var allowance = await client.GetAsync<Quotas>(uri, prefix + "quotas", token, ct);
        HoldingDetails? selectedDetails = null;
        if (requestedSelection.HasValue)
        {
            try { selectedDetails = await client.GetAsync<HoldingDetails>(uri, prefix + "inventory/" + requestedSelection, token, ct); }
            catch (FoundationApiException e) when (e.Status == System.Net.HttpStatusCode.NotFound) { }
        }
        return new(cats.ToArray(), recipes.ToArray(), potions, allowance, selectedDetails);
    }
    private void AcceptInventoryState(InventoryState? state)
    {
        if (state == null) { ClearInventoryViews(); return; }
        var productionTypes = CraftingTypes.Types(craftDiscipline);
        var currentRecipes = definitions.Where(x => !x.Retired && x.Enabled && productionTypes.Contains(x.TypeId)).ToArray();
        var recipeId = recipeChoice < currentRecipes.Length ? (Guid?)currentRecipes[recipeChoice].Id : null;
        categories = state.Categories; definitions = state.Definitions;
        compact = state.Compact.Items; compactCursor = state.Compact.NextCursor; quotas = state.Quotas;
        if (recipeId.HasValue) recipeChoice = Math.Max(0, Array.FindIndex(definitions.Where(x => !x.Retired && x.Enabled && productionTypes.Contains(x.TypeId)).ToArray(), x => x.Id == recipeId));
        if (state.Details?.Holding.Id == holdingSelection) details = state.Details;
        else if (holdingSelection.HasValue && !compact.Any(x => x.Id == holdingSelection)) { details = null; holdingSelection = null; }

        LoadPins();
    }
    private void ClearInventoryViews()
    {
        textEditor.Clear();
        categories = []; definitions = []; compact = []; memberHoldings = []; quotas = null; details = null;
        holdingSelection = memberInventoryFor = memberInventoryRequestedFor = null; compactCursor = memberHoldingCursor = null;
        pinned = [];
        memberHoldingSelection = null;
        discardTarget = null; removeItemsConfirmed = false; discardQuantity = removeQuantity = 1; itemRemovalReason = "";
        ClearCreationDrafts(); destination = -1;
    }
    private void DrawQuota(string kind)
    {
        var quota = quotas?.Items.FirstOrDefault(x => x.Kind == kind);
        if (quota == null) return;
        var label = kind switch
        {
            "potion_points" => "Alchemy",
            "cooking_points" => "Cooking",
            AmorRP.Core.Combat.CombatRules.BlacksmithingQuota => "Blacksmithing",
            _ => null
        };
        Wrapped(label == null ? $"You can create {quota.Remaining} more written items this week."
            : $"Weekly {label} points: {quota.Remaining} of {quota.Limit} remaining");
        Wrapped($"Next reset: {quota.ResetAt.LocalDateTime:g} (your local time)");
    }
    private void ReadHolding(Holding row)
    {
        holdingSelection = row.Id; details = null;
        var path = $"api/v2/seasons/{community!.Id}/inventory/{row.Id}"; var token = session!.AccessToken;
        Start(async ct => { var loaded = await client.GetAsync<HoldingDetails>(origin!, path, token, ct); return () => { if (holdingSelection == row.Id) details = loaded; }; }, "Reading selected item…");
    }
    private void LoadMoreConsumables()
    {
        if (compactCursor is not { } cursor || !ActionButton("More consumables", mutation: false)) return;
        var path = $"api/v2/seasons/{community!.Id}/inventory?{ConsumableQuery}&cursor=" + Uri.EscapeDataString(cursor);
        var token = session!.AccessToken;
        Start(async ct =>
        {
            var page = await client.GetAsync<HoldingPage>(origin!, path, token, ct);
            return () =>
            {
                if (compactCursor != cursor) return;
                compact = compact.Concat(page.Items).DistinctBy(x => x.Id).ToArray();
                compactCursor = page.NextCursor;
                inventoryRefresh.Invalidate();
            };
        }, "Loading consumables…");
    }
    private bool DrawDetails(HoldingDetails? selectedItem)
    {
        if (selectedItem == null) return false;
        var item = selectedItem.Holding;
        var definition = selectedItem.Definition;
        ImGui.PushID(item.Id.ToString());
        if (definition != null && CraftingTypes.IsRecipe(item.TypeId) && !CraftingTypes.IsGear(item.TypeId))
        {
            DrawConsumeButton(selectedItem);
            ImGui.SameLine();
        }
        else if (definition != null && CraftingTypes.IsSupply(item.TypeId))
        {
            DrawSupplyUseButton(selectedItem);
            ImGui.SameLine();
        }
        ImGui.BeginDisabled(item.Available < 1);
        var openDiscard = ActionButton("Discard", mutation: false);
        ImGui.EndDisabled();
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(item.Name);
        ImGui.PopStyleColor();
        if (definition != null && definition.Description.Length > 0) Wrapped(definition.Description);
        if (definition != null && CraftingTypes.IsRecipe(item.TypeId) && !CraftingTypes.IsGear(item.TypeId)) DrawConsumptionDetails(definition);
        else if (definition?.Gear is { } gear) ImGui.TextUnformatted(GearLabel(gear));
        else if (definition != null && CraftingTypes.IsSupply(item.TypeId))
            Wrapped($"Adds {definition.BonusPoints} {(item.TypeId == CraftingTypes.AlchemySupplies ? "Alchemy" : "Cooking")} points until the weekly reset.");
        if (selectedItem.Letter != null && ImGui.SmallButton("Read in Writing Log")) OpenWritingLog(item);
        if (definition != null && CraftingTypes.IsConsumable(item.TypeId) && ImGui.SmallButton(pinned.Contains(item.Id) ? "Unpin from consumables" : "Pin to consumables")) TogglePin(item.Id);
        ImGui.PopID();
        return openDiscard;
    }

    private void DrawDiscardDialog(Holding? item, bool open)
    {
        if (open)
        {
            discardTarget = item;
            discardQuantity = 1;
            ImGui.OpenPopup("Discard item");
        }
        if (!ImGui.BeginPopupModal("Discard item", ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.TextUnformatted(discardTarget?.Name ?? "Item unavailable");
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10);
        ImGui.InputInt("Amount##DiscardQuantity", ref discardQuantity);
        var error = item == null || discardTarget?.Id != item.Id || discardTarget.Version != item.Version
            ? "This item changed. Reopen Discard to see the latest quantity."
            : discardQuantity < 1 || discardQuantity > item.Available ? $"Choose 1–{item.Available} available copies." : null;
        if (error != null) Wrapped(error);
        ImGui.BeginDisabled(error != null);
        if (ActionButton("Confirm") && item != null)
        {
            Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/{item.Id}/discard", new DiscardRequest(discardQuantity, item.Version), activity: $"Discard {item.Name}");
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
    private string PinScope => origin!.AbsoluteUri + "|" + session!.Character.Id + "|" + community!.Id;
    private void LoadPins() { if (community != null) pinned = configuration.PinnedHoldings.TryGetValue(PinScope, out var pins) ? pins.ToHashSet() : []; }
    private void TogglePin(Guid id) { if (!pinned.Add(id)) pinned.Remove(id); configuration.PinnedHoldings[PinScope] = pinned.ToArray(); save(); }
    private void ApplyInventorySuccess(CommandRequest request, CommandResponse response, bool recovering)
    {
        NoteWritingLogCompletion(request, response);
        if (request.Operation.Kind == CommandKind.CreateRecipe)
        {
            var recipe = JsonSerializer.Deserialize<CommandResult<Definition>>(response.Json, FoundationClient.Json)!.Result;
            // Binding the receipt must not redirect a new/different draft that
            // the player opened while the request was in flight.
            if (definitionEditId == null && RecipeType == recipe.TypeId && definitionName.Trim() == recipe.Name && definitionDescription == recipe.Description
                && definitionMessage == recipe.Potion.UseMessage && definitionCost == recipe.Potion.CreationCost && definitionEnabled == recipe.Enabled)
            { definitionEditId = recipe.Id; definitionEditRevision = recipe.Revision; }
        }
        if (request.Operation.Kind == CommandKind.EditRecipe)
        {
            var recipe = JsonSerializer.Deserialize<CommandResult<Definition>>(response.Json, FoundationClient.Json)!.Result;
            if (definitionEditId == recipe.Id) definitionEditRevision = Math.Max(definitionEditRevision ?? 0, recipe.Revision);
        }
        if (request.Operation.Kind == CommandKind.EditWriting)
        {
            var written = JsonSerializer.Deserialize<CommandResult<Letter>>(response.Json, FoundationClient.Json)!.Result;
            if (editingLetter == written.Id) letterEditVersion = Math.Max(letterEditVersion, written.Version);
        }
        if (request.Operation.Kind == CommandKind.CreateWriting && request.Json != null)
        {
            var submittedWriting = JsonSerializer.Deserialize<LetterCreate>(request.Json, FoundationClient.Json)!;
            if (letterTitle == submittedWriting.Title && letterBody == submittedWriting.Body) letterTitle = letterBody = "";
        }
        Holding? changed = null;
        ConsumptionResult? consumption = null;
        if (request.Operation.Kind is CommandKind.CraftConsumables or CommandKind.CreateWriting)
        {
            var produced = JsonSerializer.Deserialize<CommandResult<ProductionResult>>(response.Json, FoundationClient.Json)!.Result;
            changed = produced.Holding;
            if (quotas != null) quotas = quotas with { Items = quotas.Items.Select(x => x.Kind == produced.Quota.Kind ? produced.Quota : x).ToArray() };
        }
        else if (request.Operation.Kind is CommandKind.ChangeHolding or CommandKind.DeleteHolding or CommandKind.DiscardHolding or CommandKind.RemoveInventory)
            changed = JsonSerializer.Deserialize<CommandResult<Holding>>(response.Json, FoundationClient.Json)!.Result;
        else if (request.Operation.Kind == CommandKind.UseItem)
        {
            consumption = JsonSerializer.Deserialize<CommandResult<ConsumptionResult>>(response.Json, FoundationClient.Json)!.Result;
            changed = consumption.Holding;
        }
        if (changed != null)
        {
            var h = changed;
            Holding[] Apply(Holding[] list) => list.Where(x => x.Id != h.Id).Concat(h.Quantity > 0 && list.Any(x => x.Id == h.Id) ? new[] { h } : Array.Empty<Holding>()).OrderBy(x => x.Name).ToArray();
            compact = Apply(compact); memberHoldings = Apply(memberHoldings);
            if (details?.Holding.Id == h.Id) details = h.Quantity == 0 ? null : details with { Holding = h };
            ApplyCharacterInventoryChange(h);
            if (request.Operation.Kind is CommandKind.ChangeHolding or CommandKind.DeleteHolding or CommandKind.DiscardHolding or CommandKind.RemoveInventory)
            removeItemsConfirmed = false;
        }
        if (consumption == null) return;
        combatRefresh.Invalidate();
        var consumed = $"Consumed {consumption.Holding.Name}.";
        actionResult = consumption.AppliedStatus is { } effect
            ? consumed + $" Applied {effect.Name} on the server. " + (effect.Moodle == null ? "This effect has no Moodle configured." : "Waiting for Moodles to display it.")
            : consumed + " This item revision has no status effect.";
        if (consumption.AppliedStatus != null) moodleRefresh.Invalidate();
        if (consumption.Destination.Length == 0) return;
        var channel = DestinationIndex(consumption.Destination);
        var submitted = !recovering && !response.Replayed && CanPost(consumption.Message, channel);
        if (submitted) lastPost = DateTimeOffset.UtcNow;
        if (!(submitted && GameChatSender.Send(consumption.Message, channel, ChatLimit)) && !recovering && !response.Replayed)
            feedback.AddHistory("Chat", $"Consume {consumption.Holding.Name} · The game chat message could not be sent.",
                DateTimeOffset.UtcNow, isError: true);
    }
}

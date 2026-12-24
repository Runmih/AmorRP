using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Features.Crafting;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private int recipeChoice, productionQuantity = 1, destination = -1;
    private string productionSearch = "";
    private readonly CraftingRecipeSelection productionSelection = new();
    private DateTimeOffset lastPost;
    private void DrawConsumables()
    {
        if (community == null) { DrawNoSeason(); return; }
        var shown = compact;
        if (ImGui.BeginTable("CompactConsumableRows", 1, ListRows))
        {
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            foreach (var item in shown)
            {
                ImGui.PushID(item.Id.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (SelectListRow($"{item.Name} ×{item.Available}", holdingSelection == item.Id)) ReadHolding(item);
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (shown.Length == 0) Wrapped("You have no consumables. Craft them or receive them in a trade.");
        LoadMoreConsumables();
        DrawDiscardDialog(details?.Holding, DrawDetails(details));
    }
    private CraftingDiscipline craftDiscipline;

    private void SetCraftMode(CraftingDiscipline discipline)
    {
        if (craftDiscipline == discipline) return;
        craftDiscipline = discipline;
        recipeChoice = 0;
        productionSearch = "";
        productionSelection.Reset();
    }

    private void DrawPotionCreation()
    {
        if (!CanCraft(craftDiscipline))
        {
            Wrapped("Ask the season owner or a moderator for permission to craft these items.");
            return;
        }
        if (CraftingRecipeSelection.View(definitions, craftDiscipline, "").Length == 0)
        {
            Wrapped(CanDefine(craftDiscipline) ? "No enabled recipes. Define one in Recipe Creation, then return here to craft it." : "No enabled recipes yet. Ask a recipe creator to define and enable one.");
            return;
        }
        var narrow = !DrawCraftingInColumns;
        if (!ImGui.BeginTable("ProductionLayout", narrow ? 1 : 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("Recipes", ImGuiTableColumnFlags.WidthStretch, .4f); if (!narrow) ImGui.TableSetupColumn("Create", ImGuiTableColumnFlags.WidthStretch, .6f);
        ImGui.TableNextColumn(); ImGui.BeginChild("ProductionRecipes", new(0, narrow ? ImGui.GetTextLineHeightWithSpacing() * 10 : 0), true);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ProductionSearch", "Search recipes…", ref productionSearch, 100);
        var recipes = CraftingRecipeSelection.View(definitions, craftDiscipline, productionSearch);
        recipeChoice = productionSelection.Resolve(recipes);
        var discipline = craftDiscipline.ToString();
        var folders = BeginEditorFolderTree(discipline.ToLowerInvariant(), discipline);
        if (ImGui.BeginTable("ProductionRecipeRows", 3, ListRows))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Access", ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableHeadersRow();
            DrawEditorFolderRows(folders, recipes, row => row.Id, (row, branch) =>
            {
                ImGui.PushID(row.Id.ToString());
                if (SelectEditorTreeEntry(folders, branch, row.Id, row.Name.Replace("##", "# #") + "###ProductionRecipe",
                    recipes[recipeChoice].Id == row.Id, canRename: false, fullWidth: true))
                {
                    productionSelection.Select(row.Id);
                    recipeChoice = productionSelection.Resolve(recipes);
                }
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{row.Potion.CreationCost} pts");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(RecipeAccessLabel(row.GroupId, row.Private));
                ImGui.PopID();
            }, searching: !string.IsNullOrWhiteSpace(productionSearch));
            ImGui.EndTable();
        }
        EndEditorFolderTree(folders);
        ImGui.EndChild(); ImGui.TableNextColumn();
        if (narrow) BeginContentCard("ProductionDetails", "Craft recipe");
        else BeginRecipeCard("ProductionDetails", "Craft recipe");
        if (recipes.Length == 0)
        {
            Wrapped("No recipes match this search. Clear it to see all available recipes.");
            if (narrow) EndContentCard();
            else EndCharacterPanel();
            ImGui.EndTable();
            return;
        }
        var recipe = recipes[recipeChoice];
        DrawCraftingRecipeCard(recipe);
        ImGui.Spacing();
        DrawSectionHeading("Production");
        ImGui.TextUnformatted("Units to craft");
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 9));
        ImGui.InputInt("##ProductionQuantity", ref productionQuantity);
        var cost = (long)productionQuantity * recipe.Potion.CreationCost;
        var remaining = CurrentResource(CraftingTypes.QuotaKind(recipe.TypeId), DateTimeOffset.UtcNow)?.Remaining ?? 0;
        var max = serviceLimits?.MaxCreationQuantity ?? 100;
        var error = productionQuantity < 1 || productionQuantity > max ? $"Choose between 1 and {max} copies."
            : cost > remaining ? $"Not enough points: {cost} needed, {remaining} remaining." : null;
        if (error != null) DrawRecipeNote(error);
        ImGui.BeginDisabled(error != null);
        if (ActionButton("Craft items##produceRecipeUnits")) Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/potions", new PotionCreate(recipe.Id, recipe.Revision, productionQuantity), activity: $"Craft {recipe.Name}");
        ImGui.EndDisabled();
        if (narrow) EndContentCard();
        else EndCharacterPanel();
        ImGui.EndTable();
    }
    private static string DestinationId(int index) => index switch { 0 => "emote", 1 => "say", 2 => "party", >= 3 and <= 10 => "linkshell:" + (index - 2), _ => "crossworld-linkshell:" + (index - 10) };
    private static int DestinationIndex(string id) => Enumerable.Range(0, ChatCommand.Destinations.Length).FirstOrDefault(i => DestinationId(i) == id, -1);
    private bool CanPost(string message, int channel) => channel >= 0 && ChatDestination.Available(player, party, channel)
        && ChatCommand.TryCreate(message, channel, out _, ChatLimit) && DateTimeOffset.UtcNow - lastPost >= TimeSpan.FromSeconds(3);

    private static string? DrawUseTarget(string? mode, StatusEffect? effect)
    {
        if (effect == null) return null;
        if (effect.Modifier == StatusEffect.Resurrection)
        {
            ImGui.TextUnformatted("Target · Other player (resurrection)");
            return "other";
        }
        var index = mode == "other" ? 1 : mode == "either" ? 2 : 0;
        ImGui.Combo("Target", ref index, ["Self", "Other player", "Self or other"], 3);
        return index == 1 ? "other" : index == 2 ? "either" : null;
    }

    private bool ResolveRecipient(string? mode, out Guid? recipient, out string label)
    {
        recipient = null;
        label = "Self";
        if (mode == null) return true;
        var target = ReadActionsTarget();
        if (target == null && mode == "either") return true;
        var member = ResolveActionsTarget(target);
        recipient = member?.Character.Id;
        label = member?.Character.DisplayName ?? "Select another season player in game";
        return recipient.HasValue;
    }

    private void DrawConsumeButton(HoldingDetails item)
    {
        var sendEmote = destination >= 0 && !string.IsNullOrWhiteSpace(item.Definition!.Potion.UseMessage);
        var mode = item.Definition!.Potion.Target;
        var validTarget = ResolveRecipient(mode, out var recipient, out var label);
        if (mode != null) Wrapped("Target · " + label);
        ImGui.BeginDisabled(!validTarget || item.Holding.Available < 1 || (sendEmote && !CanPost(item.Definition!.Potion.UseMessage, destination)));
        var tome = item.Definition!.Lesson != null;
        if (ActionButton(tome ? "Learn###Consume" : "Consume"))
            Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/{item.Holding.Id}/use",
                new ConsumptionRequest(item.Holding.Version, sendEmote, sendEmote ? DestinationId(destination) : "", RecipientId: recipient),
                activity: tome ? $"Read {item.Holding.Name}" : $"Consume {item.Holding.Name}");
        ImGui.EndDisabled();
    }

    private void DrawConsumptionDetails(Definition definition)
    {
        if (definition.StatPoints > 0) ImGui.TextUnformatted($"Stat points: +{definition.StatPoints} permanent");
        if (definition.Lesson is { } lesson) DrawRecipeValue("Teaches", lesson.Name);
        else if (definition.StatusEffect is { } effect) DrawRecipeValue("Effect", effect.Name + " · " + StatusSummary(effect));
        if (string.IsNullOrWhiteSpace(definition.Potion.UseMessage)) return;
        FieldLabel("Emote text");
        Wrapped(string.IsNullOrWhiteSpace(definition.Potion.UseMessage) ? "—" : definition.Potion.UseMessage);
        FieldLabel("Emote Channel");
        if (ImGui.BeginCombo("##MessageDestination", destination < 0 ? "" : ChatCommand.Destinations[destination]))
        {
            if (ImGui.Selectable("None", destination < 0)) destination = -1;
            for (var i = 0; i < ChatCommand.Destinations.Length; i++)
                if (ImGui.Selectable(ChatCommand.Destinations[i], destination == i)) destination = i;
            ImGui.EndCombo();
        }
        if (destination >= 0 && !CanPost(definition.Potion.UseMessage, destination))
            FieldNote("PotionUse", !ChatDestination.Available(player, party, destination)
                ? "Choose an available channel or leave it blank."
                : LiteralChatText.Error(definition.Potion.UseMessage, ChatLimit)
                    ?? "Wait a moment before posting another item message.", "");
    }
}

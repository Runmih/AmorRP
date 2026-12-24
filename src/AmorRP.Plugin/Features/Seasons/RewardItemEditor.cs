using System.Numerics;
using System.Text.Json;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private DefinitionWrite? rewardItemDraft;
    private Definition? editingRewardItem;

    private void NewRewardItem()
    {
        rewardItemDraft = null;
        editingRewardItem = null;
    }

    private void EditRewardItem(Definition item)
    {
        editingRewardItem = item;
        rewardItemDraft = new(item.TypeId, item.Name, item.CategoryId, item.Description, item.Enabled, item.Potion,
            StatusEffect: item.StatusEffect?.Reference(), Private: true, AppliesWhileCarried: item.AppliesWhileCarried);
    }

    private void AcceptRewardItemSave(Definition item, CommandRequest request, bool created)
    {
        if (definitions.Any(saved => saved.Id == item.Id && saved.Revision > item.Revision)) return;
        definitions = [.. definitions.Where(saved => saved.Id != item.Id), item];

        if (created && editingRewardItem == null && request.Json != null
            && rewardItemDraft == JsonSerializer.Deserialize<DefinitionWrite>(request.Json, FoundationClient.Json))
            EditRewardItem(item);
        else if (editingRewardItem?.Id == item.Id && item.Revision >= editingRewardItem.Revision)
            editingRewardItem = item;
    }

    private void DrawRewardItemEditor()
    {
        if (ImGui.Button("+ New item")) NewRewardItem();
        if (!BeginModeratorEditor("RewardItemEditor")) return;
        var folders = BeginEditorFolderTree("other", "Other");
        if (ImGui.BeginTable("RewardItemRows", 3, ListRows))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Effect use", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            var items = definitions.Where(item => CraftingTypes.IsRewardItem(item.TypeId)).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase);
            DrawEditorFolderRows(folders, items, item => item.Id, (item, branch) =>
            {
                if (SelectEditorTreeEntry(folders, branch, item.Id, item.Name.Replace("##", "# #") + "###RewardItem" + item.Id,
                    editingRewardItem?.Id == item.Id, canRename: !item.Retired))
                    EditRewardItem(item);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(TypeName(item.TypeId));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(item.Retired ? "Retired" : item.AppliesWhileCarried ? "While carried" : "Consumable");
            });
            ImGui.EndTable();
        }
        EndEditorFolderTree(folders);
        NextModeratorEditorColumn();
        DrawRewardItemForm();
        EndModeratorEditor();
    }

    private void DrawRewardItemForm()
    {
        var draft = rewardItemDraft ?? new DefinitionWrite(CraftingTypes.OtherItem, "", Guid.Empty, "", true, new(1, ""), Private: true);
        var editing = editingRewardItem;
        var source = editing == null ? null : definitions.FirstOrDefault(item => item.Id == editing.Id);
        var stale = source != null && source.Revision > editing!.Revision;
        BeginContentCard("RewardItemForm", editing == null ? "New item" : "Edit item");
        if (stale && ImGui.Button("Reload saved item")) EditRewardItem(source!);

        ImGui.BeginDisabled(stale || editing?.Retired == true);
        var type = Array.IndexOf(CraftingTypes.RewardItems, draft.TypeId);
        FieldLabel("Category");
        ImGui.BeginDisabled(editing != null);
        if (ImGui.Combo("##RewardItemCategory", ref type, ["Other", "Supply"], CraftingTypes.RewardItems.Length))
            draft = draft with { TypeId = CraftingTypes.RewardItems[type], CategoryId = Guid.Empty };
        ImGui.EndDisabled();

        var category = categories.FirstOrDefault(row => !row.Retired && row.Id == draft.CategoryId && row.AllowedTypeIds.Contains(draft.TypeId))
            ?? categories.FirstOrDefault(row => !row.Retired && row.AllowedTypeIds.Contains(draft.TypeId));
        var name = draft.Name;
        var description = draft.Description;
        var descriptionLimit = Math.Min(300, serviceLimits?.DefinitionDescriptionTextElements ?? 300);
        FieldLabel("Item name");
        FocusTreeEntryName(editing?.Id);
        LimitedInput("##RewardItemName", ref name, RecipeNameLimit);
        var nameError = PlainText.Error(name, RecipeNameLimit);
        DrawRecipeNote(nameError);
        FieldLabel("Description");
        WrappedInput("##RewardItemDescription", ref description, 524288, new Vector2(-1, ImGui.GetTextLineHeightWithSpacing() * 3),
            maximumCharacters: descriptionLimit);
        var descriptionError = PlainText.Error(description, descriptionLimit, multiline: true, required: false);
        DrawRecipeNote(descriptionError);

        var consumable = !draft.AppliesWhileCarried;
        ImGui.Checkbox("Consumable", ref consumable);
        var effect = DrawStatusSelector(draft.StatusEffect, editing?.StatusEffect, whileCarried: !consumable);
        var selected = StatusRevision(effect, editing?.StatusEffect);
        var effectValid = selected != null && (consumable || selected.CanApplyWhileCarried);
        if (!effectValid) DrawRecipeNote(consumable ? "Choose an effect." : "Choose an ongoing modifier.");
        var targeting = consumable ? DrawUseTarget(draft.Potion.Target, selected) : null;
        var message = draft.Potion.UseMessage;
        string? messageError = null;
        if (consumable)
        {
            FieldLabel("Message posted when used (optional)");
            LimitedInput("##RewardUseMessage", ref message, ChatLimit, LiteralChatText.MaximumBytes + 1);
            if (!string.IsNullOrWhiteSpace(message)) messageError = LiteralChatText.Error(message, ChatLimit);
            DrawRecipeNote(messageError);
        }
        if (category == null) DrawRecipeNote("Set up an active catalog category for this item type.");

        var body = draft with
        {
            Name = name, Description = description, CategoryId = category?.Id ?? Guid.Empty,
            Potion = new(1, consumable && !string.IsNullOrWhiteSpace(message) ? message : "", targeting),
            StatusEffect = effect, AppliesWhileCarried = !consumable
        };
        if (!stale) rewardItemDraft = body;
        ImGui.BeginDisabled(nameError != null || descriptionError != null || messageError != null || category == null || !effectValid);
        var path = $"api/v2/seasons/{community!.Id}/item-definitions";
        if (ActionButton(editing == null ? "Create item" : "Save item"))
        {
            if (editing == null) Mutate("POST", path, body, activity: $"Create reward item {name}");
            else Mutate("PATCH", $"{path}/{editing.Id}", body, ETag("definition", editing.Id, editing.Revision), activity: $"Edit reward item {name}");
        }
        ImGui.EndDisabled();
        if (editing is { Retired: false } && ImGui.CollapsingHeader("Retire item"))
        {
            Wrapped("Stops new rewards. Existing copies keep their effects.");
            if (ActionButton("Retire selected item"))
                Mutate("POST", $"{path}/{editing.Id}/retirement", null, ETag("definition", editing.Id, editing.Revision));
        }
        ImGui.EndDisabled();
        EndContentCard();
    }
}

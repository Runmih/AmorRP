using System.Numerics;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly WrappedTextEditor textEditor = new();
    private void WrappedInput(string id, ref string text, int maxBytes, Vector2 size, bool readOnly = false, int maximumCharacters = int.MaxValue) => textEditor.Draw(id, ref text, maxBytes, size, readOnly, maximumCharacters);
    private static bool LimitedInput(string id, ref string text, int maximumCharacters, int maxBytes = 8192, bool countCodeUnits = false, string? hint = null) =>
        UiTextInput.LimitedInput(id, ref text, maximumCharacters, maxBytes, countCodeUnits, hint);

    private int ChatLimit => serviceLimits?.ChatMessageTextElements ?? LiteralChatText.DefaultCharacters;
    private static void FieldLabel(string label) => UiPanels.FieldLabel(label);
    // Reserve space for validation so typing a valid/invalid value does not move
    // the fields below it. Explanations stay inline rather than in hover boxes.
    private static void FieldNote(string id, string? error, string hint)
    {
        ImGui.BeginChild("FieldNote" + id, new Vector2(0, ImGui.GetTextLineHeightWithSpacing() * 2.2f), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PushStyleColor(ImGuiCol.Text, error == null ? ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled] : new Vector4(1, .55f, .45f, 1));
        ImGui.TextWrapped(error ?? hint);
        ImGui.PopStyleColor(); ImGui.EndChild();
    }
    private static string TypeName(string type) => type switch { "potion" => "Potion", "poison" => "Poison", "explosive" => "Explosive", "drug" => "Drugs", "medicine" => "Medicine", "meal" => "Meal", "drink" => "Drink", "dessert" => "Dessert", "alchemy-supplies" => "Alchemy Supplies", "cooking-supplies" => "Cooking Supplies", "weapon" => "Weapon", "armor" => "Armor", "shield" => "Shield", "letter" => "Letter", "book" => "Book", "note" => "Note", CraftingTypes.Tome => "Tome", CraftingTypes.OtherItem => "Other", CraftingTypes.RewardSupply => "Supply", CraftingTypes.TempArmor => "Temp Armor", _ => type };
}

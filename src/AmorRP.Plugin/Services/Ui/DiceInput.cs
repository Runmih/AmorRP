using AmorRP.Contracts.Roleplay;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal static class DiceInput
{
    public static PlaySessionDice Draw(string label, PlaySessionDice dice)
    {
        ImGui.PushID(label);
        ImGui.TextUnformatted(label);
        var (count, sides, bonus) = dice;
        if (UiPanels.BeginColumns("Dice", 10, 1, 1, 1))
        {
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Dice");
            ImGui.InputInt("##Count", ref count, 0);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Sides");
            ImGui.InputInt("##Sides", ref sides, 0);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Bonus");
            ImGui.InputInt("##Bonus", ref bonus, 0);
            ImGui.EndTable();
        }
        ImGui.PopID();
        return new(count, sides, bonus);
    }
}

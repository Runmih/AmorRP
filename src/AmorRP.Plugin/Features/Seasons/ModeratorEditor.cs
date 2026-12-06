using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static bool BeginModeratorEditor(string id)
    {
        if (!ImGui.BeginTable(id, 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV))
            return false;
        ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.WidthStretch, .42f);
        ImGui.TableSetupColumn("Editor", ImGuiTableColumnFlags.WidthStretch, .58f);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.BeginChild("Entries", new(0, 0));
        return true;
    }

    private static void NextModeratorEditorColumn()
    {
        ImGui.EndChild();
        ImGui.TableNextColumn();
        ImGui.BeginChild("Editor", new(0, 0));
    }

    private static void EndModeratorEditor()
    {
        ImGui.EndChild();
        ImGui.EndTable();
    }
}

using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal static class UiTooltip
{
    public static Scope Begin()
    {
        ImGui.BeginTooltip();
        // An auto-sized tooltip must never use its previous width as its wrap limit.
        var width = Math.Min(ImGui.GetFontSize() * 28, ImGui.GetMainViewport().WorkSize.X * .85f);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        return new Scope();
    }

    public static void Show(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        using var tooltip = Begin();
        ImGui.TextUnformatted(text);
    }

    internal readonly ref struct Scope
    {
        public void Dispose()
        {
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }
}

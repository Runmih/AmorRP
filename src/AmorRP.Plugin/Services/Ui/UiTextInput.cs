using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal static class UiTextInput
{
    public static bool LimitedInput(string id, ref string text, int maximumCharacters, int maxBytes = 8192, bool countCodeUnits = false, string? hint = null)
    {
        var previous = text;
        int Callback(ref ImGuiInputTextCallbackData data)
        {
            var candidate = System.Text.Encoding.UTF8.GetString(data.BufTextSpan);
            var limited = TextInputLimit.Apply(previous, candidate, maximumCharacters, maxBytes - 1, countCodeUnits ? maximumCharacters : int.MaxValue);
            if (candidate == limited.Text) return 0;
            int Position(int offset) => System.Text.Encoding.UTF8.GetByteCount(limited.Text.AsSpan(0,
                limited.Position(System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(candidate).AsSpan(0, offset)).Length)));
            var cursor = Position(data.CursorPos); var start = Position(data.SelectionStart); var end = Position(data.SelectionEnd);
            var bytes = System.Text.Encoding.UTF8.GetBytes(limited.Text);
            bytes.CopyTo(data.BufSpan); data.BufSpan[bytes.Length] = 0;
            data.BufTextLen = bytes.Length; data.BufDirty = 1;
            data.CursorPos = cursor; data.SelectionStart = start; data.SelectionEnd = end;
            return 0;
        }
        return hint == null
            ? ImGui.InputText(id, ref text, maxBytes, ImGuiInputTextFlags.CallbackEdit, Callback)
            : ImGui.InputTextWithHint(id, hint, ref text, maxBytes, ImGuiInputTextFlags.CallbackEdit, Callback);
    }
}

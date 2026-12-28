using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal static class UiPanels
{
    public const ImGuiWindowFlags NoScroll = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    private const ImGuiTableFlags Columns = ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.NoPadOuterX;

    public static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    public static void Heading(string title)
    {
        ImGui.TextColored(PluginTheme.Accent, title);
        ImGui.Separator();
    }

    public static bool HeadingButton(string title, string buttonLabel, string id, bool disabled = false)
    {
        var buttonWidth = ImGui.CalcTextSize(buttonLabel).X + ImGui.GetStyle().FramePadding.X * 2;
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, PluginTheme.Accent);
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(title);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        if (FitsOnLine(buttonWidth)) ImGui.SameLine(right - buttonWidth);
        ImGui.BeginDisabled(disabled);
        var clicked = ImGui.Button(buttonLabel + "###" + id);
        ImGui.EndDisabled();
        ImGui.Separator();
        return clicked;
    }

    public static bool BeginColumns(string id, float minimumWidthInFonts, params ReadOnlySpan<float> weights)
    {
        var columns = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * minimumWidthInFonts ? weights.Length : 1;
        if (!ImGui.BeginTable(id, columns, Columns)) return false;
        for (var i = 0; i < columns; i++)
            ImGui.TableSetupColumn($"##Field{i}", ImGuiTableColumnFlags.WidthStretch, weights[i]);
        return true;
    }

    public static void FieldLabel(string label)
    {
        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(-1);
    }

    public static bool FitsOnLine(float nextWidth) => ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + nextWidth
        <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;

    public static void ContinueLine(float nextWidth)
    {
        if (FitsOnLine(nextWidth)) ImGui.SameLine();
    }

    public static bool BeginDismissiblePopup(string id, float widthInFonts, float maxHeightInFonts)
    {
        if (!ImGui.IsPopupOpen(id)) return false;
        var viewport = ImGui.GetMainViewport();
        var font = ImGui.GetFontSize();
        var width = Math.Min(font * widthInFonts, viewport.WorkSize.X * .9f);
        var maxHeight = Math.Min(font * maxHeightInFonts, viewport.WorkSize.Y * .8f);
        ImGui.SetNextWindowSizeConstraints(new(width, 0), new(width, maxHeight));
        ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * .5f, ImGuiCond.Appearing, new(.5f));
        return ImGui.BeginPopup(id);
    }

    public static bool TintedButton(string id, Vector2 size, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, color);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(color, Vector4.One, .18f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(color, Vector4.One, .27f));
        var clicked = ImGui.Button(id, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool BeginSurface(string id, Vector2 size, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(ImGui.GetFontSize() * .65f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, ImGui.GetFontSize() * .4f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, PluginTheme.PanelBackground);
        ImGui.PushStyleColor(ImGuiCol.Border, PluginTheme.PanelBorder);
        return ImGui.BeginChild(id, size, true, flags);
    }

    // Child windows need a height before drawing. Keep the last measured content
    // height so wrapped text and expanded controls can grow or shrink the card.
    public static void MeasuredSurface(string id, ref float contentHeight, float minimum, Action draw)
    {
        var visible = BeginSurface(id, new(0, Math.Max(contentHeight, minimum)), NoScroll);
        if (visible)
        {
            draw();
            contentHeight = MathF.Ceiling(ImGui.GetCursorPosY() + ImGui.GetStyle().WindowPadding.Y);
        }
        EndSurface();
    }

    public static void EndSurface()
    {
        ImGui.EndChild();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
    }

    public readonly record struct CardFrame(Vector2 Start, float Width, float Padding);

    public static CardFrame BeginCard(string id, string? title)
    {
        ImGui.PushID(id);
        var frame = new CardFrame(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * .65f);
        ImGui.BeginGroup();
        ImGui.Indent(frame.Padding);
        ImGui.Spacing();
        if (title == null) return frame;
        ImGui.PushStyleColor(ImGuiCol.Text, PluginTheme.Accent);
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(title);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.Separator();
        return frame;
    }

    public static void EndCard(CardFrame frame, Vector4? outline = null)
    {
        ImGui.Spacing();
        ImGui.Unindent(frame.Padding);
        ImGui.EndGroup();
        var end = new Vector2(frame.Start.X + frame.Width, ImGui.GetItemRectMax().Y + ImGui.GetStyle().ItemSpacing.Y / 2);
        ImGui.GetWindowDrawList().AddRect(frame.Start, end, ImGui.GetColorU32(outline ?? PluginTheme.PanelBorder), ImGui.GetFontSize() * .4f);
        ImGui.Spacing();
        ImGui.PopID();
    }
}

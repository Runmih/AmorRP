using AmorRP.Plugin.Services.Ui;
using System.Numerics;
using AmorRP.Contracts.Roleplay;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Skills;

internal sealed class SkillPatternEditor
{
    private int testX = 0, testY = -1;
    private bool erasePattern;

    public int[] Draw(int[]? cells, ref int width, ref bool anchored, int range)
    {
        if (cells == null)
        {
            width = 11;
            cells = [49, 37, 38, 39, 25, 26, 27, 28, 29];
        }
        var old = width == 0 ? 7 : width;
        int[] sizes = [7, 9, 11, 15];
        var choice = Array.IndexOf(sizes, old);
        var anchor = anchored ? 1 : 0;
        if (UiPanels.BeginColumns("PatternFields", 19, 1.5f, 1))
        {
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Center pattern on");
            ImGui.SetNextItemWidth(-1);
            ImGui.Combo("##Anchor", ref anchor, ["Player", "Selected target cell"], 2);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Grid size");
            ImGui.SetNextItemWidth(-1);
            ImGui.Combo("##Width", ref choice, ["7 × 7", "9 × 9", "11 × 11", "15 × 15"], 4);
            ImGui.EndTable();
        }
        anchored = anchor == 1;
        var size = sizes[choice];
        var radius = size / 2;
        var middle = size * size / 2;
        if (old != size)
        {
            cells = cells.Select(i => (X: i % old - old / 2, Y: i / old - old / 2))
                .Where(p => Math.Abs(p.X) <= radius && Math.Abs(p.Y) <= radius)
                .Select(p => middle + p.X + size * p.Y).ToArray();
            width = size;
        }
        if (!anchored && cells.Contains(middle)) cells = cells.Where(i => i != middle).ToArray();
        var reach = range == 0 ? 16 : range;
        testX = Math.Clamp(testX, -reach, reach);
        testY = Math.Clamp(testY, -reach, reach);
        if (!UiPanels.BeginColumns("PatternBoards", 24, 1, 1)) return cells;
        ImGui.TableNextColumn();
        UiPanels.FieldLabel("Paint area · Facing up");
        var centerOnTarget = anchored;
        var painted = DrawPatternGrid("##Paint", size, cells.Contains, middle, centerOnTarget ? middle : -1, radius);
        if (painted >= 0 && (anchored || painted != middle))
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) erasePattern = cells.Contains(painted);
            if (erasePattern && cells.Contains(painted)) cells = cells.Where(i => i != painted).ToArray();
            else if (!erasePattern && !cells.Contains(painted)) cells = [.. cells, painted];
        }
        ImGui.TextDisabled($"{cells.Length} affected cells");
        if (ImGui.Button("Clear")) cells = [];
        ImGui.TableNextColumn();
        UiPanels.FieldLabel($"Test aim · {Math.Max(Math.Abs(testX), Math.Abs(testY))} / {(range == 0 ? "Unlimited" : range.ToString())}");
        var span = anchored ? reach + radius : Math.Max(reach, radius);
        var n = span * 2 + 1;
        var caster = n * n / 2;
        var aim = caster + testX + testY * n;
        var origin = anchored ? aim : caster;
        var facing = AttackPattern.Facing(caster, aim, n);
        var clicked = DrawPatternGrid("##Aim", n, i => AttackPattern.Covers(cells, origin, i, n, facing, size), caster, aim, reach);
        if (clicked >= 0 && clicked != caster && SessionGrid.Distance(caster, clicked, n) <= reach)
        {
            testX = clicked % n - span;
            testY = clicked / n - span;
        }
        UiPanels.Wrapped("Blue · Caster    Red · Aim");
        ImGui.EndTable();
        return cells;
    }

    private static int DrawPatternGrid(string id, int side, Func<int, bool> covered, int center, int aim, int reach)
    {
        var start = ImGui.GetCursorScreenPos();
        var step = Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 15) / side;
        if (step <= 0) return -1;
        ImGui.InvisibleButton(id, new Vector2(side * step));
        var mouse = (ImGui.GetMousePos() - start) / step;
        var hovered = mouse.X >= 0 && mouse.Y >= 0 && mouse.X < side && mouse.Y < side
            ? (int)mouse.X + (int)mouse.Y * side : -1;
        var draw = ImGui.GetWindowDrawList();
        for (var i = 0; i < side * side; i++)
        {
            var a = start + new Vector2(i % side, i / side) * step;
            var b = a + new Vector2(step - 1);
            var color = covered(i) ? 0xff407eb4u : SessionGrid.Distance(center, i, side) > reach
                ? 0xff212326u : 0xff403932u;
            draw.AddRectFilled(a, b, color, 1);
            if (i == center) draw.AddCircleFilled((a + b) / 2, step * .35f, 0xffffb055u);
            if (i == aim || i == hovered) draw.AddRect(a, b, i == aim ? 0xff7777ffu : 0xffffffffu);
        }
        return ImGui.IsItemActive() ? hovered : -1;
    }
}

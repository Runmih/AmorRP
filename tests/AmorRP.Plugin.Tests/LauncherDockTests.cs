using System.Numerics;
using AmorRP.Plugin.Features.Shell;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class LauncherDockTests
{
    [Theory]
    [InlineData(LauncherEdge.Top, false)]
    [InlineData(LauncherEdge.Bottom, true)]
    [InlineData(LauncherEdge.Left, true)]
    [InlineData(LauncherEdge.Right, false)]
    public void Opening_the_bar_keeps_the_handle_under_the_pointer_and_the_buttons_inside_the_viewport(LauncherEdge edge, bool atEnd)
    {
        var origin = new Vector2(120, 80);
        var viewport = new Vector2(320, 210);
        var position = atEnd ? 100 : 0;
        var hidden = LauncherDock.Place(edge, origin, viewport, position, 84, 1.5f, 8, false);
        var open = LauncherDock.Place(edge, origin, viewport, position, 84, 1.5f, 8, true);
        Assert.Equal(hidden.Position, open.Position + open.GripPosition);
        Assert.Equal(hidden.Size, open.GripSize);
        Assert.True(open.Position.X >= origin.X && open.Position.Y >= origin.Y);
        Assert.True(open.Position.X + open.Size.X <= origin.X + viewport.X + .001f);
        Assert.True(open.Position.Y + open.Size.Y <= origin.Y + viewport.Y + .001f);

        var horizontal = LauncherDock.IsHorizontal(edge);
        var lastButtonEnd = (horizontal ? open.ButtonsPosition.X : open.ButtonsPosition.Y) + 8 * open.ButtonSize + 7 * open.Gap;
        Assert.True(lastButtonEnd <= (horizontal ? open.Size.X : open.Size.Y) + .001f);
        switch (edge)
        {
            case LauncherEdge.Top: Assert.Equal(origin.Y, hidden.Position.Y); break;
            case LauncherEdge.Bottom: Assert.Equal(origin.Y + viewport.Y, hidden.Position.Y + hidden.Size.Y); break;
            case LauncherEdge.Left: Assert.Equal(origin.X, hidden.Position.X); break;
            case LauncherEdge.Right: Assert.Equal(origin.X + viewport.X, hidden.Position.X + hidden.Size.X); break;
        }
    }

    [Theory]
    [InlineData(LauncherEdge.Top)]
    [InlineData(LauncherEdge.Right)]
    public void Saved_position_measures_available_travel_in_either_orientation(LauncherEdge edge)
    {
        var viewport = new Vector2(1920, 1080);
        var start = LauncherDock.Place(edge, Vector2.Zero, viewport, 0, 42, 1, 6, true);
        var nearEnd = LauncherDock.Place(edge, Vector2.Zero, viewport, 75, 42, 1, 6, true);
        var end = LauncherDock.Place(edge, Vector2.Zero, viewport, 100, 42, 1, 6, true);
        Assert.Equal(Vector2.Lerp(start.Position, end.Position, .75f), nearEnd.Position);
    }

    [Theory]
    [InlineData(LauncherEdge.Top)]
    [InlineData(LauncherEdge.Bottom)]
    [InlineData(LauncherEdge.Left)]
    [InlineData(LauncherEdge.Right)]
    public void Favorite_events_reveal_without_moving_the_handle(LauncherEdge edge)
    {
        var origin = new Vector2(120, 80);
        var viewport = new Vector2(1200, 800);
        var content = new Vector2(330, 325);
        var hidden = LauncherDock.PlacePanel(edge, origin, viewport, 72, content, 1, false, true, default, 6);
        var open = LauncherDock.PlacePanel(edge, origin, viewport, 72, content, 1, true, true, default, 6);
        Assert.Equal(hidden.Position, open.Position + open.GripPosition);
        Assert.Equal(hidden.Size, open.GripSize);
    }

    [Fact]
    public void Floating_vertical_quick_bar_stays_visible_at_the_bottom_right()
    {
        var origin = new Vector2(50, 20);
        var viewport = new Vector2(300, 220);
        var panel = LauncherDock.Place(LauncherEdge.Right, origin, viewport, 50, 80, 1, 8, true, false, new(100, 100));
        Assert.Equal(origin + viewport, panel.Position + panel.Size);
        var lastButtonEnd = panel.ButtonsPosition.Y + 8 * panel.ButtonSize + 7 * panel.Gap;
        Assert.True(lastButtonEnd <= panel.Size.Y + .001f);
    }

    [Theory]
    [InlineData(3, 360, LauncherEdge.Left)]
    [InlineData(1197, 360, LauncherEdge.Right)]
    [InlineData(540, 3, LauncherEdge.Top)]
    [InlineData(540, 797, LauncherEdge.Bottom)]
    public void Dropping_near_an_edge_docks_the_bar_under_the_grab_point(int x, int y, LauncherEdge edge)
    {
        var origin = new Vector2(120, 80);
        var viewport = new Vector2(1200, 800);
        var pointer = origin + new Vector2(x, y);
        var grabCenter = pointer + new Vector2(8, 11);
        LauncherDock Place(PanelPlacement drop) => LauncherDock.Place(drop.Edge, origin, viewport, drop.Position.X,
            48, 1, 7, true, drop.Docked, drop.Position);

        var (placement, preview) = LauncherDock.DropAt(pointer, grabCenter, origin, viewport, 32, LauncherEdge.Top, Place);
        Assert.True(placement.Docked);
        Assert.Equal(edge, placement.Edge);
        var center = preview.Position + preview.GripPosition + preview.GripSize / 2;
        if (LauncherDock.IsHorizontal(edge)) Assert.Equal(grabCenter.X, center.X, 3);
        else Assert.Equal(grabCenter.Y, center.Y, 3);
    }

    [Fact]
    public void Dropping_away_from_edges_floats_the_panel_at_the_preview_position()
    {
        var origin = new Vector2(120, 80);
        var viewport = new Vector2(1200, 800);
        var pointer = origin + new Vector2(600, 400);
        LauncherDock Place(PanelPlacement drop) => LauncherDock.PlacePanel(drop.Edge, origin, viewport, drop.Position.X,
            new(250, 120), 1, true, drop.Docked, drop.Position, 6);

        var (placement, preview) = LauncherDock.DropAt(pointer, pointer, origin, viewport, 32, LauncherEdge.Right, Place);
        Assert.False(placement.Docked);
        Assert.Equal(LauncherEdge.Right, placement.Edge);
        Assert.Equal(pointer.X, preview.Position.X + preview.GripPosition.X + preview.GripSize.X / 2, 3);
        Assert.Equal(pointer.Y, preview.Position.Y + preview.GripPosition.Y + preview.GripSize.Y / 2, 3);
        Assert.Equal(preview, Place(placement));
    }
}

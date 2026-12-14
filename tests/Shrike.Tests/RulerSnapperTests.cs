using Shrike.Core.Capture;

namespace Shrike.Tests;

public class RulerSnapperTests
{
    private static readonly PixelBounds Monitor = new(0, 0, 1920, 1080);
    private const double R = 8;

    private static RulerSnapper Snapper(params PixelBounds[] windowsTopmostFirst) => new(windowsTopmostFirst, [Monitor]);

    [Fact]
    public void Snaps_to_a_nearby_window_edge()
    {
        var s = Snapper(new PixelBounds(100, 100, 400, 300)); // x 100..500, y 100..400
        var r = s.Snap(505, 250, R);
        Assert.Equal((500, 250), (r.X, r.Y));
        Assert.Equal(new SnapGuide(Vertical: true, At: 500, From: 100, To: 400), r.GuideX);
        Assert.Null(r.GuideY);
    }

    [Fact]
    public void Leaves_the_point_alone_when_nothing_is_close()
    {
        var r = Snapper(new PixelBounds(100, 100, 400, 300)).Snap(300, 250, R);
        Assert.Equal(new SnapResult(300, 250, null, null), r);
    }

    [Fact]
    public void Needs_to_be_beside_the_edge_not_just_in_line_with_it()
    {
        // In line with the window's right edge, but well below the window.
        var r = Snapper(new PixelBounds(100, 100, 400, 300)).Snap(502, 700, R);
        Assert.Equal(502, r.X);
        Assert.Null(r.GuideX);
    }

    [Fact]
    public void Near_a_corner_snaps_both_axes()
    {
        var r = Snapper(new PixelBounds(100, 100, 400, 300)).Snap(104, 396, R);
        Assert.Equal((100, 400), (r.X, r.Y));
        Assert.NotNull(r.GuideX);
        Assert.NotNull(r.GuideY);
    }

    [Fact]
    public void Picks_the_closer_of_two_edges()
    {
        // Two windows with a 6 px gap: 500 and 506. A point at 504 is nearer the second.
        var r = Snapper(new PixelBounds(100, 100, 400, 300), new PixelBounds(506, 100, 200, 300)).Snap(504, 200, R);
        Assert.Equal(506, r.X);
    }

    [Fact]
    public void Snapped_edges_measure_width_and_gap_exactly()
    {
        var a = new PixelBounds(100, 100, 400, 300);
        var b = new PixelBounds(530, 100, 200, 300);
        var s = Snapper(a, b);
        var left = s.Snap(103, 200, R).X;
        var right = s.Snap(497, 200, R).X;
        var next = s.Snap(527, 200, R).X;
        Assert.Equal(a.Width, new RulerLine(left, 200, right, 200).Length);
        Assert.Equal(30, new RulerLine(right, 200, next, 200).Length);
    }

    [Fact]
    public void Ignores_an_edge_hidden_under_a_higher_window()
    {
        // The bottom window's right edge at x=500 runs under the top window (x 400..700).
        var top = new PixelBounds(400, 0, 300, 600);
        var bottom = new PixelBounds(100, 100, 400, 300);
        var r = Snapper(top, bottom).Snap(503, 250, R);
        Assert.Equal(503, r.X);
        Assert.Null(r.GuideX);
    }

    [Fact]
    public void Guide_covers_only_the_visible_part_of_the_edge()
    {
        // The left edge (x=100, y 100..400) is covered from y=200 down by a higher window at x 50..150.
        var top = new PixelBounds(50, 200, 100, 300);
        var bottom = new PixelBounds(100, 100, 400, 300);
        var r = Snapper(top, bottom).Snap(97, 150, R);
        Assert.Equal(new SnapGuide(true, 100, 100, 200), r.GuideX);
    }

    [Fact]
    public void Screen_edges_snap_too()
    {
        var r = Snapper().Snap(1915, 5, R);
        Assert.Equal((1920, 0), (r.X, r.Y));
    }

    [Fact]
    public void Turned_off_it_never_snaps_and_says_so()
    {
        var s = Snapper(new PixelBounds(100, 100, 400, 300));
        var changes = 0;
        s.Changed += () => changes++;
        s.Enabled = false;
        Assert.Equal(new SnapResult(503, 250, null, null), s.Snap(503, 250, R));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Board_reports_the_end_being_dragged()
    {
        var board = new RulerBoard();
        Assert.Null(board.SelectedEnd);
        board.Press(10, 10, R, startNew: true);
        board.Drag(90, 10, constrain: false);
        Assert.Equal((90, 10), board.SelectedEnd);
        board.Release();

        board.Press(50, 10, R); // on the line → whole ruler, no single end
        Assert.Null(board.SelectedEnd);
    }
}

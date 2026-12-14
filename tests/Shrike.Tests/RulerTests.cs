using Shrike.Core.Capture;

namespace Shrike.Tests;

public class RulerLineTests
{
    [Fact]
    public void Horizontal_ruler_reads_whole_pixels()
    {
        var l = new RulerLine(100, 50, 340, 50);
        Assert.Equal(240, l.Length);
        Assert.True(l.IsAxisAligned);
        Assert.Equal("240 px", l.Label);
        Assert.Null(l.Detail);
        Assert.Equal("240 px", l.Describe());
    }

    [Fact]
    public void Direction_does_not_change_the_reading()
    {
        Assert.Equal(new RulerLine(0, 0, 0, 80).Label, new RulerLine(0, 80, 0, 0).Label);
        Assert.Equal(new RulerLine(0, 0, 30, 40).Label, new RulerLine(30, 40, 0, 0).Label);
    }

    [Fact]
    public void Diagonal_shows_run_rise_and_angle()
    {
        var l = new RulerLine(10, 10, 40, 50); // 30 × 40 → 50
        Assert.Equal(50, l.Length, 6);
        Assert.False(l.IsAxisAligned);
        Assert.Equal("50 px", l.Label);
        Assert.Equal("30 × 40  ·  53.1°", l.Detail);
        Assert.Equal("50 px (30 × 40, 53.1°)", l.Describe());
    }

    [Fact]
    public void Diagonal_length_has_one_decimal()
    {
        Assert.Equal("1.4 px", new RulerLine(0, 0, 1, 1).Label);
    }

    [Fact]
    public void Works_on_monitors_left_of_the_primary()
    {
        var l = new RulerLine(-1920, 200, -1720, 200);
        Assert.Equal("200 px", l.Label);
    }

    [Fact]
    public void Constrain_snaps_to_the_nearer_axis()
    {
        Assert.Equal((150, 10), RulerLine.Constrain((10, 10), (150, 30)));  // mostly horizontal
        Assert.Equal((10, -90), RulerLine.Constrain((10, 10), (25, -90)));  // mostly vertical
    }

    [Fact]
    public void DistanceTo_measures_to_the_segment_not_the_infinite_line()
    {
        var l = new RulerLine(0, 0, 100, 0);
        Assert.Equal(5, l.DistanceTo(50, 5), 6);
        Assert.Equal(5, l.DistanceTo(105, 0), 6);  // past the end → distance to the end point
        Assert.Equal(5, new RulerLine(3, 4, 3, 4).DistanceTo(0, 0), 6); // degenerate segment
    }
}

public class RulerBoardTests
{
    private const double Grab = 6;

    private static RulerBoard Draw(params (int X1, int Y1, int X2, int Y2)[] lines)
    {
        var board = new RulerBoard();
        foreach (var (x1, y1, x2, y2) in lines)
        {
            board.Press(x1, y1, Grab, startNew: true);
            board.Drag(x2, y2, constrain: false);
            board.Release();
        }
        return board;
    }

    [Fact]
    public void Drag_on_empty_space_draws_a_ruler()
    {
        var board = Draw((10, 10, 110, 10));
        Assert.Equal([new RulerLine(10, 10, 110, 10)], board.Lines);
        Assert.Equal(0, board.Selected);
        Assert.False(board.IsDragging);
    }

    [Fact]
    public void A_click_without_moving_leaves_nothing_behind()
    {
        var board = new RulerBoard();
        board.Press(10, 10, Grab);
        board.Release();
        Assert.Empty(board.Lines);
        Assert.Equal(-1, board.Selected);
    }

    [Fact]
    public void Rulers_accumulate()
    {
        var board = Draw((0, 0, 100, 0), (0, 50, 0, 150));
        Assert.Equal(2, board.Lines.Count);
        Assert.Equal(1, board.Selected);
    }

    [Fact]
    public void Shift_drag_keeps_the_new_ruler_straight()
    {
        var board = new RulerBoard();
        board.Press(10, 10, Grab);
        board.Drag(200, 17, constrain: true);
        board.Release();
        Assert.Equal(new RulerLine(10, 10, 200, 10), board.Lines[0]);
    }

    [Fact]
    public void Pressing_an_end_drags_that_end_only()
    {
        var board = Draw((0, 0, 100, 0));
        board.Press(2, 1, Grab);          // near the start
        board.Drag(0, 40, constrain: false);
        board.Release();
        Assert.Equal([new RulerLine(0, 40, 100, 0)], board.Lines);
    }

    [Fact]
    public void Pressing_the_line_moves_the_whole_ruler()
    {
        var board = Draw((0, 0, 100, 0));
        board.Press(50, 2, Grab);         // on the line, away from the ends
        board.Drag(60, 32, constrain: false);
        board.Release();
        Assert.Equal([new RulerLine(10, 30, 110, 30)], board.Lines);
    }

    [Fact]
    public void Shift_while_moving_a_ruler_keeps_it_on_one_axis()
    {
        var board = Draw((0, 0, 100, 0));
        board.Press(50, 0, Grab);
        board.Drag(53, 40, constrain: true);
        Assert.Equal(new RulerLine(0, 40, 100, 40), board.Lines[0]);
    }

    [Fact]
    public void Ends_win_over_lines_and_newer_wins_over_older()
    {
        var board = Draw((0, 0, 100, 0), (100, 0, 100, 100));
        // (100,0) is the end of ruler 0 and the start of ruler 1: the newer one is on top.
        Assert.Equal(new RulerHit(1, RulerHandle.Start), board.HitTest(100, 0, Grab));
        Assert.Equal(new RulerHit(0, RulerHandle.Body), board.HitTest(50, 3, Grab));
        Assert.Null(board.HitTest(50, 50, Grab));
    }

    [Fact]
    public void Pressing_an_end_grabs_it_unless_starting_new()
    {
        var board = Draw((0, 0, 100, 0));
        board.Press(100, 0, Grab);
        board.Release();
        Assert.Single(board.Lines);       // grabbed the end, drew nothing

        board.Press(100, 0, Grab, startNew: true);
        board.Drag(100, 60, constrain: false);
        board.Release();
        Assert.Equal([new RulerLine(0, 0, 100, 0), new RulerLine(100, 0, 100, 60)], board.Lines);
    }

    [Fact]
    public void Nudge_moves_the_end_last_drawn()
    {
        var board = Draw((0, 0, 100, 0));
        Assert.True(board.Nudge(1, 0));
        Assert.Equal(new RulerLine(0, 0, 101, 0), board.Lines[0]);
    }

    [Fact]
    public void Nudge_moves_the_part_last_grabbed()
    {
        var board = Draw((0, 0, 100, 0));
        board.Press(0, 0, Grab);
        board.Release();                  // a click on the start selects it
        board.Nudge(0, -10);
        Assert.Equal(new RulerLine(0, -10, 100, 0), board.Lines[0]);

        board.Press(50, -5, Grab);
        board.Release();                  // a click on the line selects the whole ruler
        board.Nudge(5, 5);
        Assert.Equal(new RulerLine(5, -5, 105, 5), board.Lines[0]);
    }

    [Fact]
    public void Nudge_with_nothing_selected_is_a_no_op()
    {
        Assert.False(new RulerBoard().Nudge(1, 0));
    }

    [Fact]
    public void Remove_selected_then_select_the_newest_left()
    {
        var board = Draw((0, 0, 10, 0), (0, 20, 10, 20), (0, 40, 10, 40));
        board.Press(5, 20, Grab);
        board.Release();
        Assert.Equal(1, board.Selected);

        Assert.True(board.RemoveSelected());
        Assert.Equal([new RulerLine(0, 0, 10, 0), new RulerLine(0, 40, 10, 40)], board.Lines);
        Assert.Equal(1, board.Selected);

        board.RemoveSelected();
        board.RemoveSelected();
        Assert.Empty(board.Lines);
        Assert.False(board.RemoveSelected());
    }

    [Fact]
    public void Changed_fires_for_each_edit()
    {
        var board = new RulerBoard();
        var changes = 0;
        board.Changed += () => changes++;
        board.Press(0, 0, Grab);
        board.Drag(10, 0, constrain: false);
        board.Drag(10, 0, constrain: false); // no movement → no redraw
        board.Release();
        Assert.Equal(3, changes);
    }

    [Fact]
    public void Describe_lists_every_ruler_oldest_first()
    {
        var board = Draw((0, 0, 120, 0), (0, 0, 30, 40));
        Assert.Equal($"120 px{Environment.NewLine}50 px (30 × 40, 53.1°)", board.Describe());
    }
}

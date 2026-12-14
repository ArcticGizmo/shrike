namespace Shrike.Core.Capture;

/// <summary>Which part of a ruler a pointer is over or dragging.</summary>
public enum RulerHandle
{
    Start,
    End,
    /// <summary>The line itself, away from either end — dragging it moves the whole ruler.</summary>
    Body,
}

/// <summary>A hit on a ruler: which one (index into <see cref="RulerBoard.Lines"/>) and which part.</summary>
public readonly record struct RulerHit(int Index, RulerHandle Handle);

/// <summary>
/// The rulers drawn during one Measure session, shared by the overlay on every monitor so a ruler dragged
/// from one screen to another stays one line. Like the region picker's session it works only in physical
/// pixels; each overlay maps to and from its own DIP space. UI-free, so the editing rules are unit-tested.
/// </summary>
/// <remarks>
/// A press on empty space starts a new ruler; a press on an existing ruler's end grabs that end, and on its
/// line grabs the whole ruler. The last ruler touched is <see cref="Selected"/>: arrow-key nudges and
/// Delete act on it.
/// </remarks>
public sealed class RulerBoard
{
    private readonly List<RulerLine> _lines = [];
    private RulerHandle _handle = RulerHandle.End;  // the part a nudge moves; what's dragged during a drag
    private bool _isNew;                            // the drag in progress created its ruler
    private (int X, int Y) _grabAt;                 // body drag: where the press landed …
    private RulerLine _grabbed;                     // … and the ruler as it was then

    public IReadOnlyList<RulerLine> Lines => _lines;

    /// <summary>Index of the selected ruler (the last one drawn or touched), or -1 when there's none.</summary>
    public int Selected { get; private set; } = -1;

    /// <summary>The part of the selected ruler that arrow keys nudge (and that's being dragged, mid-drag).</summary>
    public RulerHandle SelectedHandle => _handle;

    public bool IsDragging { get; private set; }

    /// <summary>Where the selected ruler's active end is, or null when there's no selection or the whole
    /// ruler (not an end) is what's selected.</summary>
    public (int X, int Y)? SelectedEnd
    {
        get
        {
            if (Selected < 0) return null;
            var l = _lines[Selected];
            return _handle switch
            {
                RulerHandle.Start => (l.X1, l.Y1),
                RulerHandle.End => (l.X2, l.Y2),
                _ => null,
            };
        }
    }

    /// <summary>Raised after every change, so each monitor's overlay can redraw.</summary>
    public event Action? Changed;

    /// <summary>The ruler part under a point, if any within <paramref name="radius"/> physical pixels. Ends
    /// beat lines, and newer rulers beat older ones (they're drawn on top).</summary>
    public RulerHit? HitTest(int x, int y, double radius)
    {
        var r2 = radius * radius;
        for (var i = _lines.Count - 1; i >= 0; i--)
        {
            var l = _lines[i];
            if (DistSq(l.X2, l.Y2, x, y) <= r2) return new RulerHit(i, RulerHandle.End);
            if (DistSq(l.X1, l.Y1, x, y) <= r2) return new RulerHit(i, RulerHandle.Start);
        }
        for (var i = _lines.Count - 1; i >= 0; i--)
        {
            if (_lines[i].DistanceTo(x, y) <= radius) return new RulerHit(i, RulerHandle.Body);
        }
        return null;
    }

    /// <summary>Pointer down: grab whatever ruler part is under the point, or start a new ruler there.
    /// <paramref name="startNew"/> (Ctrl) always starts a new ruler, so one can begin on another's end.</summary>
    public void Press(int x, int y, double grabRadius, bool startNew = false)
    {
        if (IsDragging) return;

        if (!startNew && HitTest(x, y, grabRadius) is { } hit)
        {
            Selected = hit.Index;
            _handle = hit.Handle;
            _isNew = false;
        }
        else
        {
            _lines.Add(new RulerLine(x, y, x, y));
            Selected = _lines.Count - 1;
            _handle = RulerHandle.End;
            _isNew = true;
        }

        _grabAt = (x, y);
        _grabbed = _lines[Selected];
        IsDragging = true;
        Changed?.Invoke();
    }

    /// <summary>Pointer moved mid-drag. <paramref name="constrain"/> (Shift) keeps an end level or plumb with
    /// the other end, or a moved ruler on the axis it's mostly moving along.</summary>
    public void Drag(int x, int y, bool constrain)
    {
        if (!IsDragging || Selected < 0) return;

        var l = _lines[Selected];
        switch (_handle)
        {
            case RulerHandle.End:
            {
                var (ex, ey) = constrain ? RulerLine.Constrain((l.X1, l.Y1), (x, y)) : (x, y);
                l = l with { X2 = ex, Y2 = ey };
                break;
            }
            case RulerHandle.Start:
            {
                var (sx, sy) = constrain ? RulerLine.Constrain((l.X2, l.Y2), (x, y)) : (x, y);
                l = l with { X1 = sx, Y1 = sy };
                break;
            }
            case RulerHandle.Body:
            {
                var (dx, dy) = constrain
                    ? RulerLine.Constrain((0, 0), (x - _grabAt.X, y - _grabAt.Y))
                    : (x - _grabAt.X, y - _grabAt.Y);
                l = _grabbed.Offset(dx, dy);
                break;
            }
        }

        if (l == _lines[Selected]) return;
        _lines[Selected] = l;
        Changed?.Invoke();
    }

    /// <summary>Pointer up: end the drag. A click that never moved doesn't leave a zero-length ruler behind.</summary>
    public void Release()
    {
        if (!IsDragging) return;
        IsDragging = false;

        if (_isNew && Selected >= 0 && _lines[Selected].IsEmpty)
        {
            _lines.RemoveAt(Selected);
            Selected = _lines.Count - 1;
            _handle = RulerHandle.End;
        }
        _isNew = false;
        Changed?.Invoke();
    }

    /// <summary>Move the selected ruler's active part by a few pixels (arrow keys) for pixel-exact placement.
    /// Returns false if there was nothing to move.</summary>
    public bool Nudge(int dx, int dy)
    {
        if (IsDragging || Selected < 0 || (dx == 0 && dy == 0)) return false;

        var l = _lines[Selected];
        _lines[Selected] = _handle switch
        {
            RulerHandle.Start => l with { X1 = l.X1 + dx, Y1 = l.Y1 + dy },
            RulerHandle.End => l with { X2 = l.X2 + dx, Y2 = l.Y2 + dy },
            _ => l.Offset(dx, dy),
        };
        Changed?.Invoke();
        return true;
    }

    /// <summary>Delete the selected ruler; the newest remaining one becomes selected. False if none.</summary>
    public bool RemoveSelected() => RemoveAt(Selected);

    /// <summary>Delete one ruler (right-click). False if the index is out of range or a drag is under way.</summary>
    public bool RemoveAt(int index)
    {
        if (IsDragging || index < 0 || index >= _lines.Count) return false;
        _lines.RemoveAt(index);
        Selected = _lines.Count - 1;
        _handle = RulerHandle.End;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Every ruler as text, one per line, oldest first — what Ctrl+C puts on the clipboard.</summary>
    public string Describe() => string.Join(Environment.NewLine, _lines.Select(l => l.Describe()));

    private static double DistSq(int ax, int ay, int bx, int by)
    {
        double dx = ax - bx, dy = ay - by;
        return dx * dx + dy * dy;
    }
}

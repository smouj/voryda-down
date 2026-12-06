using System.Drawing.Drawing2D;

namespace AreaDown.App;

/// <summary>A two-handle range selector for choosing a video segment.</summary>
internal sealed class ClipTimelineControl : Control
{
    private static readonly Color TrackColor = Color.FromArgb(222, 228, 231);
    private static readonly Color SelectionColor = Color.FromArgb(31, 139, 84);
    private static readonly Color ScaleColor = Color.FromArgb(112, 121, 130);
    private static readonly Font MarkerFont = new("Segoe UI", 7.5f, FontStyle.Bold);
    private static readonly Font ScaleFont = new("Segoe UI", 7.5f);
    private TimeSpan _duration = TimeSpan.FromMinutes(1);
    private TimeSpan _start;
    private TimeSpan _end = TimeSpan.FromMinutes(1);
    private DragHandle _dragging;
    private DragHandle _activeHandle = DragHandle.Start;

    public event EventHandler? RangeChanged;
    public TimeSpan StartTime => _start;
    public TimeSpan EndTime => _end;
    public TimeSpan Duration => _duration;

    public ClipTimelineControl()
    {
        DoubleBuffered = true;
        Height = 56;
        MinimumSize = new Size(200, 54);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
        AccessibleName = "Selector del fragmento de video";
        AccessibleDescription = "Arrastra I (inicio) o F (fin). Si cruzas un marcador, los dos se intercambian. Usa izquierda o derecha para mover el marcador un segundo, Mayús para cinco segundos y arriba o abajo para cambiar de marcador.";
    }

    public void SetDuration(TimeSpan duration)
    {
        _duration = duration > TimeSpan.Zero ? duration : TimeSpan.FromMinutes(1);
        _start = TimeSpan.Zero;
        _end = _duration;
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetRange(TimeSpan start, TimeSpan end)
    {
        var minGap = TimeSpan.FromSeconds(Math.Min(1, _duration.TotalSeconds));
        _start = Clamp(start, TimeSpan.Zero, _duration - minGap);
        _end = Clamp(end, _start + minGap, _duration);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var track = TrackBounds;
        using var trackBrush = new SolidBrush(TrackColor);
        using var rangeBrush = new SolidBrush(SelectionColor);
        e.Graphics.FillRoundedRectangle(trackBrush, track, 4);
        var startX = XFor(_start);
        var endX = XFor(_end);
        e.Graphics.FillRoundedRectangle(rangeBrush, Rectangle.FromLTRB(startX, track.Top, Math.Max(startX + 2, endX), track.Bottom), 4);
        DrawHandle(e.Graphics, startX, track, _activeHandle == DragHandle.Start, "I");
        DrawHandle(e.Graphics, endX, track, _activeHandle == DragHandle.End, "F");
        var scaleY = Height - 17;
        TextRenderer.DrawText(e.Graphics, "0:00", ScaleFont, new Rectangle(0, scaleY, 62, 16), ScaleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(e.Graphics, FormatTime(_duration), ScaleFont, new Rectangle(Width - 68, scaleY, 68, 16), ScaleColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var startX = XFor(_start);
        var endX = XFor(_end);
        _activeHandle = _dragging = Math.Abs(e.X - startX) <= Math.Abs(e.X - endX) ? DragHandle.Start : DragHandle.End;
        Focus();
        Capture = true;
        UpdateFromMouse(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging != DragHandle.None && Capture) UpdateFromMouse(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = DragHandle.None;
        Capture = false;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        return key is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Up or Keys.Down)
        {
            _activeHandle = _activeHandle == DragHandle.Start ? DragHandle.End : DragHandle.Start;
            Invalidate();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode is not (Keys.Left or Keys.Right)) return;
        var amount = TimeSpan.FromSeconds(e.Shift ? 5 : 1);
        var delta = e.KeyCode == Keys.Right ? amount : -amount;
        var current = _activeHandle == DragHandle.Start ? _start : _end;
        SetActiveHandlePosition(current + delta);
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private Rectangle TrackBounds => new(10, Math.Max(20, Height / 2 - 4), Math.Max(1, Width - 20), 8);
    private int XFor(TimeSpan time) => TrackBounds.Left + (int)Math.Round(TrackBounds.Width * time.TotalSeconds / _duration.TotalSeconds);

    private void UpdateFromMouse(int x)
    {
        var track = TrackBounds;
        var ratio = Math.Clamp((double)(x - track.Left) / track.Width, 0, 1);
        var time = TimeSpan.FromSeconds(Math.Round(_duration.TotalSeconds * ratio));
        _activeHandle = _dragging;
        SetActiveHandlePosition(time);
    }

    private void SetActiveHandlePosition(TimeSpan target)
    {
        var oldStart = _start;
        var oldEnd = _end;
        var minGap = TimeSpan.FromSeconds(Math.Min(1, _duration.TotalSeconds));
        target = Clamp(target, TimeSpan.Zero, _duration);

        if (_activeHandle == DragHandle.Start)
        {
            if (target >= _end && target - _end >= minGap)
            {
                _start = _end;
                _end = target;
                _activeHandle = DragHandle.End;
                if (_dragging != DragHandle.None) _dragging = DragHandle.End;
            }
            else
                _start = Clamp(target, TimeSpan.Zero, _end - minGap);
        }
        else if (_activeHandle == DragHandle.End)
        {
            if (target <= _start && _start - target >= minGap)
            {
                _end = _start;
                _start = target;
                _activeHandle = DragHandle.Start;
                if (_dragging != DragHandle.None) _dragging = DragHandle.Start;
            }
            else
                _end = Clamp(target, _start + minGap, _duration);
        }

        if (_start == oldStart && _end == oldEnd) return;
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void DrawHandle(Graphics graphics, int x, Rectangle track, bool active, string label)
    {
        var bounds = new Rectangle(x - 10, track.Top - 8, 20, 24);
        using var brush = new SolidBrush(active ? SelectionColor : Color.White);
        using var pen = new Pen(SelectionColor, active ? 2.5f : 1.75f);
        graphics.FillEllipse(brush, bounds);
        graphics.DrawEllipse(pen, bounds);
        TextRenderer.DrawText(graphics, label, MarkerFont, bounds, active ? Color.White : SelectionColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private static string FormatTime(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");

    private static TimeSpan Clamp(TimeSpan value, TimeSpan minimum, TimeSpan maximum) => value < minimum ? minimum : value > maximum ? maximum : value;
    private enum DragHandle { None, Start, End }
}

internal static class GraphicsExtensions
{
    public static void FillRoundedRectangle(this Graphics graphics, Brush brush, Rectangle rectangle, int radius)
    {
        if (rectangle.Width <= 0 || rectangle.Height <= 0) return;
        if (rectangle.Width == 1 || rectangle.Height == 1)
        {
            graphics.FillRectangle(brush, rectangle);
            return;
        }
        var safeRadius = Math.Max(1, Math.Min(radius, Math.Min(rectangle.Width, rectangle.Height) / 2));
        var diameter = safeRadius * 2;
        using var path = new GraphicsPath();
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        graphics.FillPath(brush, path);
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

public enum PlanTool { Select, Wall, Room, Floor, Stairs, Landing }

/// <summary>
/// The flat drawing of a project, seen from above (from the 3D Modeler of Smart Tools): draw walls, rooms and floors, pick and drag them, pan with
/// the right or middle button, zoom with the wheel. It never changes the project: it raises <see cref="Changed"/> with the new elements.
/// </summary>
public sealed class PlanCanvas : FrameworkElement
{
    private const double Reach = 9;       // pixels
    private const double Foot = 0.3048;   // metres

    private IReadOnlyList<Element> _elements = [];
    private Point _centre = new(5, 4);        // the plan point in the middle of the view
    private double _metresPerPixel = 0.015;
    private bool _fitPending = true;

    private PlanTool _tool = PlanTool.Select;
    private readonly List<PlanPoint> _drawing = [];
    private PlanPoint? _hover;

    private Point? _pan;
    private Element? _dragOriginal, _dragPreview;
    private int _dragPoint = -1;
    private PlanPoint _dragFrom;
    private Point _pressedAt;

    public PlanCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    public string? SelectedId { get; private set; }

    /// <summary>Lengths in feet, and points land every 3 inches instead of every 10 cm.</summary>
    public bool Imperial { get; set; }

    /// <summary>A new wall or floor gets its materials and sizes from these.</summary>
    public Func<ElementKind, Element> Template { get; set; } = _ => throw new InvalidOperationException();

    public event Action<IReadOnlyList<Element>>? Changed;

    public event Action? SelectionChanged;

    public event Action<string>? Status;

    public PlanTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            _drawing.Clear();
            _hover = null;
            Cursor = value == PlanTool.Select ? Cursors.Arrow : Cursors.Cross;
            if (value != PlanTool.Select) Select(null);
            InvalidateVisual();
        }
    }

    public void Load(IReadOnlyList<Element> elements, bool fit)
    {
        _elements = elements;
        _dragOriginal = _dragPreview = null;
        if (SelectedId != null && elements.All(e => e.Id != SelectedId)) Select(null);
        if (fit)
        {
            _drawing.Clear();
            _fitPending = true;
        }
        InvalidateVisual();
    }

    private void Select(string? id)
    {
        if (SelectedId == id) return;
        SelectedId = id;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    private Point ToScreen(PlanPoint p) => new((p.X - _centre.X) / _metresPerPixel + ActualWidth / 2, (p.Z - _centre.Y) / _metresPerPixel + ActualHeight / 2);

    private PlanPoint ToPlan(Point s) => new((s.X - ActualWidth / 2) * _metresPerPixel + _centre.X, (s.Y - ActualHeight / 2) * _metresPerPixel + _centre.Y);

    private double ToGrid(double v)
    {
        double step = Imperial ? Foot / 4 : 0.1;
        return Math.Round(Math.Round(v / step) * step, 6);
    }

    /// <summary>A corner already drawn when one is near, else the grid; Shift keeps the stretch level or upright.</summary>
    private PlanPoint Snap(Point screen, string? except = null)
    {
        var raw = ToPlan(screen);
        var near = _elements.Where(e => e.Id != except).SelectMany(e => e.Points).Concat(_drawing)
            .Select(p => (Point: p, Distance: Construction.Distance(p, raw)))
            .Where(p => p.Distance <= Reach * _metresPerPixel)
            .OrderBy(p => p.Distance)
            .ToList();
        var result = near.Count > 0 ? near[0].Point : new PlanPoint(ToGrid(raw.X), ToGrid(raw.Z));
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _drawing.Count > 0 && _tool != PlanTool.Room)
        {
            var from = _drawing[^1];
            result = Math.Abs(raw.X - from.X) >= Math.Abs(raw.Z - from.Z) ? new(result.X, from.Z) : new(from.X, result.Z);
        }
        return result;
    }

    /// <summary>What lies under the point: a corner wins over a stretch, what was drawn later over what is under it.</summary>
    private (Element Element, int Point)? Hit(PlanPoint p)
    {
        double reach = Reach * _metresPerPixel;
        foreach (var e in _elements.Reverse())
            for (int k = 0; k < e.Points.Count; k++)
                if (Construction.Distance(e.Points[k], p) <= reach) return (e, k);
        foreach (var e in _elements.Where(e => !IsShape(e)).Reverse())
            if (Construction.Segments(e).Any(s => ToSegment(p, s.A, s.B) <= Math.Max(reach, e.Thickness / 2))) return (e, -1);
        foreach (var e in _elements.Where(IsShape).OrderBy(e => e.Kind == ElementKind.Floor ? 1 : 0).ThenByDescending(e => e.Base))
            if (Inside(p, e.Points)) return (e, -1);
        return null;
    }

    private static double ToSegment(PlanPoint p, PlanPoint a, PlanPoint b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z, length = dx * dx + dz * dz;
        double t = length < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Z - a.Z) * dz) / length, 0, 1);
        return Construction.Distance(p, new(a.X + t * dx, a.Z + t * dz));
    }

    private static bool Inside(PlanPoint p, IReadOnlyList<PlanPoint> ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if (ring[i].Z > p.Z != ring[j].Z > p.Z && p.X < (ring[j].X - ring[i].X) * (p.Z - ring[i].Z) / (ring[j].Z - ring[i].Z) + ring[i].X)
                inside = !inside;
        return inside;
    }

    // ============================================================ mouse

    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) => new PointHitTestResult(this, parameters.HitPoint);

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var at = e.GetPosition(this);
        e.Handled = true;
        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _pan = at;
            CaptureMouse();
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        _pressedAt = at;

        if (_tool == PlanTool.Select)
        {
            var hit = Hit(ToPlan(at));
            Select(hit?.Element.Id);
            if (hit is not { } found) return;
            (_dragOriginal, _dragPoint, _dragFrom) = (found.Element, found.Point, ToPlan(at));
            CaptureMouse();
            return;
        }

        if (e.ClickCount > 1 && _tool is PlanTool.Wall or PlanTool.Floor or PlanTool.Landing)
        {
            Finish(false);
            return;
        }
        if (_tool is PlanTool.Wall or PlanTool.Floor or PlanTool.Landing && _drawing.Count >= 3 && (ToScreen(_drawing[0]) - at).Length <= Reach * 1.3)
        {
            Finish(true);
            return;
        }
        var point = Snap(at);
        if (_drawing.Count > 0 && Construction.Distance(_drawing[^1], point) < 1e-6) return;
        _drawing.Add(point);
        if (_tool == PlanTool.Room && _drawing.Count == 2) FinishRoom();
        else if (_tool == PlanTool.Stairs && _drawing.Count == 2) Finish(false);   // foot and direction
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        if (_pan is { } last)
        {
            _centre = new(_centre.X - (at.X - last.X) * _metresPerPixel, _centre.Y - (at.Y - last.Y) * _metresPerPixel);
            _pan = at;
            InvalidateVisual();
            return;
        }
        if (_dragOriginal is { } original)
        {
            if (_dragPreview == null && (at - _pressedAt).Length < 4) return;
            var now = ToPlan(at);
            _dragPreview = _dragPoint >= 0
                ? original with { Points = original.Points.Select((p, i) => i == _dragPoint ? Snap(at, original.Id) : p).ToList() }
                : original with { Points = original.Points.Select(p => new PlanPoint(p.X + ToGrid(now.X - _dragFrom.X), p.Z + ToGrid(now.Z - _dragFrom.Z))).ToList() };
            InvalidateVisual();
            return;
        }
        if (_tool == PlanTool.Select) return;
        _hover = Snap(at);
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_pan != null && e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _pan = null;
            ReleaseMouseCapture();
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        if (_tool == PlanTool.Room && _drawing.Count == 1 && (e.GetPosition(this) - _pressedAt).Length > 8)
        {
            _drawing.Add(Snap(e.GetPosition(this)));   // dragged from corner to corner
            FinishRoom();
            return;
        }
        if (_dragOriginal == null) return;
        var preview = _dragPreview;
        _dragOriginal = _dragPreview = null;
        ReleaseMouseCapture();
        if (preview != null && Construction.Sanitize(preview) is { } safe && !(IsShape(safe) && Construction.Crosses(safe.Points)))
            Changed?.Invoke(_elements.Select(x => x.Id == safe.Id ? safe : x).ToList());
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _pan = null;
        _dragOriginal = _dragPreview = null;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var at = e.GetPosition(this);
        var before = ToPlan(at);
        _metresPerPixel = Math.Clamp(_metresPerPixel * (e.Delta > 0 ? 1 / 1.2 : 1.2), 0.002, 1);
        var after = ToPlan(at);
        _centre = new(_centre.X + before.X - after.X, _centre.Y + before.Z - after.Z);
        e.Handled = true;
        InvalidateVisual();
    }

    // ============================================================ keys and finishing

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.Handled = true;
        if (e.Key == Key.Escape && _drawing.Count > 0) _drawing.Clear();
        else if (e.Key == Key.Escape && SelectedId != null) Select(null);
        else if (e.Key == Key.Enter && _drawing.Count > 0) Finish(false);
        else if (e.Key == Key.Back && _drawing.Count > 0) _drawing.RemoveAt(_drawing.Count - 1);
        else if (e.Key is Key.Delete or Key.Back && SelectedId != null) Delete();
        else e.Handled = false;
        InvalidateVisual();
    }

    public void Delete()
    {
        if (SelectedId is not { } id) return;
        Select(null);
        Changed?.Invoke(_elements.Where(x => x.Id != id).ToList());
    }

    private void Finish(bool closed)
    {
        var kind = _tool switch { PlanTool.Floor => ElementKind.Floor, PlanTool.Landing => ElementKind.Landing, PlanTool.Stairs => ElementKind.Stairs, _ => ElementKind.Wall };
        if (kind is ElementKind.Floor or ElementKind.Landing && (_drawing.Count < 3 || Construction.Crosses(_drawing)))
        {
            Status?.Invoke(Loc.T("Str_Build_BadFloor"));
            return;
        }
        if (_drawing.Count < 2) return;
        var points = _drawing.ToList();
        _drawing.Clear();
        Add(Template(kind) with { Points = points, Closed = closed });
    }

    private void FinishRoom()
    {
        var (a, b) = (_drawing[0], _drawing[1]);
        _drawing.Clear();
        if (Math.Abs(a.X - b.X) > 1e-6 && Math.Abs(a.Z - b.Z) > 1e-6)
            Add(Template(ElementKind.Wall) with { Points = [a, new(b.X, a.Z), b, new(a.X, b.Z)], Closed = true });
        InvalidateVisual();
    }

    private void Add(Element element)
    {
        if (_elements.Count >= Construction.MaxElements) Status?.Invoke(Loc.T("Str_Build_TooMany"));
        else if (Construction.Sanitize(element) is { } safe) Changed?.Invoke(_elements.Append(safe).ToList());
        InvalidateVisual();
    }

    // ============================================================ drawing

    private Brush Theme(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    private void Fit()
    {
        if (ActualWidth < 10 || ActualHeight < 10) return;
        _fitPending = false;
        var all = _elements.SelectMany(e => e.Points).ToList();
        if (all.Count == 0)
        {
            (_centre, _metresPerPixel) = (new(5, 4), 12 / ActualWidth);
            return;
        }
        double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minZ = all.Min(p => p.Z), maxZ = all.Max(p => p.Z);
        _centre = new((minX + maxX) / 2, (minZ + maxZ) / 2);
        _metresPerPixel = Math.Clamp(Math.Max((maxX - minX + 1) / (ActualWidth * 0.85), (maxZ - minZ + 1) / (ActualHeight * 0.8)), 0.002, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_fitPending) Fit();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var line = Theme("CardBorder", Brushes.Gray);
        var text = Theme("TextPrimary", Brushes.Black);
        var faint = Theme("TextSecondary", Brushes.Gray);
        var accent = Theme("AccentColor", Brushes.SteelBlue);
        var back = Theme("CardBg", Brushes.White);

        // grid lines 1 m (or 1 ft) apart, thinned out when zoomed far
        double count = _metresPerPixel > 0.2 ? 10 : _metresPerPixel > 0.05 ? 5 : 1;
        double step = count * (Imperial ? Foot : 1);
        var thin = new Pen(line, 1);
        var min = ToPlan(new(0, 0));
        var max = ToPlan(new(ActualWidth, ActualHeight));
        for (double x = Math.Ceiling(min.X / step) * step; x <= max.X; x += step)
            dc.DrawLine(thin, new(Math.Round(ToScreen(new(x, 0)).X) + 0.5, 0), new(Math.Round(ToScreen(new(x, 0)).X) + 0.5, ActualHeight));
        for (double z = Math.Ceiling(min.Z / step) * step; z <= max.Z; z += step)
            dc.DrawLine(thin, new(0, Math.Round(ToScreen(new(0, z)).Y) + 0.5), new(ActualWidth, Math.Round(ToScreen(new(0, z)).Y) + 0.5));
        Write(dc, $"▦ {count:0} {(Imperial ? "ft" : "m")}", new(10, 8), faint);

        foreach (var item in _elements.OrderBy(e => e.Kind == ElementKind.Floor ? 0 : e.Kind == ElementKind.Wall ? 1 : 2 + e.Base))
        {
            var shown = _dragPreview?.Id == item.Id ? _dragPreview : item;
            bool picked = item.Id == SelectedId;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(ToScreen(shown.Points[0]), IsShape(shown), shown.Closed);
                g.PolyLineTo(shown.Points.Skip(1).Select(ToScreen).ToList(), true, false);
            }
            if (IsShape(shown))
            {
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(55, 90, 140, 220)), new Pen(picked ? accent : faint, picked ? 2 : 1), geometry);
                var middle = new PlanPoint(shown.Points.Average(p => p.X), shown.Points.Average(p => p.Z));
                Tag(dc, (shown.Kind == ElementKind.Landing ? "■ " : "") + Measured(Construction.Area(shown.Points), "m²"), ToScreen(middle), text, back);
            }
            else if (shown.Kind == ElementKind.Stairs) Flight(dc, Construction.Sanitize(shown) ?? shown, picked ? accent : text, text, back);
            else
            {
                var pen = new Pen(picked ? accent : text, Math.Max(3, shown.Thickness / _metresPerPixel))
                {
                    LineJoin = PenLineJoin.Miter, StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square,
                };
                dc.PushOpacity(0.75);
                dc.DrawGeometry(null, pen, geometry);
                dc.Pop();
                foreach (var (a, b) in Construction.Segments(shown)) Length(dc, a, b, text, back);
            }
            if (!picked) continue;
            foreach (var p in shown.Points)
            {
                var s = ToScreen(p);
                dc.DrawRectangle(back, new Pen(accent, 2), new Rect(s.X - 4.5, s.Y - 4.5, 9, 9));
            }
        }

        if (_drawing.Count == 0)
        {
            if (_tool != PlanTool.Select && _hover is { } only) dc.DrawEllipse(accent, null, ToScreen(only), 3.5, 3.5);
            return;
        }
        if (_tool == PlanTool.Stairs)
        {
            if (_hover is { } towards && Construction.Sanitize(Template(ElementKind.Stairs) with { Points = [_drawing[0], towards] }) is { } flight)
                Flight(dc, flight, accent, text, back);
            dc.DrawEllipse(accent, null, ToScreen(_drawing[0]), 4, 4);
            return;
        }
        var path = _drawing.ToList();
        if (_hover is { } hover)
        {
            if (_tool == PlanTool.Room) path = [path[0], new(hover.X, path[0].Z), hover, new(path[0].X, hover.Z), path[0]];
            else path.Add(hover);
        }
        var dashed = new Pen(accent, 2) { DashStyle = DashStyles.Dash };
        for (int i = 0; i + 1 < path.Count; i++)
        {
            dc.DrawLine(dashed, ToScreen(path[i]), ToScreen(path[i + 1]));
            Length(dc, path[i], path[i + 1], text, back);
        }
        dc.DrawEllipse(null, new Pen(accent, 2), ToScreen(_drawing[0]), 6, 6);
    }

    private static bool IsShape(Element e) => e.Kind is ElementKind.Floor or ElementKind.Landing;

    /// <summary>The treads as lines across, and an arrow with the number of steps at the top.</summary>
    private void Flight(DrawingContext dc, Element e, Brush edge, Brush text, Brush back)
    {
        PlanPoint a = e.Points[0], b = e.Points[1];
        double length = Construction.Distance(a, b);
        if (length < 1e-6) return;
        double ux = (b.X - a.X) / length, uz = (b.Z - a.Z) / length, half = e.Thickness / 2;
        Point At(double d, double side) => ToScreen(new(a.X + ux * d - uz * side, a.Z + uz * d + ux * side));
        var pen = new Pen(edge, 1.2);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(0, half), true, true);
            g.PolyLineTo([At(length, half), At(length, -half), At(0, -half)], true, false);
        }
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(60, 160, 160, 160)), pen, geometry);
        for (int i = 1; i < e.Steps; i++) dc.DrawLine(pen, At(i * e.Tread, half), At(i * e.Tread, -half));
        Tag(dc, $"▲ {e.Steps}", ToScreen(b), text, back);
    }

    private void Length(DrawingContext dc, PlanPoint a, PlanPoint b, Brush text, Brush back)
    {
        var (p, q) = (ToScreen(a), ToScreen(b));
        if ((q - p).Length >= 40) Tag(dc, Measured(Construction.Distance(a, b), "m"), new((p.X + q.X) / 2, (p.Y + q.Y) / 2), text, back);
    }

    private string Measured(double value, string metric)
    {
        var (unit, factor) = Units.Show(metric, Imperial);
        return $"{(decimal)value * factor:0.##} {unit}";
    }

    private void Tag(DrawingContext dc, string value, Point middle, Brush text, Brush back)
    {
        var formatted = Format(value, text);
        var at = new Point(middle.X - formatted.Width / 2, middle.Y - formatted.Height / 2);
        dc.DrawRoundedRectangle(back, null, new Rect(at.X - 4, at.Y - 1, formatted.Width + 8, formatted.Height + 2), 4, 4);
        dc.DrawText(formatted, at);
    }

    private void Write(DrawingContext dc, string value, Point at, Brush brush) => dc.DrawText(Format(value, brush), at);

    private FormattedText Format(string value, Brush brush)
        => new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}

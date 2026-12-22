using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The project raised in 3D. Drag to turn, drag with the right button to move, wheel to zoom.</summary>
public sealed class Stage3D : Border
{
    private readonly Viewport3D _viewport = new() { ClipToBounds = true };
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45, NearPlaneDistance = 0.1, FarPlaneDistance = 100_000 };
    private readonly ModelVisual3D _scene = new();

    private Point3D _target;
    private double _yaw = 35, _pitch = 40, _distance = 15;
    private Point _last;
    private bool _framed;

    public Stage3D()
    {
        Background = Brushes.Transparent;
        _viewport.Camera = _camera;
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(140, 140, 140)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(180, 180, 180), new Vector3D(-0.5, -1, -0.7)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(70, 70, 80), new Vector3D(0.8, -0.3, 0.6)));
        _viewport.Children.Add(new ModelVisual3D { Content = lights });
        _viewport.Children.Add(_scene);
        Child = _viewport;
    }

    /// <summary>The colour of what is seen: the last finish put on wins, else the material itself.</summary>
    private static Color Look(Element e)
        => e.Tile > 0 ? Color.FromRgb(86, 170, 165)
        : e.Paint > 0 ? Color.FromRgb(214, 222, 236)
        : e.Plaster > 0 ? Color.FromRgb(176, 168, 156)
        : e.Core switch
        {
            "brick" => Color.FromRgb(178, 92, 66),
            "chb" => Color.FromRgb(140, 142, 146),
            "drywall" => Color.FromRgb(225, 214, 190),
            "concrete" => Color.FromRgb(158, 160, 162),
            _ => Color.FromRgb(120, 130, 150),
        };

    /// <param name="frame">Point the camera at the whole project again.</param>
    public void Show(IReadOnlyList<Element> elements, bool frame)
    {
        var group = new Model3DGroup();
        foreach (var e in elements)
        {
            if (e.Kind == ElementKind.Floor) group.Children.Add(Slab(e));
            else if (e.Kind == ElementKind.Landing) group.Children.Add(Prism(e.Points, Math.Max(0, e.Base - Stairs.Slab), Math.Max(0.02, e.Base), Look(e)));
            else if (e.Kind == ElementKind.Stairs) Flight(group, e);
            else Wall(group, e);
        }
        _scene.Content = group;
        if ((frame || !_framed) && !group.Bounds.IsEmpty)
        {
            var b = group.Bounds;
            _target = new(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            _distance = Math.Max(4, Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ) * 1.4);
            _framed = true;
        }
        Aim();
    }

    private static void Wall(Model3DGroup group, Element e)
    {
        var segments = Construction.Segments(e).Where(s => Construction.Distance(s.A, s.B) > 1e-6).ToList();
        foreach (var (a, b) in segments)
        {
            double length = Construction.Distance(a, b), grow = e.Closed || segments.Count > 1 ? e.Thickness : 0;
            group.Children.Add(Box(a, b, -grow / 2, length + grow / 2, 0, e.Height, e.Thickness, Look(e)));
        }

        // doors and windows, spread evenly along the wall as panels
        var door = (Width: Construction.DoorWidth, Bottom: 0d, Height: Construction.DoorHeight, Color: Color.FromRgb(120, 82, 52));
        var glass = Color.FromRgb(96, 160, 220);
        double sill = Math.Min(0.9, Math.Max(0, e.Height - Construction.WindowHeight));
        var window = (Width: Construction.WindowWidth, Bottom: sill, Height: Construction.WindowHeight, Color: glass);
        var wide = window with { Width = Construction.WideWidth };
        var tall = (Width: Construction.TallWidth, Bottom: 0d, Height: e.Height, Color: glass);
        var openings = Enumerable.Repeat(door, e.Doors).Concat(Enumerable.Repeat(window, e.Windows))
            .Concat(Enumerable.Repeat(wide, e.Wide)).Concat(Enumerable.Repeat(tall, e.Tall)).ToList();
        double total = segments.Sum(s => Construction.Distance(s.A, s.B));
        for (int i = 0; i < openings.Count; i++)
        {
            var opening = openings[i];
            double at = total * (i + 0.5) / openings.Count;
            foreach (var (a, b) in segments)
            {
                double length = Construction.Distance(a, b);
                if (at > length) { at -= length; continue; }
                double width = Math.Min(opening.Width, length);
                double from = Math.Clamp(at - width / 2, 0, length - width);
                group.Children.Add(Box(a, b, from, from + width, opening.Bottom, Math.Min(e.Height, opening.Bottom + opening.Height), e.Thickness + 0.04, opening.Color));
                break;
            }
        }
    }

    private static void Flight(Model3DGroup group, Element e)
    {
        for (int i = 0; i < e.Steps; i++)
        {
            double top = e.Base + (i + 1) * e.Riser;
            group.Children.Add(Box(e.Points[0], e.Points[1], i * e.Tread, (i + 1) * e.Tread, Math.Max(0, top - e.Riser - Stairs.Slab), top, e.Thickness, Look(e)));
        }
    }

    /// <summary>A box along the stretch from a to b, between two distances from a and two heights.</summary>
    private static GeometryModel3D Box(PlanPoint a, PlanPoint b, double from, double to, double bottom, double top, double thickness, Color color)
    {
        double length = Construction.Distance(a, b), ux = (b.X - a.X) / length, uz = (b.Z - a.Z) / length;
        double nx = -uz * thickness / 2, nz = ux * thickness / 2;
        PlanPoint At(double d, int side) => new(a.X + ux * d + nx * side, a.Z + uz * d + nz * side);
        return Prism([At(from, 1), At(to, 1), At(to, -1), At(from, -1)], bottom, top, color);
    }

    private static GeometryModel3D Slab(Element e) => Prism(e.Points, -e.Height, 0, Look(e));

    /// <summary>An outline raised from one height to another.</summary>
    private static GeometryModel3D Prism(IReadOnlyList<PlanPoint> ring, double bottom, double top, Color color)
    {
        var mesh = new MeshGeometry3D();
        void Triangle(Point3D p, Point3D q, Point3D r)
        {
            int n = mesh.Positions.Count;
            mesh.Positions.Add(p);
            mesh.Positions.Add(q);
            mesh.Positions.Add(r);
            foreach (int i in new[] { n, n + 1, n + 2 }) mesh.TriangleIndices.Add(i);
        }
        Point3D At(PlanPoint p, double y) => new(p.X, y, p.Z);
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            Triangle(At(a, bottom), At(b, bottom), At(b, top));
            Triangle(At(a, bottom), At(b, top), At(a, top));
        }
        foreach (var (a, b, c) in Triangulate(ring))
        {
            Triangle(At(a, top), At(b, top), At(c, top));
            Triangle(At(c, bottom), At(b, bottom), At(a, bottom));
        }
        var material = new DiffuseMaterial(new SolidColorBrush(color));
        return new GeometryModel3D(mesh, material) { BackMaterial = material };   // the outline may run either way round
    }

    /// <summary>Ear clipping, for an outline that does not cross itself.</summary>
    private static IEnumerable<(PlanPoint, PlanPoint, PlanPoint)> Triangulate(IReadOnlyList<PlanPoint> outline)
    {
        static double Turn(PlanPoint a, PlanPoint b, PlanPoint c) => (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
        var ring = outline.ToList();
        double area = Enumerable.Range(0, ring.Count).Sum(i => ring[i].X * ring[(i + 1) % ring.Count].Z - ring[(i + 1) % ring.Count].X * ring[i].Z);
        if (area < 0) ring.Reverse();
        while (ring.Count > 3)
        {
            int n = ring.Count, ear = -1;
            for (int i = 0; i < n && ear < 0; i++)
            {
                PlanPoint a = ring[(i + n - 1) % n], b = ring[i], c = ring[(i + 1) % n];
                if (Turn(a, b, c) <= 0) continue;
                if (!ring.Any(p => p != a && p != b && p != c && Turn(a, b, p) >= 0 && Turn(b, c, p) >= 0 && Turn(c, a, p) >= 0)) ear = i;
            }
            if (ear < 0) break;
            yield return (ring[(ear + n - 1) % n], ring[ear], ring[(ear + 1) % n]);
            ring.RemoveAt(ear);
        }
        if (ring.Count == 3) yield return (ring[0], ring[1], ring[2]);
    }

    private void Aim()
    {
        double yaw = _yaw * Math.PI / 180, pitch = _pitch * Math.PI / 180;
        var back = new Vector3D(Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch), Math.Cos(pitch) * Math.Cos(yaw)) * _distance;
        _camera.Position = _target + back;
        _camera.LookDirection = -back;
        _camera.UpDirection = new(0, 1, 0);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        _last = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        var at = e.GetPosition(this);
        var move = at - _last;
        _last = at;
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _yaw -= move.X * 0.4;
            _pitch = Math.Clamp(_pitch + move.Y * 0.4, 2, 89);
        }
        else
        {
            var forward = _camera.LookDirection;
            forward.Normalize();
            var right = Vector3D.CrossProduct(forward, new(0, 1, 0));
            right.Normalize();
            var up = Vector3D.CrossProduct(right, forward);
            double scale = _distance / Math.Max(1, ActualHeight);
            _target += -right * move.X * scale + up * move.Y * scale;
        }
        Aim();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        _distance = Math.Clamp(_distance * (e.Delta > 0 ? 1 / 1.15 : 1.15), 1, 20_000);
        e.Handled = true;
        Aim();
    }
}

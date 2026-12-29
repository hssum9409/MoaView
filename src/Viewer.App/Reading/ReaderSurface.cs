using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Viewer.Core;

namespace Viewer.App;

// Static pages stay in the 2D renderer (vector glyphs at display DPI). Only the
// leaf being turned is mapped to a two-sided curved mesh, for one short transition.
internal sealed class ReaderSurface : Grid
{
    private readonly Image _sheet = new() { Stretch = Stretch.Fill };
    private readonly Viewport3D _turn = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly LinearGradientBrush _foldShadow = new()
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
        GradientStops =
        {
            new(Colors.Transparent, 0), new(Color.FromArgb(13,0,0,0), 0.36),
            new(Color.FromArgb(43,0,0,0), 0.50), new(Color.FromArgb(12,0,0,0), 0.64), new(Colors.Transparent, 1)
        }
    };
    private readonly Stopwatch _time = new();
    private readonly List<PageLink> _links = [];
    private DrawingImage? _current;
    private MeshGeometry3D? _mesh;
    private const int Segments = 32;
    private double _side, _hinge, _leafWidth;
    private PageSlot _slot;
    private bool HasSpine => Paired || _slot != PageSlot.Full;
    private PaperPage? _first, _second;
    private Brush _paper = Brushes.White;
    internal bool Turning => _mesh != null;
    internal Vector Offset { get; private set; }
    internal double Zoom { get; private set; } = 1;
    internal bool Pannable { get; private set; }
    internal bool Paired => _second != null;
    internal double LayoutWidth => Math.Max(FirstRect.Width, Paired ? SecondRect.Width : 0) * (HasSpine ? 2 : 1);
    internal Rect FirstRect { get; private set; }
    internal Rect SecondRect { get; private set; }
    internal IReadOnlyList<PageLink> Links => _links;

    public ReaderSurface()
    {
        _foldShadow.Freeze();
        Background = Brushes.Transparent;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(_sheet, BitmapScalingMode.HighQuality);
        TextOptions.SetTextRenderingMode(_sheet, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(_sheet, TextFormattingMode.Ideal);
        _sheet.IsHitTestVisible = false;
        Children.Add(_sheet);
        Children.Add(_turn);
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, _) => { Stop(); if (_first != null) Compose(); };
    }

    public void Present(PaperPage first, PaperPage? second, PageSlot slot, Brush paper, int turn, double zoom, bool resetOffset)
    {
        Stop();
        var previous = _current;
        bool hadSpine = HasSpine;
        var previousRect = FirstRect;
        _first = first;
        _second = second;
        _paper = paper;
        _slot = slot;
        Zoom = zoom;
        if (resetOffset) Offset = default;
        Compose();
        if (turn != 0 && previous != null && _current != null && ActualWidth > 0 && ActualHeight > 0 &&
            SystemParameters.ClientAreaAnimation && IsVisible && Zoom == 1)
            Begin(previous, _current, turn, hadSpine, previousRect);
    }

    public void ClearPages()
    {
        Stop();
        _first = _second = null;
        _sheet.Source = _current = null;
        _links.Clear();
        Pannable = false;
        Offset = default;
    }

    public void Pan(Vector to)
    {
        Stop();
        Offset = to;
        Compose();
    }

    private void Compose()
    {
        if (_first == null || ActualWidth < 1 || ActualHeight < 1) return;
        _links.Clear();
        double w = ActualWidth, h = ActualHeight;
        double maxAspect = Math.Max(_first.Aspect, _second?.Aspect ?? 0);
        double height = Math.Min(h, w / (HasSpine ? 2 : 1) / maxAspect) * Zoom;
        double firstWidth = height * _first.Aspect, secondWidth = height * (_second?.Aspect ?? 0);
        // Pin both inside edges to the same spine, even when pages differ
        // in size. Only the occupied area contributes to the zoom pan limits.
        double start = _slot == PageSlot.Right ? w / 2 : HasSpine ? w / 2 - firstWidth : (w - firstWidth) / 2;
        double minX = Math.Min(0, w - start - firstWidth - secondWidth), maxX = Math.Max(0, -start);
        double dy = Math.Max(0, (height - h) / 2);
        Pannable = maxX - minX > 0.4 || dy > 0.4;
        Offset = new Vector(Math.Clamp(Offset.X, minX, maxX), Math.Clamp(Offset.Y, -dy, dy));
        double x = start + Offset.X, y = (h - height) / 2 + Offset.Y;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var stage = new Rect(0, 0, w, h);
            dc.PushClip(new RectangleGeometry(stage));
            dc.DrawRectangle(_paper, null, stage);
            void Draw(PaperPage page, Rect rect)
            {
                dc.DrawImage(page.Art, rect);
                foreach (var link in page.Links)
                {
                    var bounds = link.Bounds;
                    bounds.Scale(rect.Width / page.Art.Width, rect.Height / page.Art.Height);
                    bounds.Offset(rect.Left, rect.Top);
                    _links.Add(new(bounds, link.Block));
                }
            }
            Draw(_first, FirstRect = new Rect(x, y, firstWidth, height));
            SecondRect = Rect.Empty;
            if (_second != null)
            {
                double fold = x + firstWidth;
                Draw(_second, SecondRect = new Rect(fold, y, secondWidth, height));
                double shade = Math.Min(25, Math.Min(firstWidth, secondWidth) * 0.08);
                dc.DrawRectangle(_foldShadow, null, new Rect(fold - shade, y, 2 * shade, height));
            }
            dc.Pop();
        }
        drawing.Freeze();
        _current = new DrawingImage(drawing);
        _current.Freeze();
        _sheet.Source = _current;
    }

    private void Begin(DrawingImage old, DrawingImage next, int direction, bool hadSpine, Rect previousRect)
    {
        double w = ActualWidth, h = ActualHeight;
        _side = Math.Sign(direction);
        // A blank half still turns around the spine. A full-width single
        // page or panorama turns as one sheet instead.
        bool spread = hadSpine && HasSpine;
        if (hadSpine) previousRect = new Rect(0, 0, w, h);
        _leafWidth = spread ? w / 2 : previousRect.Width;
        _hinge = spread ? w / 2 : _side > 0 ? previousRect.Left : previousRect.Right;
        if (spread)
        {
            var still = new DrawingGroup();
            using (var dc = still.Open())
            {
                dc.DrawImage(next, new Rect(0, 0, w, h));
                dc.PushClip(new RectangleGeometry(new Rect(_side > 0 ? 0 : w / 2, 0, w / 2, h)));
                dc.DrawImage(old, new Rect(0, 0, w, h));
                dc.Pop();
            }
            _sheet.Source = new DrawingImage(still);
        }
        Material Face(DrawingImage image, bool back)
        {
            bool right = _side > 0 ^ back;
            var brush = new ImageBrush(image)
            {
                Stretch = Stretch.Fill,
                Viewbox = spread ? new Rect(right ? 0.5 : 0, 0, 0.5, 1) :
                    new Rect(previousRect.Left / w, 0, previousRect.Width / w, 1)
            };
            if (back) brush.RelativeTransform = new ScaleTransform(-1, 1, 0.5, 0.5);
            RenderOptions.SetCachingHint(brush, CachingHint.Cache);
            brush.Freeze();
            return new DiffuseMaterial(brush);
        }
        _mesh = new MeshGeometry3D();
        for (int i = 0; i <= Segments; i++)
        {
            double u = i / (double)Segments;
            if (_side < 0) u = 1 - u;
            _mesh.TextureCoordinates.Add(new Point(u, 0));
            _mesh.TextureCoordinates.Add(new Point(u, 1));
            if (i == Segments) continue;
            int k = i * 2;
            int[] quad = _side > 0 ? [k, k+1, k+2, k+2, k+1, k+3] : [k, k+2, k+1, k+2, k+3, k+1];
            foreach (int index in quad) _mesh.TriangleIndices.Add(index);
        }
        var page = new GeometryModel3D(_mesh, Face(old, false)) { BackMaterial = spread ? Face(next, true) : null };
        var world = new Model3DGroup();
        world.Children.Add(new AmbientLight(Color.FromRgb(186, 186, 186)));
        world.Children.Add(new DirectionalLight(Color.FromRgb(83, 83, 83), new Vector3D(-0.45, 0, -1)));
        world.Children.Add(page);
        const double fov = 19;
        double depth = w / (2 * Math.Tan(Math.PI * fov / 360));
        _turn.Camera = new PerspectiveCamera(new Point3D(w / 2, h / 2, depth), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), fov);
        _turn.Children.Add(new ModelVisual3D { Content = world });
        _time.Restart();
        UpdateMesh(0);
        CompositionTarget.Rendering += Tick;
    }

    private void Tick(object? sender, EventArgs e)
    {
        double t = _time.Elapsed.TotalMilliseconds / 325;
        if (t >= 1 || !IsVisible) Stop();
        else UpdateMesh(t * t * (3 - 2 * t));
    }

    private void UpdateMesh(double t)
    {
        var positions = new Point3DCollection(2 * (Segments + 1));
        double x = _hinge, z = 0, step = _leafWidth / Segments;
        for (int i = 0; i <= Segments; i++)
        {
            positions.Add(new(x, ActualHeight, z));
            positions.Add(new(x, 0, z));
            // Integrating a varying tangent keeps the arclength of the paper constant.
            double theta = Math.PI * t + Math.Sin(Math.PI * t) * (0.50 - i / (double)Segments);
            x += _side * step * Math.Cos(theta);
            z += step * Math.Sin(theta);
        }
        _mesh!.Positions = positions;
    }

    public void Stop()
    {
        if (_mesh == null) return;
        CompositionTarget.Rendering -= Tick;
        _time.Stop();
        _turn.Children.Clear();
        _mesh = null;
        _sheet.Source = _current;
    }
}

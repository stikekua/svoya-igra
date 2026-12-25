using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>What a drawn intro is about.</summary>
public enum StudioIntroKind { None, Cat, Auction, DailyDouble, Game, Round1, Round2, Round3, Final }

/// <summary>
/// The intros of a theme with <c>DrawnIntros</c> (TV studio), drawn after the videos and moving in their place: a blue
/// sphere with splinters and formulas around it; before it the turning name of a Cat, an Auction, a Daily Double or the game, or a glass
/// pyramid with the plate of a round. A stage of 1840x870, the place of the board. Lives only while it is seen.
/// </summary>
public class StudioIntro : Canvas
{
    private const double StageWidth = 1840, StageHeight = 870;
    private const char LatinO = 'O'; // of DAILY DOUBLE; the others are Cyrillic
    private const double Unit = 100; // pixels in a unit of the 3D scenes, at their middle

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(StudioIntroKind), typeof(StudioIntro),
        new PropertyMetadata(StudioIntroKind.None, (d, _) => ((StudioIntro)d).Draw()));

    public StudioIntroKind Kind { get => (StudioIntroKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public StudioIntro()
    {
        Width = StageWidth;
        Height = StageHeight;
        IsVisibleChanged += (_, _) => Draw();
    }

    private void Draw()
    {
        Children.Clear(); // and every animation with them
        if (!IsVisible || Kind == StudioIntroKind.None) return;
        switch (Kind)
        {
            case StudioIntroKind.Cat:
                Sphere(920);
                Children.Add(TurningName(("КОТ", 400, false), ("В МЕШКЕ", 190, true)));
                break;
            case StudioIntroKind.Auction:
                Sphere(920);
                Children.Add(TurningName(("ВОПРОС", 290, false), ("АУКЦИОН", 160, true)));
                break;
            case StudioIntroKind.DailyDouble:
                Sphere(920);
                Children.Add(TurningName(("DAILY", 330, false), ("DOUBLE", 270, true)));
                break;
            case StudioIntroKind.Game:
                Sphere(920);
                Children.Add(GameName());
                break;
            default:
                Sphere(640);
                Children.Add(Pyramid());
                Plate(Kind switch { StudioIntroKind.Round1 => "1-й раунд", StudioIntroKind.Round2 => "2-й раунд", StudioIntroKind.Round3 => "3-й раунд", _ => "ФИНАЛ" });
                break;
        }
    }

    // ---- behind everything ----

    private void Sphere(double cx)
    {
        const double cy = 435, r = 415;
        void Ring(double radius, double thickness, Color color, Brush? fill = null)
        {
            var ring = new Ellipse { Width = 2 * radius, Height = 2 * radius, Stroke = new SolidColorBrush(color), StrokeThickness = thickness, Fill = fill };
            SetLeft(ring, cx - radius); SetTop(ring, cy - radius);
            Children.Add(ring);
        }
        Ring(r + 14, 34, Argb(0x22, 0x6A, 0xA8, 0xFF));
        Ring(r, 7, Argb(0xB0, 0x8C, 0xBE, 0xFF), Radial((0, Argb(0x90, 0x2A, 0x6C, 0xFF)), (0.55, Argb(0x60, 0x12, 0x38, 0xE0)), (1, Argb(0x50, 0x06, 0x14, 0x90))));
        // Clouds of light in it.
        foreach (var (dx, dy, size, seconds) in new[] { (-260.0, -120.0, 340.0, 5.0), (-180.0, 170.0, 260.0, 7.0), (190.0, -40.0, 300.0, 6.0) })
        {
            var cloud = new Ellipse { Width = size, Height = size, Fill = Radial((0, Argb(0x90, 0x5A, 0xB4, 0xFF)), (1, Argb(0, 0x3C, 0x8C, 0xFF))) };
            SetLeft(cloud, cx + dx - size / 2); SetTop(cloud, cy + dy - size / 2);
            Children.Add(cloud);
            cloud.BeginAnimation(OpacityProperty, Swing(0.35, 1, seconds));
        }
        Formulas(cx, cy);
        Splinters(cx, cy);
    }

    /// <summary>Formulas on two slow rings around the sphere, as shapes: they are a picture, not text of the screen.</summary>
    private void Formulas(double cx, double cy)
    {
        string[] formulas = ["E = mc²", "F = ma", "a² + b² = c²", "S = πr²", "pV = νRT", "∑ I·R = ∑ ε", "λ = h / p", "U = IR", "v = √(2gh)", "T = 2π√(l/g)", "F = G·m₁m₂ / r²", "sin²α + cos²α = 1", "Q = cmΔt", "p = ρgh"];
        var brush = Frozen(new SolidColorBrush(Argb(0xC0, 0xD2, 0xDC, 0x3C)));
        // Above a special question are the players: there the formulas fade out before the edge of the stage.
        var rings = new Canvas { Width = StageWidth, Height = StageHeight };
        if (Kind is StudioIntroKind.Cat or StudioIntroKind.Auction or StudioIntroKind.DailyDouble)
        {
            rings.ClipToBounds = true;
            rings.OpacityMask = Frozen(new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.9), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, 1))
            {
                MappingMode = BrushMappingMode.Absolute, EndPoint = new Point(0, StageHeight),
            });
        }
        Children.Add(rings);
        foreach (var (radius, turn, from) in new[] { (505.0, 150.0, 0), (610.0, -200.0, 7) })
        {
            var ring = new Canvas { RenderTransform = new RotateTransform(0, cx, cy) };
            for (var i = 0; i < 7; i++)
            {
                var angle = i * 360.0 / 7 + from * 4;
                var text = Letters(formulas[from + i], new FontFamily("Cambria"), FontWeights.Normal, 46, FontStyles.Italic);
                text.Transform = Together(new TranslateTransform(-text.Bounds.X - text.Bounds.Width / 2, -text.Bounds.Y),
                    new TranslateTransform(cx, cy - radius), new RotateTransform(angle, cx, cy));
                ring.Children.Add(new Path { Data = Frozen(text), Fill = brush });
            }
            rings.Children.Add(ring);
            ring.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, Forever(0, turn > 0 ? 360 : -360, Math.Abs(turn)));
        }
    }

    /// <summary>Splinters of light: each drifts away from the middle, turning, and starts again.</summary>
    private void Splinters(double cx, double cy)
    {
        var random = new Random(7); // the same every time
        for (var i = 0; i < 64; i++)
        {
            var (a, near, size) = (random.NextDouble() * 2 * Math.PI, 40 + random.NextDouble() * 330, 5 + random.NextDouble() * 15);
            var splinter = new Polygon
            {
                Points = [new Point(0, -size), new Point(size * 0.5, size), new Point(-size * 0.35, size * 0.5)],
                Fill = Frozen(new SolidColorBrush(Argb((byte)random.Next(0x60, 0xE0), (byte)random.Next(0x90, 0xF0), (byte)random.Next(0xC0, 0xF8), 0xFF))),
            };
            var turn = new RotateTransform(random.Next(360));
            var move = new TranslateTransform();
            splinter.RenderTransform = new TransformGroup { Children = { turn, move } };
            Children.Add(splinter);
            var seconds = 6 + random.NextDouble() * 8;
            var begin = TimeSpan.FromSeconds(-random.NextDouble() * seconds); // already under way
            void Run(Animatable target, DependencyProperty property, double from, double to)
            {
                var animation = Forever(from, to, seconds);
                animation.BeginTime = begin;
                target.BeginAnimation(property, animation);
            }
            Run(move, TranslateTransform.XProperty, cx + near * Math.Cos(a), cx + (near + 170) * Math.Cos(a));
            Run(move, TranslateTransform.YProperty, cy + near * Math.Sin(a), cy + (near + 170) * Math.Sin(a));
            Run(turn, RotateTransform.AngleProperty, turn.Angle, turn.Angle + 360 * (i % 2 == 0 ? 1 : -1));
            var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(seconds), RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin };
            foreach (var (value, at) in new[] { (0.0, 0.0), (1.0, 0.25), (1.0, 0.7), (0.0, 1.0) }) fade.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromPercent(at)));
            splinter.BeginAnimation(OpacityProperty, fade);
        }
    }

    // ---- the names ----

    /// <summary>
    /// The name of a special question turns around its upright axis. A quarter turn before and after its face is what is
    /// seen: edge on, the other half starts, so it always reads the right way, as on the television.
    /// </summary>
    private static Viewport3D TurningName(params (string Text, double Size, bool Small)[] lines)
    {
        var (view, turn, _) = NameScene(lines);
        turn.BeginAnimation(AxisAngleRotation3D.AngleProperty, new DoubleAnimation(-90, 90, TimeSpan.FromSeconds(2.6)) { RepeatBehavior = RepeatBehavior.Forever });
        return view;
    }

    /// <summary>The name of the game flies in with two turns, then sways over a turning stage of light.</summary>
    private static Viewport3D GameName()
    {
        var (view, turn, grow) = NameScene(("СВОЯ", 350, false), ("ИГРА", 210, true));
        var stage = Stage();
        view.Children.Insert(0, stage);
        var fly = new DoubleAnimation(-720, 0, TimeSpan.FromSeconds(3)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        fly.Completed += (_, _) => turn.BeginAnimation(AxisAngleRotation3D.AngleProperty, new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(8),
            KeyFrames =
            {
                new EasingDoubleKeyFrame(24, KeyTime.FromPercent(0.25), new SineEase { EasingMode = EasingMode.EaseInOut }),
                new EasingDoubleKeyFrame(-24, KeyTime.FromPercent(0.75), new SineEase { EasingMode = EasingMode.EaseInOut }),
                new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new SineEase { EasingMode = EasingMode.EaseInOut }),
            },
        });
        turn.BeginAnimation(AxisAngleRotation3D.AngleProperty, fly);
        foreach (var p in new[] { ScaleTransform3D.ScaleXProperty, ScaleTransform3D.ScaleYProperty, ScaleTransform3D.ScaleZProperty })
            grow.BeginAnimation(p, new DoubleAnimation(0.05, 1, TimeSpan.FromSeconds(2.4)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        return view;
    }

    private static (Viewport3D View, AxisAngleRotation3D Turn, ScaleTransform3D Grow) NameScene(params (string Text, double Size, bool Small)[] lines)
    {
        var font = ThemeResources.FontOf(Shared.Themes.ThemeFont.Montserrat);
        var shapes = lines.Select(l => (Shape: l.Small && !l.Text.Contains(LatinO) ? Letters(l.Text, font, FontWeights.Bold, l.Size) : NameLetters(l.Text, font, l.Size), l.Small)).ToList();
        const double gap = 46;
        var height = shapes.Sum(s => s.Shape.Bounds.Height) + gap * (shapes.Count - 1);
        var body = new Model3DGroup();
        var y = height / 2;
        foreach (var (shape, small) in shapes)
        {
            var box = shape.Bounds;
            shape.Transform = new TranslateTransform(-box.X - box.Width / 2, -box.Y - box.Height); // stands on 0, middle at 0
            y -= box.Height;
            var model = Solid(shape, small ? 0.16 : 0.3,
                small ? Linear(Rgb(0xFF, 0xFB, 0xC8), Rgb(0xE6, 0xE4, 0x78)) : Linear(Rgb(0x6E, 0xD2, 0xFF), Rgb(0x1E, 0x6C, 0xFF)),
                small ? Rgb(0xA0, 0x98, 0x48) : Rgb(0x10, 0x34, 0xC0));
            model.Transform = new TranslateTransform3D(0, y / Unit, 0);
            body.Children.Add(model);
            y -= gap;
        }
        var turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        var grow = new ScaleTransform3D();
        body.Transform = new Transform3DGroup { Children = { new RotateTransform3D(turn), grow } };
        return (Scene(body), turn, grow);
    }

    /// <summary>
    /// The letters of a name with the mark of the television's round ones: in an О a dot in the middle, joined to its left
    /// side; in a С before another letter a dot joined to that letter.
    /// </summary>
    private static Geometry NameLetters(string text, FontFamily font, double size)
    {
        var line = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, Brushes.Black, 1);
        Geometry name = line.BuildGeometry(new Point());
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('О' or 'С' or LatinO) || (text[i] == 'С' && i == text.Length - 1)) continue;
            var letter = Letters(text[i].ToString(), font, FontWeights.Bold, size).Bounds;
            letter.Offset(line.BuildHighlightGeometry(new Point(), i, 1).Bounds.X, 0); // from its own place to the one in the line
            var (middle, bar) = (new Point(letter.X + letter.Width / 2, letter.Y + letter.Height / 2), letter.Height * 0.135);
            var end = text[i] != 'С' ? letter.Left + letter.Width * 0.08 : letter.Right + letter.Width * 0.16; // inside the stroke it joins
            var mark = Geometry.Combine(new EllipseGeometry(middle, letter.Height * 0.145, letter.Height * 0.145),
                new RectangleGeometry(new Rect(new Point(middle.X, middle.Y - bar / 2), new Point(end, middle.Y + bar / 2))), GeometryCombineMode.Union, null);
            name = Geometry.Combine(name, mark, GeometryCombineMode.Union, null);
        }
        return name.Clone();
    }

    /// <summary>
    /// Letters with a thickness: walls along their outlines, then the face as one picture over them. The walls are opaque and
    /// drawn first, so the see-through parts of the face hide nothing.
    /// </summary>
    private static Model3DGroup Solid(Geometry shape, double depth, Brush face, Color wall)
    {
        var walls = new MeshGeometry3D();
        foreach (var figure in shape.GetFlattenedPathGeometry(0.4, ToleranceType.Absolute).Figures)
        {
            var points = new List<Point> { figure.StartPoint };
            foreach (var segment in figure.Segments)
                if (segment is PolyLineSegment many) points.AddRange(many.Points);
                else if (segment is LineSegment one) points.Add(one.Point);
            for (var i = 0; i < points.Count; i++)
            {
                var (a, b) = (points[i], points[(i + 1) % points.Count]);
                if ((a - b).Length < 0.01) continue;
                Quad(walls, new Point3D(a.X / Unit, -a.Y / Unit, depth), new Point3D(b.X / Unit, -b.Y / Unit, depth),
                    new Point3D(b.X / Unit, -b.Y / Unit, -depth), new Point3D(a.X / Unit, -a.Y / Unit, -depth));
            }
        }
        var box = shape.Bounds;
        var front = new MeshGeometry3D { TextureCoordinates = [new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0)] };
        var (l, r, t, b0) = (box.Left / Unit, box.Right / Unit, -box.Top / Unit, -box.Bottom / Unit);
        Quad(front, new Point3D(l, b0, depth), new Point3D(r, b0, depth), new Point3D(r, t, depth), new Point3D(l, t, depth));
        var picture = new DrawingBrush(new GeometryDrawing(face, new Pen(new SolidColorBrush(Argb(0xB0, 0xE8, 0xF6, 0xFF)), 3), shape)) { Viewbox = box, ViewboxUnits = BrushMappingMode.Absolute };
        RenderOptions.SetCachingHint(picture, CachingHint.Cache);
        var side = new DiffuseMaterial(new SolidColorBrush(wall));
        return new Model3DGroup
        {
            Children = { new GeometryModel3D(walls, side) { BackMaterial = side }, new GeometryModel3D(front, new DiffuseMaterial(picture)) },
        };
    }

    /// <summary>The round stage under the name of the game: rings and spokes of light on a floor, turning.</summary>
    private static ModelVisual3D Stage()
    {
        var drawing = new DrawingGroup();
        var light = new Pen(new SolidColorBrush(Argb(0xD0, 0xA8, 0xDC, 0xFF)), 5);
        drawing.Children.Add(new GeometryDrawing(Radial((0, Argb(0xFF, 0x8C, 0xD2, 0xFF)), (0.25, Argb(0xD0, 0x1E, 0x5A, 0xE6)), (1, Argb(0x60, 0x08, 0x18, 0x80))), light, new EllipseGeometry(new Point(500, 500), 490, 490)));
        foreach (var r in new[] { 90, 190, 300, 400 }) drawing.Children.Add(new GeometryDrawing(null, light, new EllipseGeometry(new Point(500, 500), r, r)));
        for (var i = 0; i < 36; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.PI / 18);
            drawing.Children.Add(new GeometryDrawing(null, light, new LineGeometry(new Point(500 + 90 * cos, 500 + 90 * sin), new Point(500 + 490 * cos, 500 + 490 * sin))));
        }
        var floor = new MeshGeometry3D { TextureCoordinates = [new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0)] };
        Quad(floor, new Point3D(-6.4, 0, 6.4), new Point3D(6.4, 0, 6.4), new Point3D(6.4, 0, -6.4), new Point3D(-6.4, 0, -6.4));
        var picture = new DrawingBrush(drawing);
        RenderOptions.SetCachingHint(picture, CachingHint.Cache);
        var turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        turn.BeginAnimation(AxisAngleRotation3D.AngleProperty, Forever(0, 360, 40));
        return new ModelVisual3D
        {
            Content = new GeometryModel3D(floor, new DiffuseMaterial(picture)),
            Transform = new Transform3DGroup { Children = { new RotateTransform3D(turn), new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 14)), new TranslateTransform3D(0, -3.5, 0) } },
        };
    }

    // ---- a round ----

    /// <summary>The glass pyramid with yellow edges, turning before the sphere.</summary>
    private static Viewport3D Pyramid()
    {
        Point3D[] corner = [new(0, 2.6, 0), new(2.45, -1.3, 1.4), new(-2.45, -1.3, 1.4), new(0, -1.3, -2.8)];
        var body = new Model3DGroup();
        var yellow = new MaterialGroup { Children = { new DiffuseMaterial(new SolidColorBrush(Rgb(0xE4, 0xEC, 0x3C))), new EmissiveMaterial(new SolidColorBrush(Rgb(0x46, 0x48, 0x08))) } };
        for (var i = 0; i < 4; i++)
            for (var j = i + 1; j < 4; j++)
                body.Children.Add(new GeometryModel3D(Beam(corner[i], corner[j], 0.055), yellow) { BackMaterial = yellow });
        foreach (var (a, b, c, from, to) in new[]
                 {
                     (0, 1, 2, Argb(0xB0, 0x3A, 0x28, 0xB4), Argb(0xD8, 0xDC, 0xEE, 0xFF)), (0, 2, 3, Argb(0xC0, 0x2A, 0x1A, 0x90), Argb(0x90, 0x78, 0x78, 0xFF)),
                     (0, 3, 1, Argb(0xB0, 0x50, 0x46, 0xD8), Argb(0xC8, 0xC8, 0xDC, 0xFF)), (1, 3, 2, Argb(0xA0, 0x1E, 0x14, 0x78), Argb(0xB0, 0x8C, 0xA0, 0xFF)),
                 })
        {
            var face = new MeshGeometry3D { Positions = [corner[a], corner[b], corner[c]], TriangleIndices = [0, 1, 2], TextureCoordinates = [new Point(0.5, 0), new Point(1, 1), new Point(0, 1)] };
            var glass = new DiffuseMaterial(new LinearGradientBrush(from, to, new Point(0.2, 0), new Point(0.8, 1)));
            body.Children.Add(new GeometryModel3D(face, glass) { BackMaterial = glass });
        }
        var turn = new AxisAngleRotation3D(new Vector3D(0.35, 1, 0.2), 0);
        turn.BeginAnimation(AxisAngleRotation3D.AngleProperty, Forever(0, 360, 7));
        var move = new TranslateTransform3D(-3.6, 0, 0);
        move.BeginAnimation(TranslateTransform3D.OffsetYProperty, Once(8, 0.2, 1.4));
        body.Transform = new Transform3DGroup { Children = { new RotateTransform3D(turn), move } };
        return Scene(body);
    }

    /// <summary>The plate of a round: opens from a line, then its text comes.</summary>
    private void Plate(string text)
    {
        const double left = 830, top = 350, width = 860, height = 190;
        var plate = new Canvas { Width = width, Height = height, RenderTransformOrigin = new Point(0.5, 0.5) };
        var pale = new SolidColorBrush(Rgb(0xC8, 0xD0, 0xFF));
        plate.Children.Add(new Rectangle { Width = width, Height = height, Fill = new LinearGradientBrush(Argb(0xF0, 0x1C, 0x1E, 0xA0), Argb(0xF0, 0x2E, 0x34, 0xC8), 90) });
        // Lines along the plate and corners inside it.
        plate.Children.Add(new Path { Stroke = pale, StrokeThickness = 7, Data = Geometry.Parse($"M10,12 H{width - 10} M10,{height - 12} H{width - 10}") });
        plate.Children.Add(new Path { Stroke = pale, StrokeThickness = 6, Opacity = 0.75, Data = Geometry.Parse($"M26,96 V{height - 30} H70 M{width - 26},96 V30 H{width - 70} M26,62 V30 H70 M{width - 26},{height - 62} V{height - 30} H{width - 70}") });
        var letters = Letters(text, ThemeResources.FontOf(Shared.Themes.ThemeFont.FiraSansCondensed), FontWeights.SemiBold, 122);
        letters.Transform = new TranslateTransform(width / 2 - letters.Bounds.X - letters.Bounds.Width / 2, height / 2 - letters.Bounds.Y - letters.Bounds.Height / 2);
        var words = new Path { Data = letters, Fill = Brushes.White, Opacity = 0 };
        plate.Children.Add(words);
        var open = new ScaleTransform(1, 0);
        plate.RenderTransform = open;
        SetLeft(plate, left); SetTop(plate, top);
        Children.Add(plate);
        DoubleAnimation Later(DoubleAnimation animation, double at) { animation.BeginTime = TimeSpan.FromSeconds(at); return animation; }
        open.BeginAnimation(ScaleTransform.ScaleYProperty, Later(Once(0, 1, 0.5), 0.8));
        words.BeginAnimation(OpacityProperty, Later(Once(0, 1, 0.6), 1.3));
    }

    // ---- tools ----

    private static Viewport3D Scene(Model3DGroup body)
    {
        const double distance = 21;
        return new Viewport3D
        {
            Width = StageWidth, Height = StageHeight, ClipToBounds = false,
            Camera = new PerspectiveCamera(new Point3D(0, 0, distance), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 2 * Math.Atan(StageWidth / Unit / 2 / distance) * 180 / Math.PI),
            Children =
            {
                new ModelVisual3D { Content = new AmbientLight(Rgb(0xA8, 0xA8, 0xA8)) },
                new ModelVisual3D { Content = new DirectionalLight(Rgb(0x78, 0x78, 0x78), new Vector3D(0.35, -0.4, -1)) },
                new ModelVisual3D { Content = body },
            },
        };
    }

    private static void Quad(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d)
    {
        var n = mesh.Positions.Count;
        foreach (var p in new[] { a, b, c, d }) mesh.Positions.Add(p);
        foreach (var i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(n + i);
    }

    private static MeshGeometry3D Beam(Point3D from, Point3D to, double half)
    {
        var along = to - from;
        var side = Vector3D.CrossProduct(along, Math.Abs(along.Y) < 0.9 * along.Length ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0));
        side.Normalize();
        var up = Vector3D.CrossProduct(side, along);
        up.Normalize();
        Vector3D[] ring = [half * (side + up), half * (side - up), half * (-side - up), half * (up - side)];
        var mesh = new MeshGeometry3D();
        for (var i = 0; i < 4; i++) Quad(mesh, from + ring[i], to + ring[i], to + ring[(i + 1) % 4], from + ring[(i + 1) % 4]);
        return mesh;
    }

    private static Geometry Letters(string text, FontFamily font, FontWeight weight, double size, FontStyle? style = null) =>
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font, style ?? FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.Black, 1)
            .BuildGeometry(new Point()).Clone();

    private static DoubleAnimation Forever(double from, double to, double seconds) => new(from, to, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };

    private static DoubleAnimation Swing(double from, double to, double seconds) =>
        new(from, to, TimeSpan.FromSeconds(seconds / 2)) { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };

    private static DoubleAnimation Once(double from, double to, double seconds) => new(from, to, TimeSpan.FromSeconds(seconds)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };

    private static Transform Together(params Transform[] parts) => new MatrixTransform(parts.Aggregate(Matrix.Identity, (m, t) => m * t.Value));

    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }

    private static Brush Linear(Color top, Color bottom) => Frozen(new LinearGradientBrush(top, bottom, 90));

    private static Brush Radial(params (double At, Color Color)[] stops) =>
        Frozen(new RadialGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(s.Color, s.At)))));

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    private static Color Argb(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
}

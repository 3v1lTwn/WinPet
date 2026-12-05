using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinPet.Core;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace WinPet;

public sealed record ReactionParticle(string Symbol, double X, double Y, double Age, double MaxAge);

/// <summary>
/// High-FPS WPF DrawingContext renderer for multi-pose pets, built-in Mochi cat, shaded toys, and particles.
/// </summary>
public static class PetRenderer
{
    public static void DrawPet(
        DrawingContext dc,
        Rect drawRect,
        PetBehaviorEngine engine,
        PetProfile profile,
        BitmapSource? baseImage,
        Dictionary<PetPose, BitmapSource> poses)
    {
        // Soft radial contact shadow on ground/window surface
        if (engine.State != PetState.Dragged && engine.State != PetState.Climbing)
        {
            var shadowW = drawRect.Width * 0.56;
            var shadowH = Math.Max(8, drawRect.Height * 0.11);
            var shadowBrush = new RadialGradientBrush(
                Color.FromArgb(85, 0, 0, 0),
                Color.FromArgb(0, 0, 0, 0));
            dc.DrawEllipse(
                shadowBrush,
                null,
                new Point(drawRect.Left + drawRect.Width * 0.5, drawRect.Bottom - shadowH * 0.35),
                shadowW * 0.5,
                shadowH * 0.5);
        }

        // Smoothstep facing scale + squash/stretch + climbing tilt
        var t = Math.Clamp((engine.TurnProgress + 1.0) * 0.5, 0.0, 1.0);
        var smooth = t * t * (3.0 - 2.0 * t);
        var turnScaleX = -1.0 + 2.0 * smooth;
        if (Math.Abs(turnScaleX) < 0.08) turnScaleX = turnScaleX >= 0 ? 0.08 : -0.08;

        var scaleY = Math.Clamp(engine.SquashY, 0.72, 1.32);
        var scaleX = (1.0 / Math.Sqrt(scaleY)) * turnScaleX;

        var pivotX = drawRect.Left + drawRect.Width * 0.5;
        var pivotY = drawRect.Bottom;

        var transform = new TransformGroup();
        if (engine.State == PetState.Climbing)
        {
            var tilt = engine.Facing == PetFacing.Right ? -52.0 : 52.0;
            transform.Children.Add(new RotateTransform(tilt, pivotX, drawRect.Top + drawRect.Height * 0.5));
        }
        else if (engine.State == PetState.Walking || engine.State == PetState.ChasingCursor)
        {
            var lean = Math.Clamp(engine.HorizontalAcceleration / 180.0, -4.0, 4.0);
            transform.Children.Add(new RotateTransform(lean, pivotX, pivotY));
        }

        transform.Children.Add(new ScaleTransform(scaleX, scaleY, pivotX, pivotY));

        // Subtle breathing / walk bob
        var bobY = engine.State switch
        {
            PetState.Walking or PetState.ChasingCursor => -Math.Abs(Math.Sin(engine.GaitPhase * Math.PI * 2.0)) * 3.5,
            PetState.Idle => Math.Sin(engine.AnimationPhase * 2.4) * 1.4,
            PetState.Happy => -Math.Abs(Math.Sin(engine.AnimationPhase * 8.0)) * 4.0,
            _ => 0
        };
        transform.Children.Add(new TranslateTransform(0, bobY));

        dc.PushTransform(transform);
        try
        {
            if (profile.IsBuiltIn || (baseImage is null && poses.Count == 0))
            {
                DrawBuiltInMochi(dc, drawRect, engine);
            }
            else
            {
                var (primary, secondary, blend) = SelectPoses(engine, baseImage, poses);
                if (primary is not null)
                {
                    if (secondary is not null && blend > 0.02 && blend < 0.98)
                    {
                        dc.DrawImage(primary, drawRect);
                        dc.PushOpacity(blend);
                        dc.DrawImage(secondary, drawRect);
                        dc.Pop();
                    }
                    else
                    {
                        dc.DrawImage(primary, drawRect);
                    }
                }
            }
        }
        finally
        {
            dc.Pop();
        }
    }

    private static (BitmapSource? Primary, BitmapSource? Secondary, double Blend) SelectPoses(
        PetBehaviorEngine engine,
        BitmapSource? fallback,
        Dictionary<PetPose, BitmapSource> poses)
    {
        BitmapSource? Get(PetPose p) => poses.TryGetValue(p, out var img) ? img : null;

        switch (engine.State)
        {
            case PetState.Sleeping:
                return (Get(PetPose.Sleeping) ?? Get(PetPose.Idle) ?? fallback, null, 0);
            case PetState.Eating:
                return (Get(PetPose.Eating) ?? Get(PetPose.Happy) ?? Get(PetPose.Idle) ?? fallback, null, 0);
            case PetState.Happy:
                return (Get(PetPose.Happy) ?? Get(PetPose.Jump) ?? Get(PetPose.Idle) ?? fallback, null, 0);
            case PetState.Falling or PetState.Dragged:
                return (Get(PetPose.Jump) ?? Get(PetPose.Happy) ?? Get(PetPose.Idle) ?? fallback, null, 0);
            case PetState.Climbing:
            case PetState.Walking:
            case PetState.ChasingCursor:
                var isRunning = engine.State == PetState.ChasingCursor && engine.SpeedRatio > 1.2;
                if (isRunning && Get(PetPose.Run1) is BitmapSource r1 && Get(PetPose.Run2) is BitmapSource r2)
                {
                    var frac = (engine.GaitPhase * 2.0) % 2.0;
                    return frac < 1.0 ? (r1, r2, frac) : (r2, r1, frac - 1.0);
                }

                var walkFrames = new List<BitmapSource>();
                if (Get(PetPose.Walk1) is BitmapSource w1) walkFrames.Add(w1);
                if (Get(PetPose.Walk2) is BitmapSource w2) walkFrames.Add(w2);
                if (Get(PetPose.Walk3) is BitmapSource w3) walkFrames.Add(w3);
                if (Get(PetPose.Walk4) is BitmapSource w4) walkFrames.Add(w4);

                if (walkFrames.Count >= 2)
                {
                    var scaled = (engine.GaitPhase % 1.0) * walkFrames.Count;
                    var i0 = (int)Math.Floor(scaled) % walkFrames.Count;
                    var i1 = (i0 + 1) % walkFrames.Count;
                    return (walkFrames[i0], walkFrames[i1], scaled - Math.Floor(scaled));
                }
                return (walkFrames.FirstOrDefault() ?? Get(PetPose.Idle) ?? fallback, null, 0);

            default:
                var alert = Get(PetPose.IdleAlert);
                var idle = Get(PetPose.Idle) ?? fallback;
                if (alert is not null && idle is not null && Math.Sin(engine.AnimationPhase * 0.7) > 0.65)
                {
                    return (alert, null, 0);
                }
                return (idle, null, 0);
        }
    }

    private static void DrawBuiltInMochi(DrawingContext dc, Rect r, PetBehaviorEngine engine)
    {
        var w = r.Width;
        var h = r.Height;
        var x = r.Left;
        var y = r.Top;

        var bodyBrush = new SolidColorBrush(Color.FromRgb(247, 178, 103));
        var bellyBrush = new SolidColorBrush(Color.FromRgb(255, 240, 222));
        var stripeBrush = new SolidColorBrush(Color.FromRgb(208, 125, 58));
        var earInner = new SolidColorBrush(Color.FromRgb(248, 176, 184));
        var darkPen = new Pen(new SolidColorBrush(Color.FromRgb(64, 42, 28)), Math.Max(1.6, w * 0.018));

        // Animated tail
        var tailWag = Math.Sin(engine.AnimationPhase * (engine.State == PetState.Happy ? 12 : 4)) * w * 0.08;
        var tailGeom = new PathGeometry();
        var tailFig = new PathFigure { StartPoint = new Point(x + w * 0.24, y + h * 0.66) };
        tailFig.Segments.Add(new QuadraticBezierSegment(
            new Point(x + w * 0.06, y + h * 0.45 + tailWag),
            new Point(x + w * 0.16, y + h * 0.30 + tailWag),
            true));
        tailGeom.Figures.Add(tailFig);
        dc.DrawGeometry(null, new Pen(stripeBrush, Math.Max(5, w * 0.075)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, tailGeom);

        // Body
        dc.DrawEllipse(bodyBrush, darkPen, new Point(x + w * 0.46, y + h * 0.68), w * 0.28, h * 0.20);
        dc.DrawEllipse(bellyBrush, null, new Point(x + w * 0.50, y + h * 0.73), w * 0.16, h * 0.11);

        // Animated paws
        var stride = (engine.State == PetState.Walking || engine.State == PetState.ChasingCursor || engine.State == PetState.Climbing)
            ? Math.Sin(engine.GaitPhase * Math.PI * 2.0) * w * 0.07
            : 0;
        dc.DrawEllipse(bellyBrush, darkPen, new Point(x + w * 0.33 + stride, y + h * 0.86), w * 0.07, h * 0.055);
        dc.DrawEllipse(bellyBrush, darkPen, new Point(x + w * 0.60 - stride, y + h * 0.86), w * 0.07, h * 0.055);

        // Head
        var headCenter = new Point(x + w * 0.66, y + h * 0.44);
        var headR = w * 0.22;

        // Ears
        DrawTriangle(dc, bodyBrush, darkPen,
            new Point(headCenter.X - headR * 0.72, headCenter.Y - headR * 0.35),
            new Point(headCenter.X - headR * 0.52, headCenter.Y - headR * 1.25),
            new Point(headCenter.X - headR * 0.08, headCenter.Y - headR * 0.72));
        DrawTriangle(dc, earInner, null,
            new Point(headCenter.X - headR * 0.58, headCenter.Y - headR * 0.48),
            new Point(headCenter.X - headR * 0.48, headCenter.Y - headR * 1.02),
            new Point(headCenter.X - headR * 0.20, headCenter.Y - headR * 0.68));

        DrawTriangle(dc, bodyBrush, darkPen,
            new Point(headCenter.X + headR * 0.12, headCenter.Y - headR * 0.72),
            new Point(headCenter.X + headR * 0.56, headCenter.Y - headR * 1.22),
            new Point(headCenter.X + headR * 0.72, headCenter.Y - headR * 0.32));

        dc.DrawEllipse(bodyBrush, darkPen, headCenter, headR, headR * 0.88);

        // Eyes
        var isSleeping = engine.State == PetState.Sleeping;
        var blink = !isSleeping && (engine.AnimationPhase % 4.2) > 4.05;
        if (isSleeping || blink)
        {
            dc.DrawLine(darkPen, new Point(headCenter.X - headR * 0.30, headCenter.Y - 2), new Point(headCenter.X - headR * 0.06, headCenter.Y - 2));
            dc.DrawLine(darkPen, new Point(headCenter.X + headR * 0.20, headCenter.Y - 2), new Point(headCenter.X + headR * 0.44, headCenter.Y - 2));
        }
        else
        {
            dc.DrawEllipse(Brushes.Black, null, new Point(headCenter.X - headR * 0.16, headCenter.Y - headR * 0.08), headR * 0.13, headR * 0.15);
            dc.DrawEllipse(Brushes.Black, null, new Point(headCenter.X + headR * 0.34, headCenter.Y - headR * 0.08), headR * 0.13, headR * 0.15);
            dc.DrawEllipse(Brushes.White, null, new Point(headCenter.X - headR * 0.13, headCenter.Y - headR * 0.13), headR * 0.045, headR * 0.045);
            dc.DrawEllipse(Brushes.White, null, new Point(headCenter.X + headR * 0.37, headCenter.Y - headR * 0.13), headR * 0.045, headR * 0.045);
        }

        // Cute pink nose
        dc.DrawEllipse(earInner, null, new Point(headCenter.X + headR * 0.12, headCenter.Y + headR * 0.16), headR * 0.10, headR * 0.07);
    }

    private static void DrawTriangle(DrawingContext dc, Brush fill, Pen? pen, Point p1, Point p2, Point p3)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(p1, true, true);
            ctx.LineTo(p2, true, false);
            ctx.LineTo(p3, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(fill, pen, g);
    }

    public static void DrawToy(DrawingContext dc, Point centerWpf, PetToyEngine toy)
    {
        var r = toy.Radius;
        // Contact shadow
        var shadowBrush = new RadialGradientBrush(Color.FromArgb(75, 0, 0, 0), Color.FromArgb(0, 0, 0, 0));
        dc.DrawEllipse(shadowBrush, null, new Point(centerWpf.X, centerWpf.Y + r * 0.92), r * 0.85, r * 0.28);

        var tg = new TransformGroup();
        tg.Children.Add(new RotateTransform(toy.Rotation * 180.0 / Math.PI, centerWpf.X, centerWpf.Y));
        tg.Children.Add(new ScaleTransform(1.0 / Math.Sqrt(toy.SquashY), toy.SquashY, centerWpf.X, centerWpf.Y));
        dc.PushTransform(tg);
        try
        {
            if (toy.Kind == PetToyKind.Ball)
            {
                var ballBrush = new RadialGradientBrush(
                    Color.FromRgb(225, 255, 95),
                    Color.FromRgb(126, 188, 22))
                {
                    GradientOrigin = new Point(0.32, 0.28)
                };
                var outline = new Pen(new SolidColorBrush(Color.FromArgb(140, 58, 92, 10)), 1.5);
                dc.DrawEllipse(ballBrush, outline, centerWpf, r, r);

                // Curved white tennis seams
                var seamPen = new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), 2.0);
                var seam1 = new PathGeometry();
                var f1 = new PathFigure { StartPoint = new Point(centerWpf.X - r * 0.45, centerWpf.Y - r * 0.82) };
                f1.Segments.Add(new QuadraticBezierSegment(
                    new Point(centerWpf.X + r * 0.18, centerWpf.Y),
                    new Point(centerWpf.X - r * 0.45, centerWpf.Y + r * 0.82), true));
                seam1.Figures.Add(f1);
                dc.DrawGeometry(null, seamPen, seam1);

                var seam2 = new PathGeometry();
                var f2 = new PathFigure { StartPoint = new Point(centerWpf.X + r * 0.45, centerWpf.Y - r * 0.82) };
                f2.Segments.Add(new QuadraticBezierSegment(
                    new Point(centerWpf.X - r * 0.18, centerWpf.Y),
                    new Point(centerWpf.X + r * 0.45, centerWpf.Y + r * 0.82), true));
                seam2.Figures.Add(f2);
                dc.DrawGeometry(null, seamPen, seam2);
            }
            else
            {
                // Baked biscuit bone treat
                var biscuit = new LinearGradientBrush(
                    Color.FromRgb(235, 182, 106),
                    Color.FromRgb(192, 128, 56),
                    90);
                var border = new Pen(new SolidColorBrush(Color.FromRgb(138, 86, 30)), 1.4);
                var knob = r * 0.42;
                dc.DrawEllipse(biscuit, border, new Point(centerWpf.X - r * 0.72, centerWpf.Y - knob * 0.55), knob, knob);
                dc.DrawEllipse(biscuit, border, new Point(centerWpf.X - r * 0.72, centerWpf.Y + knob * 0.55), knob, knob);
                dc.DrawEllipse(biscuit, border, new Point(centerWpf.X + r * 0.72, centerWpf.Y - knob * 0.55), knob, knob);
                dc.DrawEllipse(biscuit, border, new Point(centerWpf.X + r * 0.72, centerWpf.Y + knob * 0.55), knob, knob);
                dc.DrawRoundedRectangle(biscuit, border, new Rect(centerWpf.X - r * 0.75, centerWpf.Y - knob * 0.65, r * 1.5, knob * 1.3), 4, 4);
            }
        }
        finally
        {
            dc.Pop();
        }
    }

    public static void DrawParticles(DrawingContext dc, List<ReactionParticle> particles, double dpi)
    {
        foreach (var p in particles)
        {
            var progress = Math.Clamp(p.Age / p.MaxAge, 0, 1);
            var alpha = 1.0 - progress;
            var ft = new FormattedText(
                p.Symbol,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface("Segoe UI Emoji"),
                20,
                new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), 255, 255, 255)),
                dpi);
            dc.DrawText(ft, new Point(p.X - ft.Width * 0.5, p.Y - progress * 44));
        }
    }
}

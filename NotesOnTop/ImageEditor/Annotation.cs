using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotesOnTop;

public static class AnnotationKind
{
    public const string Arrow = "arrow";
    public const string Rect = "rect";
    public const string Ellipse = "ellipse";
    public const string Highlight = "highlight";
    public const string Pen = "pen";
    public const string Text = "text";
    public const string Number = "number";
    public const string Pixelate = "pixelate";
    /// <summary>Só pré-visualização do recorte; nunca é salvo.</summary>
    public const string Crop = "crop";
}

/// <summary>
/// Um desenho sobre a imagem, em pixels da imagem. Formas de arrastar usam (X1,Y1)-(X2,Y2);
/// texto e número usam só (X1,Y1); a caneta usa <see cref="Path"/> (x0,y0,x1,y1,…).
/// </summary>
public sealed class Annotation
{
    public string Kind { get; set; } = AnnotationKind.Arrow;
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public List<double>? Path { get; set; }
    public string Color { get; set; } = "#E53935";
    public double Width { get; set; } = 4;
    public string? Text { get; set; }
    public double FontSize { get; set; } = 24;
    public int Number { get; set; }

    [JsonIgnore] public Point P1 => new(X1, Y1);
    [JsonIgnore] public Point P2 => new(X2, Y2);
    [JsonIgnore] public Rect Box => new(P1, P2);

    public Annotation Clone()
    {
        var copy = (Annotation)MemberwiseClone();
        copy.Path = Path?.ToList();
        return copy;
    }

    /// <summary>Transforma todos os pontos (mover, girar, recortar).</summary>
    public void Map(Func<Point, Point> transform)
    {
        var a = transform(P1);
        var b = transform(P2);
        (X1, Y1, X2, Y2) = (a.X, a.Y, b.X, b.Y);
        if (Path == null) return;
        for (int i = 0; i + 1 < Path.Count; i += 2)
        {
            var p = transform(new Point(Path[i], Path[i + 1]));
            Path[i] = p.X;
            Path[i + 1] = p.Y;
        }
    }
}

/// <summary>Desenha anotações. O mesmo código desenha na tela do editor e no arquivo final.</summary>
public static class AnnotationRenderer
{
    static readonly Typeface TextFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Typeface NumberFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public static void Draw(DrawingContext dc, Annotation a, BitmapSource image)
    {
        var color = ColorUtil.Parse(a.Color);
        var brush = Frozen(color);
        var pen = new Pen(brush, a.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();

        switch (a.Kind)
        {
            case AnnotationKind.Arrow:
                DrawArrow(dc, a.P1, a.P2, brush, a.Width);
                break;
            case AnnotationKind.Rect:
                dc.DrawRectangle(null, pen, a.Box);
                break;
            case AnnotationKind.Ellipse:
                var box = a.Box;
                dc.DrawEllipse(null, pen, new Point(box.X + box.Width / 2, box.Y + box.Height / 2), box.Width / 2, box.Height / 2);
                break;
            case AnnotationKind.Highlight:
                dc.DrawRectangle(Frozen(Color.FromArgb(0x66, color.R, color.G, color.B)), null, a.Box);
                break;
            case AnnotationKind.Pen:
                if (a.Path is { Count: >= 4 }) dc.DrawGeometry(null, pen, Polyline(a.Path));
                break;
            case AnnotationKind.Text:
                DrawText(dc, a, brush, color);
                break;
            case AnnotationKind.Number:
                DrawNumber(dc, a, color);
                break;
            case AnnotationKind.Pixelate:
                DrawPixelate(dc, a.Box, image);
                break;
            case AnnotationKind.Crop:
                DrawCropPreview(dc, a.Box, image);
                break;
        }
    }

    /// <summary>Imagem final: base + desenhos, no tamanho em pixels da base.</summary>
    public static BitmapSource Compose(BitmapSource image, IEnumerable<Annotation> items)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
            foreach (var a in items) Draw(dc, a, image);
        }
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        var result = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    static bool IsLight(Color c) => !ColorUtil.IsDark(c);

    static void DrawArrow(DrawingContext dc, Point from, Point to, Brush brush, double width)
    {
        var v = to - from;
        double length = v.Length;
        if (length < 1) return;
        v /= length;
        double head = Math.Min(length * 0.6, Math.Max(14, width * 4.5));
        double half = Math.Max(7, width * 2.4);
        var headBase = to - v * head;
        var normal = new Vector(-v.Y, v.X);

        var shaft = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };
        shaft.Freeze();
        dc.DrawLine(shaft, from, headBase + v);

        var tip = new StreamGeometry();
        using (var ctx = tip.Open())
        {
            ctx.BeginFigure(to, true, true);
            ctx.LineTo(headBase + normal * half, true, true);
            ctx.LineTo(headBase - normal * half, true, true);
        }
        tip.Freeze();
        dc.DrawGeometry(brush, new Pen(brush, 1) { LineJoin = PenLineJoin.Round }, tip);
    }

    static Geometry Polyline(List<double> path)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(path[0], path[1]), false, false);
            for (int i = 2; i + 1 < path.Count; i += 2)
                ctx.LineTo(new Point(path[i], path[i + 1]), true, true);
        }
        g.Freeze();
        return g;
    }

    public static FormattedText FormatText(Annotation a, Brush brush) =>
        new(a.Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, Math.Max(6, a.FontSize), brush, 1.0);

    /// <summary>Texto com contorno contrastante, legível sobre qualquer fundo.</summary>
    static void DrawText(DrawingContext dc, Annotation a, Brush brush, Color color)
    {
        var geometry = FormatText(a, brush).BuildGeometry(a.P1);
        var halo = new Pen(IsLight(color) ? Brushes.Black : Brushes.White, Math.Max(2, a.FontSize / 7)) { LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, halo, geometry);
        dc.DrawGeometry(brush, null, geometry);
    }

    static double NumberRadius(Annotation a) => Math.Max(8, a.FontSize * 0.75);

    static void DrawNumber(DrawingContext dc, Annotation a, Color color)
    {
        double r = NumberRadius(a);
        dc.DrawEllipse(Frozen(color), new Pen(Brushes.White, Math.Max(2, r / 7)), a.P1, r, r);
        var text = new FormattedText(a.Number.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, NumberFace,
            r * (a.Number > 9 ? 0.95 : 1.15), IsLight(color) ? Brushes.Black : Brushes.White, 1.0);
        dc.DrawText(text, new Point(a.X1 - text.Width / 2, a.Y1 - text.Height / 2));
    }

    /// <summary>Tamanho do "quadradinho" do pixelado, proporcional à imagem.</summary>
    public static int PixelBlock(BitmapSource image) => Math.Max(8, Math.Max(image.PixelWidth, image.PixelHeight) / 70);

    /// <summary>Oculta a área usando os pixels da imagem base reduzidos e ampliados sem suavização.</summary>
    static void DrawPixelate(DrawingContext dc, Rect box, BitmapSource image)
    {
        var area = Rect.Intersect(box, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
        if (area.IsEmpty || area.Width < 2 || area.Height < 2) return;
        var rect = new Int32Rect((int)area.X, (int)area.Y, Math.Max(1, (int)area.Width), Math.Max(1, (int)area.Height));
        int block = PixelBlock(image);
        var small = new TransformedBitmap(new CroppedBitmap(image, rect),
            new ScaleTransform(Math.Max(1.0 / rect.Width, 1.0 / block), Math.Max(1.0 / rect.Height, 1.0 / block)));
        var group = new DrawingGroup();
        using (var g = group.Open()) g.DrawImage(small, new Rect(rect.X, rect.Y, rect.Width, rect.Height));
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
        dc.DrawDrawing(group);
    }

    static void DrawCropPreview(DrawingContext dc, Rect box, BitmapSource image)
    {
        var all = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        var keep = Rect.Intersect(box, all);
        if (keep.IsEmpty) return;
        var dim = Frozen(Color.FromArgb(0x99, 0, 0, 0));
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(keep));
        dc.DrawGeometry(dim, null, outside);
        double w = Math.Max(1.5, image.PixelWidth / 500.0);
        dc.DrawRectangle(null, new Pen(Brushes.White, w) { DashStyle = DashStyles.Dash }, keep);
    }

    // ---------- seleção ----------

    public static Rect Bounds(Annotation a)
    {
        switch (a.Kind)
        {
            case AnnotationKind.Text:
                var text = FormatText(a, Brushes.Black);
                return new Rect(a.X1, a.Y1, text.WidthIncludingTrailingWhitespace, text.Height);
            case AnnotationKind.Number:
                double r = NumberRadius(a);
                return new Rect(a.X1 - r, a.Y1 - r, 2 * r, 2 * r);
            case AnnotationKind.Pen when a.Path is { Count: >= 2 }:
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                for (int i = 0; i + 1 < a.Path.Count; i += 2)
                {
                    minX = Math.Min(minX, a.Path[i]); maxX = Math.Max(maxX, a.Path[i]);
                    minY = Math.Min(minY, a.Path[i + 1]); maxY = Math.Max(maxY, a.Path[i + 1]);
                }
                var penBox = new Rect(new Point(minX, minY), new Point(maxX, maxY));
                penBox.Inflate(a.Width / 2, a.Width / 2);
                return penBox;
            default:
                var boxed = a.Box;
                boxed.Inflate(a.Width / 2, a.Width / 2);
                return boxed;
        }
    }

    /// <summary>O ponto "pega" a anotação? Setas e traços pela distância à linha; o resto pela área.</summary>
    public static bool HitTest(Annotation a, Point p, double tolerance)
    {
        double reach = tolerance + a.Width / 2;
        switch (a.Kind)
        {
            case AnnotationKind.Arrow:
                return DistanceToSegment(p, a.P1, a.P2) <= reach;
            case AnnotationKind.Pen when a.Path is { Count: >= 4 }:
                for (int i = 0; i + 3 < a.Path.Count; i += 2)
                    if (DistanceToSegment(p, new Point(a.Path[i], a.Path[i + 1]), new Point(a.Path[i + 2], a.Path[i + 3])) <= reach)
                        return true;
                return false;
            default:
                var box = Bounds(a);
                box.Inflate(tolerance, tolerance);
                return box.Contains(p);
        }
    }

    static double DistanceToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        double lengthSquared = ab.LengthSquared;
        if (lengthSquared < 0.0001) return (p - a).Length;
        double t = Math.Clamp(Vector.Multiply(p - a, ab) / lengthSquared, 0, 1);
        return (p - (a + ab * t)).Length;
    }
}

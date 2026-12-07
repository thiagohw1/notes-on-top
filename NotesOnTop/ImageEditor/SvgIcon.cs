using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace NotesOnTop;

/// <summary>
/// Ícones SVG de Assets/Icons desenhados como vetor no WPF (nítidos em qualquer tamanho).
/// Lê o subconjunto usado pelos ícones: path, rect, circle, ellipse, line e g, com fill/stroke
/// (incluindo "currentColor", trocado pela cor do tema), opacidades, espessura, pontas e junções.
/// </summary>
static class SvgIcon
{
    static readonly Dictionary<string, XElement> Cache = new();

    /// <summary>Imagem do ícone; <paramref name="currentColor"/> substitui "currentColor" do SVG.</summary>
    public static Image Create(string name, Brush currentColor, double size = 20) => new()
    {
        Source = Load(name, currentColor),
        Width = size,
        Height = size,
        SnapsToDevicePixels = true,
    };

    public static DrawingImage Load(string name, Brush currentColor)
    {
        var root = Document(name);
        var group = new DrawingGroup();
        var viewBox = (root.Attribute("viewBox")?.Value ?? "0 0 24 24").Split(' ', ',').Where(s => s.Length > 0).Select(Number).ToArray();
        // retângulo transparente do tamanho do viewBox: mantém margens e centralização do desenho
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(viewBox[0], viewBox[1], viewBox[2], viewBox[3]))));
        // os atributos do próprio <svg> (stroke, fill="none", espessura…) valem para todos os filhos
        Draw(root, new Style().With(root) with { Opacity = 1 }, currentColor, group);
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    static XElement Document(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var cached)) return cached;
            var uri = new Uri($"pack://application:,,,/NotesOnTop;component/Assets/Icons/{name}.svg");
            using var stream = Application.GetResourceStream(uri)!.Stream;
            var root = XDocument.Load(stream).Root!;
            Cache[name] = root;
            return root;
        }
    }

    /// <summary>Estilo herdado de svg/g pelos elementos filhos.</summary>
    sealed record Style
    {
        public string Fill { get; init; } = "#000000";
        public string Stroke { get; init; } = "none";
        public double StrokeWidth { get; init; } = 1;
        public double Opacity { get; init; } = 1;
        public double FillOpacity { get; init; } = 1;
        public double StrokeOpacity { get; init; } = 1;
        public PenLineCap Cap { get; init; } = PenLineCap.Flat;
        public PenLineJoin Join { get; init; } = PenLineJoin.Miter;

        public Style With(XElement e) => this with
        {
            Fill = e.Attribute("fill")?.Value ?? Fill,
            Stroke = e.Attribute("stroke")?.Value ?? Stroke,
            StrokeWidth = Num(e, "stroke-width") ?? StrokeWidth,
            // opacity não é herdada: vale só para o elemento (aplicada como multiplicador)
            Opacity = Num(e, "opacity") ?? 1,
            FillOpacity = Num(e, "fill-opacity") ?? FillOpacity,
            StrokeOpacity = Num(e, "stroke-opacity") ?? StrokeOpacity,
            Cap = e.Attribute("stroke-linecap")?.Value switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, "butt" => PenLineCap.Flat, _ => Cap },
            Join = e.Attribute("stroke-linejoin")?.Value switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, "miter" => PenLineJoin.Miter, _ => Join },
        };
    }

    static void Draw(XElement element, Style inherited, Brush currentColor, DrawingGroup target)
    {
        foreach (var child in element.Elements())
        {
            var style = inherited.With(child);
            if (child.Name.LocalName == "g")
            {
                var inner = new DrawingGroup { Opacity = style.Opacity };
                Draw(child, style with { Opacity = 1 }, currentColor, inner);
                target.Children.Add(inner);
                continue;
            }
            var geometry = Shape(child);
            if (geometry == null) continue;
            var fill = Paint(style.Fill, style.FillOpacity * style.Opacity, currentColor);
            var strokeBrush = Paint(style.Stroke, style.StrokeOpacity * style.Opacity, currentColor);
            Pen? pen = strokeBrush == null ? null : new Pen(strokeBrush, style.StrokeWidth)
            {
                StartLineCap = style.Cap,
                EndLineCap = style.Cap,
                DashCap = style.Cap,
                LineJoin = style.Join,
            };
            target.Children.Add(new GeometryDrawing(fill, pen, geometry));
        }
    }

    static Geometry? Shape(XElement e)
    {
        double A(string name) => Num(e, name) ?? 0;
        switch (e.Name.LocalName)
        {
            case "path":
                return e.Attribute("d") is { } d ? Geometry.Parse(d.Value) : null;
            case "rect":
                double rx = Num(e, "rx") ?? Num(e, "ry") ?? 0;
                return new RectangleGeometry(new Rect(A("x"), A("y"), A("width"), A("height")), rx, Num(e, "ry") ?? rx);
            case "circle":
                return new EllipseGeometry(new Point(A("cx"), A("cy")), A("r"), A("r"));
            case "ellipse":
                return new EllipseGeometry(new Point(A("cx"), A("cy")), A("rx"), A("ry"));
            case "line":
                return new LineGeometry(new Point(A("x1"), A("y1")), new Point(A("x2"), A("y2")));
            default:
                return null;
        }
    }

    static Brush? Paint(string value, double opacity, Brush currentColor)
    {
        if (value is "none" or "transparent" || opacity <= 0) return null;
        Brush brush = value == "currentColor" ? currentColor.Clone() : new SolidColorBrush(ColorUtil.Parse(value));
        brush.Opacity = opacity;
        brush.Freeze();
        return brush;
    }

    static double? Num(XElement e, string name) =>
        e.Attribute(name) is { } a && double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    static double Number(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
}

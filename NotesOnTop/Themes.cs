using System.Linq;
using System.Windows.Media;

namespace NotesOnTop;

/// <param name="IsAuto">Acompanha o Windows: <see cref="Background"/>/<see cref="Foreground"/> são as cores do tema claro.</param>
public sealed record NoteTheme(string Name, Color Background, Color Foreground, bool IsAuto = false);

static class Themes
{
    public const string AutoName = "Automático";
    static readonly NoteTheme Light = new("Amarelo", ColorUtil.Parse("#FFF5A5"), ColorUtil.Parse("#3B3520"));
    static readonly NoteTheme Dark = new("Escuro", ColorUtil.Parse("#2B2B2E"), ColorUtil.Parse("#E8E8E8"));

    public static readonly NoteTheme[] All =
    {
        new(AutoName, Light.Background, Light.Foreground, IsAuto: true),
        Light,
        new("Laranja", ColorUtil.Parse("#FFD8AE"), ColorUtil.Parse("#4A3015")),
        new("Rosa",    ColorUtil.Parse("#FFD3E4"), ColorUtil.Parse("#4A2233")),
        new("Lilás",   ColorUtil.Parse("#E4D6FF"), ColorUtil.Parse("#36295A")),
        new("Azul",    ColorUtil.Parse("#CBE5FF"), ColorUtil.Parse("#1F3550")),
        new("Verde",   ColorUtil.Parse("#CFF0C6"), ColorUtil.Parse("#23402A")),
        new("Cinza",   ColorUtil.Parse("#E7E7E7"), ColorUtil.Parse("#2E2E2E")),
        new("Branco",  ColorUtil.Parse("#FFFFFF"), ColorUtil.Parse("#222222")),
        Dark,
        new("Noite",   ColorUtil.Parse("#1E2A38"), ColorUtil.Parse("#D8E4F0")),
    };

    /// <summary>Tema pelo nome; nome desconhecido cai no amarelo.</summary>
    public static NoteTheme Get(string? name) => All.FirstOrDefault(t => t.Name == name) ?? Light;

    /// <summary>Cores efetivas da nota (personalizada, tema fixo ou automático conforme o Windows).</summary>
    public static (Color Background, Color Foreground) Resolve(NoteData data)
    {
        if (ColorUtil.TryParse(data.CustomBackground, out var bg))
            return (bg, ColorUtil.IsDark(bg) ? ColorUtil.Parse("#ECECEC") : ColorUtil.Parse("#262626"));
        var theme = Get(data.Theme);
        if (theme.IsAuto) theme = Native.IsSystemDark() ? Dark : Light;
        return (theme.Background, theme.Foreground);
    }

    /// <summary>Amostra para menus: metade clara, metade escura no tema automático.</summary>
    public static Brush SwatchBrush(NoteTheme theme)
    {
        if (!theme.IsAuto) return new SolidColorBrush(theme.Background);
        var brush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
        brush.GradientStops.Add(new GradientStop(Light.Background, 0.5));
        brush.GradientStops.Add(new GradientStop(Dark.Background, 0.5));
        return brush;
    }

    public static Color DarkBackground => Dark.Background;
}

static class ColorUtil
{
    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static bool TryParse(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { color = Parse(hex); return true; }
        catch { return false; }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static bool IsDark(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 140;

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));
}

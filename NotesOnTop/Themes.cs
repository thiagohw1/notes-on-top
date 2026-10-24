using System.Linq;
using System.Windows.Media;

namespace NotesOnTop;

public sealed record NoteTheme(string Name, Color Background, Color Foreground);

static class Themes
{
    public static readonly NoteTheme[] All =
    {
        new("Amarelo", ColorUtil.Parse("#FFF5A5"), ColorUtil.Parse("#3B3520")),
        new("Laranja", ColorUtil.Parse("#FFD8AE"), ColorUtil.Parse("#4A3015")),
        new("Rosa",    ColorUtil.Parse("#FFD3E4"), ColorUtil.Parse("#4A2233")),
        new("Lilás",   ColorUtil.Parse("#E4D6FF"), ColorUtil.Parse("#36295A")),
        new("Azul",    ColorUtil.Parse("#CBE5FF"), ColorUtil.Parse("#1F3550")),
        new("Verde",   ColorUtil.Parse("#CFF0C6"), ColorUtil.Parse("#23402A")),
        new("Cinza",   ColorUtil.Parse("#E7E7E7"), ColorUtil.Parse("#2E2E2E")),
        new("Branco",  ColorUtil.Parse("#FFFFFF"), ColorUtil.Parse("#222222")),
        new("Escuro",  ColorUtil.Parse("#2B2B2E"), ColorUtil.Parse("#E8E8E8")),
        new("Noite",   ColorUtil.Parse("#1E2A38"), ColorUtil.Parse("#D8E4F0")),
    };

    public static NoteTheme Get(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

    public static (Color Background, Color Foreground) Resolve(NoteData data)
    {
        if (ColorUtil.TryParse(data.CustomBackground, out var bg))
            return (bg, ColorUtil.IsDark(bg) ? ColorUtil.Parse("#ECECEC") : ColorUtil.Parse("#262626"));
        var theme = Get(data.Theme);
        return (theme.Background, theme.Foreground);
    }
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

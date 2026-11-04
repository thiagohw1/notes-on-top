using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NotesOnTop;

/// <summary>Texto puro das notas (para busca e títulos) e busca sem diferenciar maiúsculas e acentos.</summary>
static class NoteText
{
    static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;
    const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Texto do XAML salvo, um parágrafo por linha (sem abrir a nota).</summary>
    public static string FromXaml(string xaml)
    {
        if (string.IsNullOrWhiteSpace(xaml)) return "";
        try
        {
            var root = XDocument.Parse(xaml).Root;
            if (root == null) return "";
            var text = new StringBuilder();
            foreach (var para in root.Descendants().Where(e => e.Name.LocalName == "Paragraph"))
            {
                // o texto pode estar dentro de <Run>, direto no <Paragraph> ou no atributo Run.Text
                foreach (var node in para.DescendantNodes())
                {
                    if (node is XText t && t.Parent?.Name.LocalName is "Run" or "Paragraph" or "Span" or "Hyperlink"
                            or "Bold" or "Italic" or "Underline")
                        text.Append(t.Value);
                    else if (node is XElement { Name.LocalName: "Run" } run && run.Attribute("Text") is { } attribute)
                        text.Append(attribute.Value);
                }
                text.Append('\n');
            }
            return text.ToString();
        }
        catch { return ""; }
    }

    public static int ImageCount(string xaml) =>
        string.IsNullOrEmpty(xaml) ? 0 : Regex.Matches(xaml, @"NoteImage\b").Count;

    /// <summary>Primeira linha com texto (sem as caixas da checklist).</summary>
    public static string Title(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim().TrimStart(NoteEditor.Unchecked, NoteEditor.Checked).Trim();
            if (t.Length > 0) return t.Length > 60 ? t[..60] + "…" : t;
        }
        return "(nota sem título)";
    }

    /// <summary>Posição da busca no texto, ignorando maiúsculas e acentos; -1 se não achou.</summary>
    public static int Find(string text, string query) =>
        string.IsNullOrWhiteSpace(query) ? -1 : Compare.IndexOf(text, query.Trim(), Loose);

    /// <summary>
    /// Trecho em volta da posição encontrada (uma linha só), dividido em antes / encontrado / depois.
    /// O tamanho do trecho encontrado é medido no próprio texto (pode ter acentos que a busca não tinha).
    /// </summary>
    public static (string Before, string Match, string After) Snippet(string text, string query, int index, int around = 40)
    {
        var q = query.Trim();
        if (index < 0 || index >= text.Length || q.Length == 0) return ("", "", "");
        int length = q.Length;
        // ajusta o tamanho para cobrir o trecho real (ex.: "acao" achou "ação")
        for (int len = Math.Max(1, q.Length - 2); len <= Math.Min(text.Length - index, q.Length + 4); len++)
            if (Compare.Compare(text, index, len, q, 0, q.Length, Loose) == 0) { length = len; break; }

        // só a linha (parágrafo) onde o termo aparece
        int lineStart = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        int lineEnd = text.IndexOf('\n', index);
        if (lineEnd < 0) lineEnd = text.Length;
        int start = Math.Max(lineStart, index - around);
        int end = Math.Min(lineEnd, index + length + around);
        string Clean(string s) => Spaces.Replace(s, " ");
        var before = Clean(text[start..index]);
        var match = Clean(text.Substring(index, Math.Min(length, text.Length - index)));
        var after = Clean(text[Math.Min(text.Length, index + length)..end]);
        return ((start > lineStart ? "…" : "") + before.TrimStart(), match, after.TrimEnd() + (end < lineEnd ? "…" : ""));
    }

    /// <summary>Começo do texto para mostrar sob o título quando não há busca.</summary>
    public static string Preview(string text, int max = 90)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Skip(1);
        var joined = Spaces.Replace(string.Join(" · ", lines), " ");
        return joined.Length > max ? joined[..max] + "…" : joined;
    }
}

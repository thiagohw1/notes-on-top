using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;

namespace NotesOnTop;

/// <summary>
/// Links: endereços digitados ou colados (http, https, www., e-mail) viram links automaticamente;
/// Ctrl+clique abre no navegador. Clique simples continua só posicionando o cursor para editar.
/// </summary>
public sealed partial class NoteEditor
{
    static readonly Regex UrlPattern = new(
        @"(?<![\w@/.])(?:(?:https?://|www\.)[^\s<>""]+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    const string LinkHint = "Ctrl+clique para abrir";

    // ---------- detecção automática ----------

    public void AutoLinkDocument() => AutoLink(Descendants(_rtb.Document).OfType<Paragraph>());

    /// <summary>Parágrafo do cursor e, depois de um Enter, o anterior.</summary>
    void AutoLinkNearCaret(bool includePrevious)
    {
        if (_rtb.CaretPosition.Paragraph is not { } para) return;
        var targets = new List<Paragraph> { para };
        if (includePrevious)
        {
            var previous = Descendants(_rtb.Document).OfType<Paragraph>().TakeWhile(p => p != para).LastOrDefault();
            if (previous != null) targets.Add(previous);
        }
        AutoLink(targets);
    }

    void AutoLink(IEnumerable<Paragraph> paragraphs)
    {
        // posições calculadas antes de alterar o documento; os links são criados de trás para frente
        var found = new List<(TextPointer Start, TextPointer End, Uri Uri)>();
        foreach (var run in paragraphs.SelectMany(p => Descendants(p).OfType<Run>()).Where(r => FindLink(r) == null))
        {
            foreach (Match m in UrlPattern.Matches(run.Text))
            {
                var value = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '"', '\'');
                if (ToUri(value) is not { } uri) continue;
                var start = run.ContentStart.GetPositionAtOffset(m.Index);
                var end = start?.GetPositionAtOffset(value.Length);
                if (start != null && end != null) found.Add((start, end, uri));
            }
        }
        if (found.Count == 0) return;

        _rtb.BeginChange();
        try
        {
            foreach (var (start, end, uri) in found.OrderByDescending(f => f.Start, PointerOrder.Instance))
                new Hyperlink(start, end) { NavigateUri = uri, ToolTip = $"{Display(uri)}\n{LinkHint}" };
        }
        catch (Exception ex) { Log.Error("Falha ao criar link", ex); }
        finally { _rtb.EndChange(); }
    }

    sealed class PointerOrder : IComparer<TextPointer>
    {
        public static readonly PointerOrder Instance = new();
        public int Compare(TextPointer? a, TextPointer? b) => a!.CompareTo(b);
    }

    /// <summary>Converte texto digitado em endereço: www. ganha https://, e-mail vira mailto:.</summary>
    public static Uri? ToUri(string text)
    {
        text = text.Trim();
        if (text.Length < 4 || text.EndsWith("www.", StringComparison.OrdinalIgnoreCase)) return null;
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) text = "https://" + text;
        else if (!text.Contains("://") && !text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            text = text.Contains('@') && !text.Contains('/') ? "mailto:" + text : "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
               && uri.Scheme is "http" or "https" or "mailto" or "ftp" ? uri : null;
    }

    static string Display(Uri uri) => uri.Scheme == "mailto" ? uri.OriginalString[7..] : uri.OriginalString;

    // ---------- consultas e ações ----------

    /// <summary>Link que contém o elemento/posição, ou null.</summary>
    static Hyperlink? FindLink(DependencyObject? start)
    {
        for (var el = start; el is TextElement te; el = te.Parent)
            if (te is Hyperlink link) return link;
        return null;
    }

    static Hyperlink? LinkAt(TextPointer? pos) => FindLink(pos?.Parent);

    /// <summary>Link onde está o cursor (ou o início da seleção).</summary>
    public Hyperlink? LinkAtCaret => LinkAt(Sel.Start);

    /// <summary>A seleção está num único parágrafo (requisito para virar link).</summary>
    public bool CanInsertLink => !Sel.IsEmpty && Sel.Start.Paragraph != null && Sel.Start.Paragraph == Sel.End.Paragraph;

    public static string AddressOf(Hyperlink link) => link.NavigateUri is { } uri ? Display(uri) : "";

    public void OpenLink(Hyperlink link)
    {
        if (link.NavigateUri is not { } uri) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error($"Falha ao abrir {uri}", ex); }
    }

    public void CopyLink(Hyperlink link) => Clipboard.SetText(AddressOf(link));

    /// <summary>Cria link na seleção ou altera o endereço do link onde está o cursor.</summary>
    public bool SetLink(string address)
    {
        if (ToUri(address) is not { } uri) return false;
        var tip = $"{Display(uri)}\n{LinkHint}";
        if (LinkAtCaret is { } existing)
        {
            existing.NavigateUri = uri;
            existing.ToolTip = tip;
            _changed();
            return true;
        }
        if (!CanInsertLink) return false;
        _rtb.BeginChange();
        try { new Hyperlink(Sel.Start, Sel.End) { NavigateUri = uri, ToolTip = tip }; }
        catch (Exception ex) { Log.Error("Falha ao inserir link", ex); return false; }
        finally { _rtb.EndChange(); }
        return true;
    }

    /// <summary>Remove o link mantendo o texto.</summary>
    public void RemoveLink(Hyperlink link)
    {
        _rtb.BeginChange();
        try
        {
            var siblings = link.SiblingInlines;
            foreach (var inline in link.Inlines.ToList())
            {
                link.Inlines.Remove(inline);
                siblings.InsertBefore(link, inline);
            }
            siblings.Remove(link);
        }
        finally { _rtb.EndChange(); }
    }
}

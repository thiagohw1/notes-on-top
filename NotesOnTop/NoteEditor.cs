using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotesOnTop;

/// <summary>
/// Comportamentos do editor da nota: atalhos digitados ("[]" vira checklist, "1." vira lista
/// numerada, "-" vira marcadores) e os comandos de formatação usados pelo menu de contexto.
/// Itens de checklist são parágrafos que começam com ☐ ou ☑; clicar no símbolo marca/desmarca.
/// </summary>
public sealed partial class NoteEditor
{
    public const char Unchecked = '☐';
    public const char Checked = '☑';
    public static readonly double[] Sizes = { 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 60, 72 };
    public static readonly Color DefaultHighlight = Color.FromRgb(0xFF, 0xF1, 0x76);

    static readonly Regex NumberedPrefix = new(@"^(\d{1,3})[.)] $");
    static readonly Color ClearMarker = Color.FromArgb(1, 2, 3, 4);

    readonly RichTextBox _rtb;
    readonly Func<Brush> _themeForeground;
    readonly string _noteId;
    /// <summary>Avisa a nota de mudanças que não passam pelo texto (ex.: tamanho de imagem).</summary>
    readonly Action _changed;

    public NoteEditor(RichTextBox rtb, Func<Brush> themeForeground, string noteId, Action changed)
    {
        _rtb = rtb;
        _themeForeground = themeForeground;
        _noteId = noteId;
        _changed = changed;
        rtb.PreviewKeyDown += OnPreviewKeyDown;
        rtb.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDownAfterEditor), true);
        rtb.AddHandler(UIElement.TextInputEvent, new TextCompositionEventHandler(OnTextInputAfterEditor), true);
        rtb.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        rtb.PreviewMouseMove += OnPreviewMouseMove;
        rtb.PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
        DataObject.AddPastingHandler(rtb, OnPasting);
        HookImages();
    }

    TextSelection Sel => _rtb.Selection;

    // ---------- estado da seleção ----------

    public bool IsBold => Equals(Sel.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
    public bool IsItalic => Equals(Sel.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
    public bool IsHighlighted => Sel.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush b && b.Color.A > 0;

    public bool HasDecoration(TextDecorationLocation location) =>
        Sel.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection c && c.Any(d => d.Location == location);

    public double CurrentFontSize =>
        Sel.GetPropertyValue(TextElement.FontSizeProperty) is double d ? d : _rtb.Document.FontSize;

    public string? CurrentFontFamily => (Sel.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily)?.Source;

    public bool InList(params TextMarkerStyle[] styles) =>
        Sel.Start.Paragraph?.Parent is ListItem { List: { } list } && styles.Contains(list.MarkerStyle);

    public bool InNumberedList => InList(TextMarkerStyle.Decimal, TextMarkerStyle.LowerLatin, TextMarkerStyle.UpperLatin,
        TextMarkerStyle.LowerRoman, TextMarkerStyle.UpperRoman);

    public bool InBulletList => InList(TextMarkerStyle.Disc, TextMarkerStyle.Circle, TextMarkerStyle.Square, TextMarkerStyle.Box);

    public bool SelectionIsChecklist
    {
        get
        {
            var paras = SelectedParagraphs().ToList();
            return paras.Count > 0 && paras.All(IsChecklist);
        }
    }

    // ---------- formatação ----------

    public void ToggleBold() => EditingCommands.ToggleBold.Execute(null, _rtb);
    public void ToggleItalic() => EditingCommands.ToggleItalic.Execute(null, _rtb);

    /// <summary>Liga/desliga sublinhado ou tachado preservando a outra decoração.</summary>
    public void ToggleDecoration(TextDecorationLocation location)
    {
        var current = Sel.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        bool has = current?.Any(d => d.Location == location) == true;
        var result = new TextDecorationCollection();
        if (current != null)
            foreach (var d in current.Where(d => d.Location != location)) result.Add(d);
        if (!has)
            result.Add(location == TextDecorationLocation.Strikethrough ? TextDecorations.Strikethrough[0] : TextDecorations.Underline[0]);
        Sel.ApplyPropertyValue(Inline.TextDecorationsProperty, result);
    }

    public void SetForeground(Color c) => Sel.ApplyPropertyValue(TextElement.ForegroundProperty, new SolidColorBrush(c));

    public void ResetForeground()
    {
        if (Sel.IsEmpty) Sel.ApplyPropertyValue(TextElement.ForegroundProperty, _themeForeground());
        else ClearInline(TextElement.ForegroundProperty);
    }

    public void SetHighlight(Color c) => Sel.ApplyPropertyValue(TextElement.BackgroundProperty, new SolidColorBrush(c));

    public void ClearHighlight()
    {
        if (Sel.IsEmpty) Sel.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent);
        else ClearInline(TextElement.BackgroundProperty);
    }

    public void SetFontFamily(string family) => Sel.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(family));
    public void SetFontSize(double size) => Sel.ApplyPropertyValue(TextElement.FontSizeProperty, size);

    public void ChangeFontSize(int direction)
    {
        double current = CurrentFontSize;
        double next = direction > 0
            ? Sizes.FirstOrDefault(s => s > current + 0.1, current + 4)
            : Sizes.LastOrDefault(s => s < current - 0.1, Math.Max(6, current - 2));
        SetFontSize(next);
    }

    public void ClearFormatting() => Sel.ClearAllProperties();

    public void ToggleNumbering() => EditingCommands.ToggleNumbering.Execute(null, _rtb);
    public void ToggleBullets() => EditingCommands.ToggleBullets.Execute(null, _rtb);

    public void ToggleChecklist()
    {
        var paras = SelectedParagraphs().ToList();
        if (paras.Count == 0) return;
        bool remove = paras.All(IsChecklist);
        _rtb.BeginChange();
        try
        {
            foreach (var p in paras)
            {
                if (remove) RemoveGlyph(p);
                else if (!IsChecklist(p)) InsertGlyph(p);
            }
            if (!remove && Sel.IsEmpty && _rtb.CaretPosition.Paragraph is { } caretPara && Text(caretPara).Length <= 2)
                _rtb.CaretPosition = PosAt(caretPara, 2);
        }
        finally { _rtb.EndChange(); }
    }

    public void Cut() => ApplicationCommands.Cut.Execute(null, _rtb);
    public void Copy() => ApplicationCommands.Copy.Execute(null, _rtb);
    public void Paste() => ApplicationCommands.Paste.Execute(null, _rtb);
    public void SelectAll() => _rtb.SelectAll();

    public void PastePlain()
    {
        if (!Clipboard.ContainsText()) return;
        var text = Clipboard.GetText().Replace("\r\n", "\n");
        _rtb.BeginChange();
        try
        {
            Sel.Text = text;
            var end = Sel.End;
            Sel.Select(end, end);
        }
        finally { _rtb.EndChange(); }
    }

    /// <summary>
    /// Remove o valor local de uma propriedade no trecho selecionado (ex.: voltar à cor do tema).
    /// Aplica um valor marcador e depois limpa todos os elementos que ficaram com ele.
    /// </summary>
    void ClearInline(DependencyProperty property)
    {
        _rtb.BeginChange();
        try
        {
            Sel.ApplyPropertyValue(property, new SolidColorBrush(ClearMarker));
            foreach (var el in Descendants(_rtb.Document).OfType<TextElement>().ToList())
                if (el.ReadLocalValue(property) is SolidColorBrush b && b.Color == ClearMarker)
                    el.ClearValue(property);
        }
        finally { _rtb.EndChange(); }
    }

    // ---------- checklist ----------

    /// <summary>Olha só o primeiro caractere do parágrafo (usado a cada movimento do mouse).</summary>
    public static bool IsChecklist(Paragraph p)
    {
        for (var nav = p.ContentStart; nav != null && nav.CompareTo(p.ContentEnd) < 0;
             nav = nav.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (nav.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
            var run = nav.GetTextInRun(LogicalDirection.Forward);
            if (run.Length > 0) return run[0] == Unchecked || run[0] == Checked;
        }
        return false;
    }

    static string Text(Paragraph p) => new TextRange(p.ContentStart, p.ContentEnd).Text;

    static void InsertGlyph(Paragraph p)
    {
        p.ContentStart.InsertTextInRun($"{Unchecked} ");
        new TextRange(p.ContentStart, PosAt(p, 2))
            .ApplyPropertyValue(Inline.TextDecorationsProperty, new TextDecorationCollection());
    }

    static void RemoveGlyph(Paragraph p)
    {
        var t = Text(p);
        int length = t.Length > 1 && t[1] == ' ' ? 2 : 1;
        new TextRange(p.ContentStart, PosAt(p, length)).Text = "";
    }

    void ToggleCheck(Paragraph p)
    {
        _rtb.BeginChange();
        try
        {
            var glyph = new TextRange(p.ContentStart, PosAt(p, 1));
            bool check = glyph.Text[0] == Unchecked;
            glyph.Text = check ? Checked.ToString() : Unchecked.ToString();
            var rest = new TextRange(PosAt(p, 1), p.ContentEnd);
            rest.ApplyPropertyValue(Inline.TextDecorationsProperty,
                check ? TextDecorations.Strikethrough : new TextDecorationCollection());
        }
        finally { _rtb.EndChange(); }
    }

    /// <summary>Parágrafo de checklist cujo símbolo está sob o ponto, ou null.</summary>
    Paragraph? CheckboxAt(Point point)
    {
        var pos = _rtb.GetPositionFromPoint(point, false);
        if (pos?.Paragraph is not { } para || !IsChecklist(para)) return null;
        return pos.CompareTo(PosAt(para, 1)) <= 0 ? para : null;
    }

    // ---------- eventos ----------

    // O RichTextBox processa a digitação em lote (prioridade Background). Por isso os atalhos
    // "[]", "1. " e o Enter da checklist rodam depois, na mesma fila, quando o texto digitado
    // já está no documento.

    void OnKeyDownAfterEditor(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Enter) AfterTyping(() => { AutoLinkNearCaret(includePrevious: true); AfterEnter(); });
        else if (e.Key == Key.Space) AfterTyping(() => { AutoLinkNearCaret(includePrevious: false); AfterSpace(); });
    }

    void OnTextInputAfterEditor(object sender, TextCompositionEventArgs e)
    {
        if (e.Text == "]") AfterTyping(AfterBracket);
    }

    void AfterTyping(Action action) => _rtb.Dispatcher.BeginInvoke(action, DispatcherPriority.Background);

    /// <summary>Texto entre o início do parágrafo e o cursor, ou null se houver seleção.</summary>
    string? TextBeforeCaret(out Paragraph para)
    {
        para = null!;
        if (!Sel.IsEmpty || _rtb.CaretPosition.Paragraph is not { } p) return null;
        para = p;
        return new TextRange(p.ContentStart, _rtb.CaretPosition).Text;
    }

    /// <summary>"[]" ou "[ ]" no início da linha → item de checklist.</summary>
    void AfterBracket()
    {
        if (TextBeforeCaret(out var para) is not ("[]" or "[ ]") || IsChecklist(para)) return;
        _rtb.BeginChange();
        try
        {
            new TextRange(para.ContentStart, _rtb.CaretPosition).Text = "";
            InsertGlyph(para);
            _rtb.CaretPosition = PosAt(para, 2);
        }
        finally { _rtb.EndChange(); }
    }

    /// <summary>"1. " → lista numerada; "- " ou "* " → marcadores.</summary>
    void AfterSpace()
    {
        var before = TextBeforeCaret(out var para);
        if (before == null || para.Parent is ListItem) return;
        var match = NumberedPrefix.Match(before);
        bool bullet = before is "- " or "* ";
        if (!match.Success && !bullet) return;

        _rtb.BeginChange();
        try
        {
            new TextRange(para.ContentStart, _rtb.CaretPosition).Text = "";
            if (bullet)
            {
                ToggleBullets();
            }
            else
            {
                ToggleNumbering();
                int start = int.Parse(match.Groups[1].Value);
                if (start > 1 && _rtb.CaretPosition.Paragraph?.Parent is ListItem { List: { } list } item
                    && list.ListItems.FirstListItem == item)
                    list.StartIndex = start;
            }
        }
        finally { _rtb.EndChange(); }
    }

    /// <summary>Enter depois de um item de checklist cria outro item; Enter num item vazio encerra a checklist.</summary>
    void AfterEnter()
    {
        if (!Sel.IsEmpty || _rtb.CaretPosition.Paragraph is not { } para
            || para.PreviousBlock is not Paragraph prev || !IsChecklist(prev) || IsChecklist(para))
            return;

        _rtb.BeginChange();
        try
        {
            if (Text(prev).Trim().Length <= 1 && Text(para).Length == 0)
            {
                RemoveGlyph(prev);
                para.SiblingBlocks?.Remove(para);
                _rtb.CaretPosition = prev.ContentStart;
                return;
            }
            bool caretAtStart = new TextRange(para.ContentStart, _rtb.CaretPosition).Text.Length == 0;
            new TextRange(para.ContentStart, para.ContentEnd)
                .ApplyPropertyValue(Inline.TextDecorationsProperty, new TextDecorationCollection());
            InsertGlyph(para);
            if (caretAtStart) _rtb.CaretPosition = PosAt(para, 2);
        }
        finally { _rtb.EndChange(); }
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

        if (e.Key == Key.Enter && mods == ModifierKeys.None)
        {
            if (ExitEmptyListItem()) e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.U)
        {
            ToggleDecoration(TextDecorationLocation.Underline);
            e.Handled = true;
        }
        else if (mods == CtrlShift && e.Key == Key.X)
        {
            ToggleDecoration(TextDecorationLocation.Strikethrough);
            e.Handled = true;
        }
        else if (mods == CtrlShift && e.Key == Key.H)
        {
            if (IsHighlighted) ClearHighlight(); else SetHighlight(DefaultHighlight);
            e.Handled = true;
        }
        else if (mods == CtrlShift && e.Key == Key.OemPeriod)
        {
            ChangeFontSize(+1);
            e.Handled = true;
        }
        else if (mods == CtrlShift && e.Key == Key.OemComma)
        {
            ChangeFontSize(-1);
            e.Handled = true;
        }
        else if (mods == CtrlShift && e.Key == Key.V)
        {
            PastePlain();
            e.Handled = true;
        }
    }

    /// <summary>Enter num item vazio de lista numerada/marcadores encerra a lista.</summary>
    bool ExitEmptyListItem()
    {
        if (!Sel.IsEmpty || _rtb.CaretPosition.Paragraph is not { Parent: ListItem } para || Text(para).Length != 0)
            return false;
        if (InNumberedList) ToggleNumbering(); else ToggleBullets();
        return true;
    }

    void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (HandleImageMouseDown(e)) return;
        var point = e.GetPosition(_rtb);
        if (Keyboard.Modifiers == ModifierKeys.Control && LinkAt(_rtb.GetPositionFromPoint(point, false)) is { } link)
        {
            OpenLink(link);
            e.Handled = true;
        }
        else if (CheckboxAt(point) is { } para)
        {
            ToggleCheck(para);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Clique direito sobre imagem a seleciona; sobre o texto selecionado mantém a seleção
    /// (o menu mostra as opções do que está selecionado).
    /// </summary>
    void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(_rtb);
        if (ImageAt(point) is { } image)
        {
            SelectImage(image);
            e.Handled = true;
            return;
        }
        if (Sel.IsEmpty) return;
        var pos = _rtb.GetPositionFromPoint(point, true);
        if (pos != null && pos.CompareTo(Sel.Start) >= 0 && pos.CompareTo(Sel.End) <= 0)
        {
            _rtb.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Cursor: mão sobre caixa da checklist e sobre link com Ctrl; seta diagonal na alça da imagem.</summary>
    void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (HandleImageMouseMove(e)) return;
        Cursor? cursor = null;
        if (e.LeftButton == MouseButtonState.Released)
        {
            var point = e.GetPosition(_rtb);
            if (IsOverImageHandle(point)) cursor = Cursors.SizeNWSE;
            else if (CheckboxAt(point) != null
                     || (Keyboard.Modifiers == ModifierKeys.Control && LinkAt(_rtb.GetPositionFromPoint(point, false)) != null))
                cursor = Cursors.Hand;
        }
        if (cursor == null && !_rtb.ForceCursor) return;
        _rtb.ForceCursor = cursor != null;
        if (cursor != null) _rtb.Cursor = cursor;
        else _rtb.ClearValue(FrameworkElement.CursorProperty);
    }

    /// <summary>
    /// Colagem de texto: imagens embutidas em RTF viram texto simples (imagens entram pelo
    /// Ctrl+V tratado em NoteEditor.Images) e endereços colados viram links.
    /// </summary>
    void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        var data = e.DataObject;
        bool hasText = data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text);
        if (!hasText && !data.GetDataPresent(DataFormats.Xaml) && !data.GetDataPresent(DataFormats.Rtf))
        {
            e.CancelCommand();
            return;
        }
        if (e.FormatToApply == DataFormats.Rtf && data.GetData(DataFormats.Rtf) is string rtf && rtf.Contains("\\pict"))
            e.FormatToApply = hasText ? DataFormats.UnicodeText : e.FormatToApply;
        AfterTyping(AutoLinkDocument);
    }

    // ---------- utilitários de documento ----------

    IEnumerable<Paragraph> SelectedParagraphs()
    {
        var start = Sel.Start;
        var end = Sel.End;
        return Descendants(_rtb.Document).OfType<Paragraph>()
            .Where(p => p.ContentEnd.CompareTo(start) >= 0 && p.ContentStart.CompareTo(end) <= 0);
    }

    public static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    /// <summary>Posição após <paramref name="chars"/> caracteres de texto do parágrafo.</summary>
    static TextPointer PosAt(Paragraph p, int chars)
    {
        var nav = p.ContentStart;
        while (nav != null && nav.CompareTo(p.ContentEnd) < 0)
        {
            if (nav.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                string run = nav.GetTextInRun(LogicalDirection.Forward);
                if (run.Length >= chars) return nav.GetPositionAtOffset(chars) ?? p.ContentEnd;
                chars -= run.Length;
                nav = nav.GetPositionAtOffset(run.Length);
            }
            else
            {
                if (chars == 0) return nav;
                nav = nav.GetNextContextPosition(LogicalDirection.Forward);
            }
        }
        return p.ContentEnd;
    }
}

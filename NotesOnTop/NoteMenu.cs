using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotesOnTop;

/// <summary>Menu do botão direito da nota, reconstruído a cada abertura para refletir a seleção atual.</summary>
static class NoteMenu
{
    static readonly (string Name, string Hex)[] TextColors =
    {
        ("Preto", "#202020"), ("Cinza", "#6B6B6B"), ("Branco", "#FFFFFF"), ("Vermelho", "#D32F2F"),
        ("Laranja", "#EF6C00"), ("Amarelo", "#F9A825"), ("Verde", "#2E7D32"), ("Azul", "#1565C0"),
        ("Roxo", "#6A1B9A"), ("Rosa", "#C2185B"),
    };

    static readonly (string Name, string Hex)[] HighlightColors =
    {
        ("Amarelo", "#FFF176"), ("Verde", "#B9F6CA"), ("Azul", "#B3E5FC"), ("Rosa", "#F8BBD0"),
        ("Laranja", "#FFCC80"), ("Lilás", "#D1C4E9"), ("Cinza", "#E0E0E0"),
    };

    public static readonly string[] Fonts =
    {
        "Segoe UI", "Calibri", "Arial", "Verdana", "Georgia", "Times New Roman",
        "Consolas", "Cascadia Code", "Comic Sans MS", "Segoe Print", "Segoe Script", "Ink Free",
    };

    public static void Populate(ContextMenu menu, NoteWindow note)
    {
        var ed = note.Ed;
        bool hasSelection = !note.Editor.Selection.IsEmpty;
        var items = menu.Items;
        items.Clear();

        // texto
        items.Add(Item("Negrito", ed.ToggleBold, "Ctrl+B", ed.IsBold));
        items.Add(Item("Itálico", ed.ToggleItalic, "Ctrl+I", ed.IsItalic));
        items.Add(Item("Sublinhado", () => ed.ToggleDecoration(TextDecorationLocation.Underline), "Ctrl+U",
            ed.HasDecoration(TextDecorationLocation.Underline)));
        items.Add(Item("Tachado", () => ed.ToggleDecoration(TextDecorationLocation.Strikethrough), "Ctrl+Shift+X",
            ed.HasDecoration(TextDecorationLocation.Strikethrough)));
        items.Add(new Separator());

        var color = Sub("Cor do texto");
        foreach (var (name, hex) in TextColors)
        {
            var c = ColorUtil.Parse(hex);
            color.Items.Add(Item(name, () => ed.SetForeground(c), icon: Swatch(c)));
        }
        color.Items.Add(new Separator());
        color.Items.Add(Item("Padrão da nota", ed.ResetForeground));
        color.Items.Add(Item("Personalizada…", () => Later(note, () =>
        {
            if (ColorPicker.TryPick(note, Colors.Black, out var c)) ed.SetForeground(c);
        })));
        items.Add(color);

        var highlight = Sub("Marca-texto");
        foreach (var (name, hex) in HighlightColors)
        {
            var c = ColorUtil.Parse(hex);
            highlight.Items.Add(Item(name, () => ed.SetHighlight(c), name == "Amarelo" ? "Ctrl+Shift+H" : null, icon: Swatch(c)));
        }
        highlight.Items.Add(new Separator());
        highlight.Items.Add(Item("Nenhum", ed.ClearHighlight));
        highlight.Items.Add(Item("Personalizado…", () => Later(note, () =>
        {
            if (ColorPicker.TryPick(note, NoteEditor.DefaultHighlight, out var c)) ed.SetHighlight(c);
        })));
        items.Add(highlight);

        var font = Sub("Fonte");
        var currentFont = ed.CurrentFontFamily;
        foreach (var family in Fonts)
        {
            var f = family;
            font.Items.Add(Item(FontHeader(f), () => ed.SetFontFamily(f), isChecked: f == currentFont));
        }
        items.Add(font);

        var size = Sub("Tamanho");
        size.Items.Add(Item("Aumentar", () => ed.ChangeFontSize(+1), "Ctrl+Shift+>"));
        size.Items.Add(Item("Diminuir", () => ed.ChangeFontSize(-1), "Ctrl+Shift+<"));
        size.Items.Add(new Separator());
        var currentSize = ed.CurrentFontSize;
        foreach (var value in NoteEditor.Sizes)
        {
            var v = value;
            size.Items.Add(Item(v.ToString(), () => ed.SetFontSize(v), isChecked: Math.Abs(currentSize - v) < 0.1));
        }
        items.Add(size);
        items.Add(Item("Limpar formatação", ed.ClearFormatting));
        items.Add(new Separator());

        // listas
        items.Add(Item("Lista numerada", ed.ToggleNumbering, "1. + espaço", ed.InNumberedList));
        items.Add(Item("Lista com marcadores", ed.ToggleBullets, "- + espaço", ed.InBulletList));
        items.Add(Item("Checklist", ed.ToggleChecklist, "[ ] + texto", ed.SelectionIsChecklist));
        items.Add(new Separator());

        // área de transferência
        var cut = Item("Recortar", ed.Cut, "Ctrl+X");
        cut.IsEnabled = hasSelection;
        var copy = Item("Copiar", ed.Copy, "Ctrl+C");
        copy.IsEnabled = hasSelection;
        items.Add(cut);
        items.Add(copy);
        items.Add(Item("Colar", ed.Paste, "Ctrl+V"));
        items.Add(Item("Colar sem formatação", ed.PastePlain, "Ctrl+Shift+V"));
        items.Add(new Separator());

        // nota
        items.Add(Item("Sempre visível", note.ToggleTopmost, "Ctrl+T", note.Topmost));

        var noteColor = Sub("Cor da nota");
        foreach (var theme in Themes.All)
        {
            var name = theme.Name;
            noteColor.Items.Add(Item(name, () => note.SetTheme(name),
                isChecked: note.Data.CustomBackground == null && note.Data.Theme == name, icon: Swatch(theme.Background)));
        }
        noteColor.Items.Add(new Separator());
        noteColor.Items.Add(Item("Personalizada…", () => Later(note, () =>
        {
            if (ColorPicker.TryPick(note, Themes.Resolve(note.Data).Background, out var c)) note.SetCustomBackground(c);
        })));
        items.Add(noteColor);

        var noteSettings = Sub("Nota");
        var noteFont = Sub("Fonte da nota");
        foreach (var family in Fonts)
        {
            var f = family;
            noteFont.Items.Add(Item(FontHeader(f), () => note.SetNoteFont(f), isChecked: note.Data.FontFamily == f));
        }
        noteSettings.Items.Add(noteFont);
        var noteSize = Sub("Tamanho da fonte da nota");
        foreach (var value in NoteEditor.Sizes)
        {
            var v = value;
            noteSize.Items.Add(Item(v.ToString(), () => note.SetNoteFontSize(v), isChecked: Math.Abs(note.Data.FontSize - v) < 0.1));
        }
        noteSettings.Items.Add(noteSize);
        noteSettings.Items.Add(new Separator());
        noteSettings.Items.Add(Item("Usar como padrão para novas notas", note.UseAsDefaults));
        items.Add(noteSettings);
        items.Add(new Separator());

        items.Add(Item("Nova nota", () => App.Instance.NewNote(), "Ctrl+N"));
        items.Add(Item("Excluir nota", () => Later(note, note.RequestDelete)));
    }

    static MenuItem Item(object header, Action onClick, string? gesture = null, bool isChecked = false, object? icon = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsChecked = isChecked, Icon = icon };
        item.Click += (_, _) => onClick();
        return item;
    }

    static MenuItem Sub(string header) => new() { Header = header };

    static TextBlock FontHeader(string family) => new() { Text = family, FontFamily = new FontFamily(family) };

    static Border Swatch(Color c) => new()
    {
        Width = 14,
        Height = 14,
        CornerRadius = new CornerRadius(3),
        Background = new SolidColorBrush(c),
        BorderBrush = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)),
        BorderThickness = new Thickness(1),
    };

    /// <summary>Abre diálogos depois que o menu fechar.</summary>
    static void Later(Window window, Action action) => window.Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
}

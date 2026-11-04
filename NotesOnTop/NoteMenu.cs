using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotesOnTop;

/// <summary>
/// Menu do botão direito, montado a cada abertura conforme o contexto:
/// com texto selecionado mostra formatação (barra + cores); sem seleção, ações de inserir e da nota.
/// Configurações da folha (cor, fonte, tamanho) ficam no painel da engrenagem.
/// </summary>
static class NoteMenu
{
    static readonly (string Name, string Hex)[] TextColors =
    {
        ("Preto", "#202020"), ("Cinza", "#757575"), ("Branco", "#FFFFFF"), ("Vermelho", "#D32F2F"),
        ("Laranja", "#EF6C00"), ("Verde", "#2E7D32"), ("Azul", "#1565C0"), ("Roxo", "#6A1B9A"), ("Rosa", "#C2185B"),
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

    static FontFamily IconFont => (FontFamily)Application.Current.FindResource("IconFont");

    public static void Populate(ContextMenu menu, NoteWindow note)
    {
        var ed = note.Ed;
        bool hasSelection = !note.Editor.Selection.IsEmpty;
        var items = menu.Items;
        items.Clear();

        if (ed.SelectedImage is { } image)
        {
            AddImageItems(items, note, image);
            return;
        }

        if (ed.LinkAtCaret is { } link)
        {
            items.Add(Item("Abrir link", () => ed.OpenLink(link), "", "Ctrl+clique"));
            items.Add(Item("Copiar endereço", () => ed.CopyLink(link), ""));
            items.Add(Item("Editar link…", () => Later(note, () => AskLink(note, NoteEditor.AddressOf(link))), ""));
            items.Add(Item("Remover link", () => ed.RemoveLink(link), ""));
            items.Add(new Separator());
        }

        items.Add(Panel(Toolbar(ed)));

        if (hasSelection)
        {
            items.Add(Panel(SwatchRow(menu, "Cor do texto", TextColors, ed.SetForeground,
                ("", "Cor padrão da nota", ed.ResetForeground),
                () => Later(note, () => { if (ColorPicker.TryPick(note, Colors.Black, out var c)) ed.SetForeground(c); }))));
            items.Add(Panel(SwatchRow(menu, "Marca-texto  (Ctrl+Shift+H)", HighlightColors, ed.SetHighlight,
                ("", "Remover marca-texto", ed.ClearHighlight),
                () => Later(note, () => { if (ColorPicker.TryPick(note, NoteEditor.DefaultHighlight, out var c)) ed.SetHighlight(c); }))));
        }
        items.Add(new Separator());

        items.Add(FontMenu(ed));
        items.Add(SizeMenu(ed));
        if (hasSelection) items.Add(Item("Limpar formatação", ed.ClearFormatting, ""));
        items.Add(new Separator());

        if (hasSelection && ed.LinkAtCaret == null && ed.CanInsertLink)
        {
            items.Add(Item("Inserir link…", () => Later(note, () => AskLink(note, "")), "", "Ctrl+K"));
            items.Add(new Separator());
        }

        if (hasSelection)
        {
            var lists = Sub("Transformar em lista", "");
            AddListItems(lists.Items, ed);
            items.Add(lists);
            items.Add(new Separator());
            items.Add(Item("Recortar", ed.Cut, "", "Ctrl+X"));
            items.Add(Item("Copiar", ed.Copy, "", "Ctrl+C"));
            items.Add(Item("Colar", ed.Paste, "", "Ctrl+V"));
        }
        else
        {
            AddListItems(items, ed);
            items.Add(new Separator());
            items.Add(Item("Colar", ed.Paste, "", "Ctrl+V"));
            items.Add(Item("Colar sem formatação", ed.PastePlain, null, "Ctrl+Shift+V"));
            items.Add(Item("Inserir imagem…", () => Later(note, () => ed.InsertImageFromFile(note)), ""));
            items.Add(Item("Selecionar tudo", ed.SelectAll, "", "Ctrl+A"));
            items.Add(new Separator());
            items.Add(Item("Nova nota", () => App.Instance.NewNote(), "", "Ctrl+N"));
        }
        items.Add(Item("Configurações da nota…", () => Later(note, note.OpenSettings), ""));
        if (!hasSelection)
        {
            items.Add(Item(note.IsCollapsed ? "Expandir nota" : "Recolher nota", () => note.SetCollapsed(!note.IsCollapsed),
                note.IsCollapsed ? "" : "", "duplo clique na faixa"));
            items.Add(Item("Fechar nota", () => Later(note, note.CloseNote), "", "Ctrl+W"));
        }
    }

    /// <summary>Menu quando uma imagem está selecionada.</summary>
    static void AddImageItems(ItemCollection items, NoteWindow note, NoteImage image)
    {
        var ed = note.Ed;
        bool inline = App.Instance.Settings.ImageEditMode == ImageEditModes.Inline;
        items.Add(Item("Editar / desenhar…", () => Later(note, () => ed.EditImage(image)), "", "duplo clique"));
        items.Add(inline
            ? Item("Editar em janela (recortar, girar)", () => Later(note, () => ed.EditImageInWindow(image)), "")
            : Item("Editar direto na nota", () => Later(note, () => ed.EditImageInline(image)), ""));
        items.Add(Item("Abrir no visualizador", () => ed.OpenImage(image), ""));
        items.Add(Item("Copiar imagem", () => ed.CopyImage(image), ""));
        items.Add(Item("Salvar imagem como…", () => Later(note, () => ed.SaveImageAs(image, note)), ""));
        var size = Sub("Tamanho", "");
        size.Items.Add(Item("Pequena", () => ed.SetImageWidth(image, 120), isChecked: image.DisplayWidth == 120));
        size.Items.Add(Item("Média", () => ed.SetImageWidth(image, 200), isChecked: image.DisplayWidth == 200));
        size.Items.Add(Item("Largura da nota", () => ed.SetImageWidth(image, 0), isChecked: image.DisplayWidth == 0));
        size.Items.Add(Item("Tamanho original", () => ed.SetImageWidth(image, -1), isChecked: image.DisplayWidth > 0 && image.DisplayWidth == image.PixelWidth));
        items.Add(size);
        items.Add(new Separator());
        items.Add(Item("Excluir imagem", () => ed.DeleteImage(image), "", "Delete"));
    }

    /// <summary>Pede o endereço e cria/edita o link.</summary>
    public static void AskLink(NoteWindow note, string current)
    {
        var address = InputDialog.Ask(note, "Link", "Endereço (site ou e-mail):", current);
        if (string.IsNullOrWhiteSpace(address)) return;
        if (!note.Ed.SetLink(address))
            MessageBox.Show(note, "Endereço inválido.", "Notes on Top", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    static void AddListItems(ItemCollection items, NoteEditor ed)
    {
        items.Add(Item("Checklist", ed.ToggleChecklist, "", "[ ] + texto", ed.SelectionIsChecklist));
        items.Add(Item("Lista numerada", ed.ToggleNumbering, "1.", "1. + espaço", ed.InNumberedList));
        items.Add(Item("Lista com marcadores", ed.ToggleBullets, "", "- + espaço", ed.InBulletList));
    }

    /// <summary>Barra compacta: negrito, itálico, sublinhado, tachado e tamanho. Mantém o menu aberto.</summary>
    static FrameworkElement Toolbar(NoteEditor ed)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        var toggles = new List<(ToggleButton Button, Func<bool> State)>();
        var sizeLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 26, TextAlignment = TextAlignment.Center, FontSize = 12 };

        void Refresh()
        {
            foreach (var (button, state) in toggles) button.IsChecked = state();
            sizeLabel.Text = $"{ed.CurrentFontSize:0.#}";
        }

        void AddToggle(TextBlock content, string tip, Action action, Func<bool> state)
        {
            var button = new ToggleButton
            {
                Style = (Style)Application.Current.FindResource("ToolToggle"),
                Content = content,
                ToolTip = tip,
            };
            button.Click += (_, _) => { action(); Refresh(); };
            toggles.Add((button, state));
            bar.Children.Add(button);
        }

        Button SizeButton(string glyph, string tip, int direction)
        {
            var button = new Button
            {
                Style = (Style)Application.Current.FindResource("ToolButton"),
                Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 14 },
                ToolTip = tip,
            };
            button.Click += (_, _) => { ed.ChangeFontSize(direction); Refresh(); };
            return button;
        }

        AddToggle(Letter("N", t => t.FontWeight = FontWeights.Bold), "Negrito (Ctrl+B)", ed.ToggleBold, () => ed.IsBold);
        AddToggle(Letter("I", t => t.FontStyle = FontStyles.Italic), "Itálico (Ctrl+I)", ed.ToggleItalic, () => ed.IsItalic);
        AddToggle(Letter("S", t => t.TextDecorations = TextDecorations.Underline), "Sublinhado (Ctrl+U)",
            () => ed.ToggleDecoration(TextDecorationLocation.Underline), () => ed.HasDecoration(TextDecorationLocation.Underline));
        AddToggle(Letter("ab", t => t.TextDecorations = TextDecorations.Strikethrough), "Tachado (Ctrl+Shift+X)",
            () => ed.ToggleDecoration(TextDecorationLocation.Strikethrough), () => ed.HasDecoration(TextDecorationLocation.Strikethrough));

        bar.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 6, 6, 6), Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)) });
        bar.Children.Add(SizeButton("", "Diminuir fonte (Ctrl+Shift+<)", -1));
        bar.Children.Add(sizeLabel);
        bar.Children.Add(SizeButton("", "Aumentar fonte (Ctrl+Shift+>)", +1));

        Refresh();
        return bar;
    }

    static TextBlock Letter(string text, Action<TextBlock> style)
    {
        var t = new TextBlock { Text = text, FontSize = 14, FontFamily = new FontFamily("Segoe UI") };
        style(t);
        return t;
    }

    /// <summary>Rótulo + amostras de cor clicáveis; escolher uma cor fecha o menu.</summary>
    static FrameworkElement SwatchRow(ContextMenu menu, string label, (string Name, string Hex)[] colors, Action<Color> apply,
        (string Glyph, string Tip, Action Action) reset, Action custom)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Opacity = 0.7, Margin = new Thickness(4, 0, 0, 4) });
        var row = new WrapPanel { MaxWidth = 300 };

        Button Swatch(Brush fill, string tip, Action click, string? glyph = null)
        {
            var b = new Button
            {
                Style = (Style)Application.Current.FindResource("SwatchButton"),
                Background = fill,
                ToolTip = tip,
                Content = glyph == null ? null : new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 10 },
            };
            b.Click += (_, _) => { menu.IsOpen = false; click(); };
            return b;
        }

        foreach (var (name, hex) in colors)
        {
            var c = ColorUtil.Parse(hex);
            row.Children.Add(Swatch(new SolidColorBrush(c), name, () => apply(c)));
        }
        row.Children.Add(Swatch(Brushes.Transparent, reset.Tip, reset.Action, reset.Glyph));
        row.Children.Add(Swatch(Brushes.Transparent, "Personalizada…", custom, ""));
        panel.Children.Add(row);
        return panel;
    }

    static MenuItem FontMenu(NoteEditor ed)
    {
        var font = Sub("Fonte", "");
        var current = ed.CurrentFontFamily;
        foreach (var family in Fonts)
        {
            var f = family;
            font.Items.Add(Item(new TextBlock { Text = f, FontFamily = new FontFamily(f) }, () => ed.SetFontFamily(f),
                isChecked: f == current));
        }
        return font;
    }

    static MenuItem SizeMenu(NoteEditor ed)
    {
        var size = Sub("Tamanho", "");
        var current = ed.CurrentFontSize;
        foreach (var value in NoteEditor.Sizes)
        {
            var v = value;
            size.Items.Add(Item(v.ToString(), () => ed.SetFontSize(v), isChecked: Math.Abs(current - v) < 0.1));
        }
        return size;
    }

    static MenuItem Panel(FrameworkElement content) =>
        new() { Header = content, Style = (Style)Application.Current.FindResource("PanelMenuItem") };

    static MenuItem Item(object header, Action onClick, string? icon = null, string? gesture = null, bool isChecked = false)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsChecked = isChecked, Icon = Icon(icon) };
        item.Click += (_, _) => onClick();
        return item;
    }

    static MenuItem Sub(string header, string? icon = null) => new() { Header = header, Icon = Icon(icon) };

    /// <summary>Glifo da fonte de ícones; texto curto comum (ex.: "1.") é desenhado com a fonte normal.</summary>
    static TextBlock? Icon(string? glyph) => glyph switch
    {
        null => null,
        { Length: 1 } when glyph[0] >= '' => new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 14 },
        _ => new TextBlock { Text = glyph, FontSize = 12, FontWeight = FontWeights.SemiBold },
    };

    static void Later(Window window, Action action) => window.Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
}

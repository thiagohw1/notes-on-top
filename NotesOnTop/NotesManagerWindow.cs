using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotesOnTop;

/// <summary>
/// "Todas as notas": busca no texto de todas as notas (abertas e fechadas), ações rápidas
/// (abrir, fechar, fixar, excluir) e a lixeira (restaurar ou excluir de vez).
/// Clicar numa nota a traz para a frente e fecha esta janela.
/// </summary>
sealed class NotesManagerWindow : Window
{
    sealed record Entry(NoteData Data, NoteWindow? Window, string Text)
    {
        public bool Closed => Window == null;
    }

    readonly TextBox _search = new() { FontSize = 15, Padding = new Thickness(8, 6, 8, 6) };
    readonly TextBlock _placeholder = new() { Text = "Buscar nas notas…", Opacity = 0.5, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, FontSize = 15 };
    readonly ToggleButton _notesTab, _trashTab;
    readonly StackPanel _list = new();
    readonly ScrollViewer _scroll;
    readonly Button _emptyTrash;
    readonly TextBlock _status = new() { Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly Brush _card, _cardBorder, _hover, _highlight;
    bool _showingTrash;

    public NotesManagerWindow()
    {
        Title = "Todas as notas — Notes on Top";
        Width = 560;
        Height = 640;
        MinWidth = 380;
        MinHeight = 320;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = SystemFonts.MessageFontFamily;
        FontSize = 13;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico")); } catch { }

        bool dark = Native.IsSystemDark();
        Native.FollowSystemTitleBar(this);
        Background = Brush(dark ? "#202020" : "#F3F3F3");
        Foreground = Brush(dark ? "#F2F2F2" : "#1B1B1B");
        _card = Brush(dark ? "#2C2C2C" : "#FFFFFF");
        _cardBorder = Brush(dark ? "#3A3A3A" : "#E3E3E3");
        _hover = Brush(dark ? "#353535" : "#F7F7F7");
        _highlight = Brush("#FFE57F");

        // busca
        var searchBox = new Grid { Margin = new Thickness(16, 14, 16, 8) };
        searchBox.Children.Add(_search);
        searchBox.Children.Add(_placeholder);
        _search.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _debounce.Stop();
            _debounce.Start();
        };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };

        // abas
        _notesTab = Tab("Notas", false);
        _trashTab = Tab("Lixeira", true);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 16, 8) };
        tabs.Children.Add(_notesTab);
        tabs.Children.Add(_trashTab);

        // lista
        _scroll = new ScrollViewer { Content = _list, Padding = new Thickness(16, 0, 16, 8), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        // rodapé
        _emptyTrash = new Button { Content = "Esvaziar lixeira", Visibility = Visibility.Collapsed };
        _emptyTrash.Click += (_, _) => EmptyTrash();
        var footer = new DockPanel { Margin = new Thickness(16, 6, 16, 12) };
        DockPanel.SetDock(_emptyTrash, Dock.Right);
        footer.Children.Add(_emptyTrash);
        footer.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(searchBox, Dock.Top);
        DockPanel.SetDock(tabs, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(searchBox);
        root.Children.Add(tabs);
        root.Children.Add(footer);
        root.Children.Add(_scroll);
        Content = root;

        PreviewKeyDown += OnKey;
        Activated += (_, _) => Refresh();
    }

    public void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    static SolidColorBrush Brush(string hex) => new(ColorUtil.Parse(hex));

    ToggleButton Tab(string label, bool trash)
    {
        var tab = new ToggleButton
        {
            Style = (Style)FindResource("ToolToggle"),
            Width = double.NaN,
            Height = 30,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(2, 0, 2, 0),
            Content = new TextBlock { Text = label, Margin = new Thickness(10, 0, 10, 0) },
        };
        tab.Click += (_, _) => { _showingTrash = trash; Refresh(); };
        return tab;
    }

    // ---------- lista ----------

    public void Refresh()
    {
        var app = App.Instance;
        var entries = app.OpenNotes.Select(n => new Entry(n.Data, n, n.PlainText))
            .Concat(app.ClosedNotes.Select(d => new Entry(d, null, NoteText.FromXaml(d.Content))))
            .ToList();
        var trash = Storage.LoadTrash();

        ((TextBlock)_notesTab.Content).Text = $"Notas ({entries.Count})";
        ((TextBlock)_trashTab.Content).Text = $"Lixeira ({trash.Count})";
        _notesTab.IsChecked = !_showingTrash;
        _trashTab.IsChecked = _showingTrash;
        _emptyTrash.Visibility = _showingTrash && trash.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var query = _search.Text.Trim();
        _list.Children.Clear();
        int shown = 0;
        if (_showingTrash)
        {
            foreach (var item in trash)
            {
                var text = NoteText.FromXaml(item.Note.Content);
                if (query.Length > 0 && NoteText.Find(text, query) < 0) continue;
                _list.Children.Add(TrashRow(item, text, query));
                shown++;
            }
            _status.Text = trash.Count == 0 ? "A lixeira está vazia." : $"{shown} de {trash.Count} na lixeira";
        }
        else
        {
            foreach (var entry in entries.OrderBy(e => e.Closed).ThenByDescending(e => e.Data.Modified))
            {
                if (query.Length > 0 && NoteText.Find(entry.Text, query) < 0) continue;
                _list.Children.Add(NoteRow(entry, query));
                shown++;
            }
            _status.Text = query.Length == 0
                ? $"{entries.Count(e => !e.Closed)} abertas, {entries.Count(e => e.Closed)} fechadas"
                : $"{shown} nota(s) com \"{query}\"";
        }
        if (shown == 0 && query.Length > 0)
            _list.Children.Add(new TextBlock { Text = "Nada encontrado.", Opacity = 0.6, Margin = new Thickness(4, 12, 0, 0) });
    }

    Border NoteRow(Entry entry, string query)
    {
        var data = entry.Data;
        var meta = new List<string> { $"Modificada {data.Modified:dd/MM HH:mm}" };
        if (entry.Closed) meta.Add("fechada");
        if (entry.Window?.Topmost ?? data.Topmost) meta.Add("fixada");
        if (entry.Window?.IsCollapsed ?? data.Collapsed) meta.Add("recolhida");
        int images = NoteText.ImageCount(entry.Window != null ? entry.Window.Data.Content : data.Content);
        if (images > 0) meta.Add(images == 1 ? "1 imagem" : $"{images} imagens");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (entry.Window is { } window)
        {
            buttons.Children.Add(IconButton(window.Topmost ? "" : "", window.Topmost ? "Desafixar" : "Fixar (sempre visível)",
                () => { window.ToggleTopmost(); Refresh(); }));
            buttons.Children.Add(IconButton("", "Fechar nota", () => { App.Instance.CloseNote(window); Refresh(); }));
            buttons.Children.Add(IconButton("", "Excluir (vai para a lixeira)", () =>
            {
                if (Confirm("Excluir esta nota? Ela vai para a lixeira.")) { App.Instance.DeleteNote(window); Refresh(); }
            }));
        }
        else
        {
            buttons.Children.Add(IconButton("", "Reabrir", () => { App.Instance.Reopen(data); Refresh(); }));
            buttons.Children.Add(IconButton("", "Excluir (vai para a lixeira)", () =>
            {
                if (Confirm("Excluir esta nota? Ela vai para a lixeira.")) { App.Instance.DeleteClosed(data); Refresh(); }
            }));
        }

        var row = Row(Themes.Resolve(data).Background, NoteText.Title(entry.Text), entry.Text, query, string.Join(" · ", meta), buttons);
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            App.Instance.ShowNote(data);
            if (App.Instance.OpenNotes.FirstOrDefault(n => n.Data == data) is { } opened) opened.SetCollapsed(false);
            Close();
        };
        return row;
    }

    Border TrashRow(Storage.TrashItem item, string text, string query)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(IconButton("", "Restaurar", () =>
        {
            try { App.Instance.RestoreFromTrash(item); }
            catch (Exception ex) { Log.Error($"Falha ao restaurar {item.File}", ex); }
            Refresh();
        }));
        buttons.Children.Add(IconButton("", "Excluir de vez", () =>
        {
            if (!Confirm("Excluir de vez? Não será possível recuperar.")) return;
            try { Storage.Purge(item); } catch (Exception ex) { Log.Error($"Falha ao excluir {item.File}", ex); }
            Refresh();
        }));
        var meta = $"Excluída em {item.DeletedAt:dd/MM/yyyy HH:mm}";
        int images = NoteText.ImageCount(item.Note.Content);
        if (images > 0) meta += images == 1 ? " · 1 imagem" : $" · {images} imagens";
        return Row(Themes.Resolve(item.Note).Background, NoteText.Title(text), text, query, meta, buttons);
    }

    /// <summary>Cartão: faixa com a cor da nota, título, trecho (com a busca destacada), detalhes e botões.</summary>
    Border Row(Color noteColor, string title, string text, string query, string meta, UIElement buttons)
    {
        var snippet = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.85, Margin = new Thickness(0, 2, 0, 2) };
        int index = query.Length > 0 ? NoteText.Find(text, query) : -1;
        if (index >= 0)
        {
            var (before, match, after) = NoteText.Snippet(text, query, index);
            snippet.Inlines.Add(new Run(before));
            snippet.Inlines.Add(new Run(match) { Background = _highlight, Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold });
            snippet.Inlines.Add(new Run(after));
        }
        else
        {
            snippet.Text = NoteText.Preview(text);
            if (snippet.Text.Length == 0) snippet.Visibility = Visibility.Collapsed;
        }

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        texts.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(snippet);
        texts.Children.Add(new TextBlock { Text = meta, FontSize = 11, Opacity = 0.6 });

        var strip = new Border
        {
            Width = 8,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(noteColor),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
            BorderThickness = new Thickness(1),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(strip);
        grid.Children.Add(texts);
        grid.Children.Add(buttons);

        var row = new Border
        {
            Background = _card,
            BorderBrush = _cardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 6),
            Child = grid,
            Cursor = Cursors.Hand,
        };
        row.MouseEnter += (_, _) => row.Background = _hover;
        row.MouseLeave += (_, _) => row.Background = _card;
        return row;
    }

    Button IconButton(string glyph, string tip, Action action)
    {
        var button = new Button
        {
            Style = (Style)FindResource("ToolButton"),
            Content = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14 },
            ToolTip = tip,
        };
        button.Click += (_, e) => { e.Handled = true; action(); };
        button.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return button;
    }

    bool Confirm(string question) =>
        MessageBox.Show(this, question, "Notes on Top", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    void EmptyTrash()
    {
        var trash = Storage.LoadTrash();
        if (trash.Count == 0 || !Confirm($"Excluir de vez as {trash.Count} nota(s) da lixeira? Não será possível recuperar.")) return;
        foreach (var item in trash)
            try { Storage.Purge(item); } catch (Exception ex) { Log.Error($"Falha ao excluir {item.File}", ex); }
        Refresh();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_search.Text.Length > 0) _search.Clear();
            else Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !_showingTrash && _list.Children.OfType<Border>().FirstOrDefault() is { } first)
        {
            // Enter abre o primeiro resultado
            first.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = MouseLeftButtonUpEvent });
            e.Handled = true;
        }
    }
}

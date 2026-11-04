using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NotesOnTop;

/// <summary>
/// Editor de desenho em janela própria (maior, com recortar e girar).
/// A lógica fica em <see cref="AnnotationSession"/>; aqui só a interface.
/// </summary>
sealed class ImageEditorWindow : Window
{
    readonly AnnotationSession _session;
    readonly Dictionary<AnnotationTool, ToggleButton> _toolButtons = new();
    readonly List<(Button Button, string Hex)> _swatches = new();
    readonly List<(ToggleButton Button, double Level)> _widthButtons = new();
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    readonly Button _undoButton, _redoButton, _deleteButton;
    bool _saved;

    public ImageEditorWindow(string source, Window owner) : this(new AnnotationSession(source), owner) { }

    /// <summary>Continua uma edição já começada (ex.: vinda da edição direto na nota).</summary>
    public ImageEditorWindow(AnnotationSession session, Window owner)
    {
        _session = session;
        _session.AllowCropAndRotate = true;
        _session.AskText = initial => InputDialog.Ask(this, "Texto", "Texto a escrever na imagem:", initial);
        var image = _session.Base;

        Title = "Editar imagem — Notes on Top";
        Owner = owner;
        Topmost = owner.Topmost;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = SystemFonts.MessageFontFamily;
        FontSize = 13;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(area.Width * 0.9, Math.Max(1060, image.PixelWidth + 80));
        Height = Math.Min(area.Height * 0.9, Math.Max(540, image.PixelHeight + 190));
        MinWidth = 640;
        MinHeight = 420;

        bool dark = Native.IsSystemDark();
        Background = new SolidColorBrush(dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xF7, 0xF7, 0xF7));
        Foreground = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x1B, 0x1B, 0x1B));

        // ---- barra de ferramentas ----
        var toolbar = new WrapPanel { Margin = new Thickness(8, 6, 8, 6) };
        foreach (var t in AnnotationSession.Tools)
        {
            var button = new ToggleButton
            {
                Style = (Style)FindResource("EditorTool"),
                Content = IconLabel(t.Icon, t.Label),
                ToolTip = $"{t.Label} ({t.Key})",
            };
            var tool = t.Tool;
            button.Click += (_, _) => _session.SetTool(tool);
            _toolButtons[tool] = button;
            toolbar.Children.Add(button);
        }
        toolbar.Children.Add(Divider());

        var colors = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Width = 3 * 28 };
        foreach (var (hex, name) in AnnotationSession.Palette)
        {
            var swatch = Swatch(this, hex, name, 28, 25);
            var h = hex;
            swatch.Click += (_, _) => _session.SetColor(h);
            _swatches.Add((swatch, hex));
            colors.Children.Add(swatch);
        }
        toolbar.Children.Add(colors);
        toolbar.Children.Add(Divider());

        foreach (var (level, name) in AnnotationSession.Widths)
        {
            var line = new Rectangle { Width = 26, Height = level + 1, RadiusX = 1, RadiusY = 1, Fill = Foreground };
            var button = new ToggleButton
            {
                Style = (Style)FindResource("EditorTool"),
                MinWidth = 46,
                Content = IconLabel(line, name),
                ToolTip = $"Espessura {name.ToLowerInvariant()}",
            };
            var l = level;
            button.Click += (_, _) => _session.SetWidth(l);
            _widthButtons.Add((button, level));
            toolbar.Children.Add(button);
        }
        toolbar.Children.Add(Divider());

        toolbar.Children.Add(ActionButton("⟳", "Girar", "Girar 90° (Ctrl+R)", _session.Rotate));
        _undoButton = ActionButton("↶", "Desfazer", "Desfazer (Ctrl+Z)", _session.Undo);
        _redoButton = ActionButton("↷", "Refazer", "Refazer (Ctrl+Y)", _session.Redo);
        _deleteButton = ActionButton("✕", "Apagar", "Apagar desenho selecionado (Delete)", _session.DeleteSelected);
        toolbar.Children.Add(_undoButton);
        toolbar.Children.Add(_redoButton);
        toolbar.Children.Add(_deleteButton);

        // ---- área da imagem ----
        var viewbox = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = _session.Canvas, Margin = new Thickness(16) };
        RenderOptions.SetBitmapScalingMode(viewbox, BitmapScalingMode.HighQuality);
        var stage = new Border { Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24)), Child = viewbox };

        // ---- rodapé ----
        var save = new Button { Content = "Salvar", MinWidth = 100, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Salvar (Ctrl+S)" };
        save.Click += (_, _) => SaveAndClose();
        var cancel = new Button { Content = "Cancelar", MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();
        var footer = new DockPanel { Margin = new Thickness(12, 8, 12, 10), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(toolbar);
        root.Children.Add(footer);
        root.Children.Add(stage);
        Content = root;

        PreviewKeyDown += OnKeyDown;
        Closing += OnClosing;
        _session.Changed += Refresh;
        Closed += (_, _) => _session.Changed -= Refresh;
        Refresh();
    }

    public bool Saved => _saved;

    // ---------- interface ----------

    void Refresh()
    {
        foreach (var (tool, button) in _toolButtons) button.IsChecked = tool == _session.Tool;
        foreach (var (button, hex) in _swatches) button.Content = hex == _session.Color ? "" : null;
        foreach (var (button, level) in _widthButtons) button.IsChecked = level == _session.WidthLevel;
        _undoButton.IsEnabled = _session.CanUndo;
        _redoButton.IsEnabled = _session.CanRedo;
        _deleteButton.IsEnabled = _session.HasSelection;
        _status.Text = _session.Hint;
    }

    static StackPanel IconLabel(object icon, string label)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(icon is UIElement element
            ? new Border { Height = 22, Child = element, HorizontalAlignment = HorizontalAlignment.Center }
            : new TextBlock
            {
                Text = (string)icon,
                FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI"),
                FontSize = 18,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        panel.Children.Add(new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
        return panel;
    }

    /// <summary>Amostra de cor; a marca de "escolhida" usa contraste com a cor.</summary>
    public static Button Swatch(FrameworkElement resources, string hex, string name, double width, double height)
    {
        var color = ColorUtil.Parse(hex);
        return new Button
        {
            Style = (Style)resources.FindResource("SwatchButton"),
            Width = width,
            Height = height,
            Background = new SolidColorBrush(color),
            Foreground = new SolidColorBrush(ColorUtil.IsDark(color) ? Colors.White : Colors.Black),
            ToolTip = name,
            FontFamily = (FontFamily)resources.FindResource("IconFont"),
            FontSize = 10,
        };
    }

    Button ActionButton(string icon, string label, string tip, Action action)
    {
        var button = new Button { Style = (Style)FindResource("EditorButton"), Content = IconLabel(icon, label), ToolTip = tip };
        button.Click += (_, _) => action();
        return button;
    }

    static Border Divider() => new()
    {
        Width = 1,
        Margin = new Thickness(5, 8, 5, 8),
        Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
    };

    // ---------- teclado e fechar ----------

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) { SaveAndClose(); e.Handled = true; return; }
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!_session.CancelDrag() && !_session.ClearSelection()) Close();
            e.Handled = true;
            return;
        }
        if (_session.HandleKey(e)) e.Handled = true;
    }

    void SaveAndClose()
    {
        try
        {
            _session.Save();
            _saved = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao salvar a imagem editada {_session.Source}", ex);
            MessageBox.Show(this, "Não foi possível salvar a imagem. Feche o visualizador de imagens, se estiver aberto, e tente de novo.",
                "Notes on Top", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_saved || !_session.Dirty) return;
        var answer = MessageBox.Show(this, "Salvar as alterações na imagem?", "Notes on Top",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (answer == MessageBoxResult.Yes)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(SaveAndClose);
        }
    }
}

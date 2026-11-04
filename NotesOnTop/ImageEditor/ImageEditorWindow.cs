using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace NotesOnTop;

/// <summary>
/// Editor de desenho sobre a imagem: seta, retângulo, elipse, marca-texto, caneta, texto,
/// números, ocultar (pixelar), recortar e girar. Desfazer/refazer ilimitado na sessão.
/// Salvar grava os desenhos separados do original (dá para reabrir e mudar depois).
/// </summary>
sealed class ImageEditorWindow : Window
{
    enum Tool { Select, Arrow, Rect, Ellipse, Highlight, Pen, Text, Number, Pixelate, Crop }

    static readonly (Tool Tool, string Icon, string Label, Key Key, string Hint)[] Tools =
    {
        (Tool.Select, "↖", "Selecionar", Key.V, "Clique num desenho para selecionar; arraste para mover; Delete apaga; duplo clique edita o texto"),
        (Tool.Arrow, "↗", "Seta", Key.A, "Arraste para desenhar a seta (Shift: ângulos de 45°)"),
        (Tool.Rect, "▭", "Retângulo", Key.R, "Arraste para contornar uma área (Shift: quadrado)"),
        (Tool.Ellipse, "◯", "Círculo", Key.E, "Arraste para circular uma área (Shift: círculo perfeito)"),
        (Tool.Highlight, "▬", "Marca-texto", Key.H, "Arraste sobre o texto da imagem para destacar"),
        (Tool.Pen, "✎", "Caneta", Key.P, "Desenhe à mão livre"),
        (Tool.Text, "T", "Texto", Key.T, "Clique onde o texto deve ficar"),
        (Tool.Number, "①", "Número", Key.N, "Clique para numerar passos (1, 2, 3…)"),
        (Tool.Pixelate, "▦", "Ocultar", Key.B, "Arraste sobre senhas, documentos ou dados para pixelar"),
        (Tool.Crop, "⛶", "Recortar", Key.C, "Arraste a área que deve ficar; o resto é cortado"),
    };

    static readonly (string Hex, string Name)[] Palette =
    {
        ("#E53935", "Vermelho"), ("#FDD835", "Amarelo"), ("#43A047", "Verde"),
        ("#1E88E5", "Azul"), ("#212121", "Preto"), ("#FFFFFF", "Branco"),
    };

    static readonly (double Level, string Name)[] Widths = { (2, "Fina"), (4, "Média"), (8, "Grossa") };

    readonly string _source;
    readonly AnnotationCanvas _canvas = new();
    readonly Dictionary<Tool, ToggleButton> _toolButtons = new();
    readonly List<(Button Button, string Hex)> _swatches = new();
    readonly List<(ToggleButton Button, double Level)> _widthButtons = new();
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    readonly Stack<(BitmapSource Base, List<Annotation> Items, bool BaseChanged)> _undo = new(), _redo = new();
    readonly Button _undoButton, _redoButton;

    BitmapSource _base;
    List<Annotation> _items;
    bool _baseChanged, _dirty, _saved;
    Tool _tool = Tool.Arrow;
    string _color = Palette[0].Hex;
    double _widthLevel = 4;

    // arraste em andamento
    bool _dragging, _movedSelection;
    Point _dragStart, _lastPoint;

    public ImageEditorWindow(string source, Window owner)
    {
        _source = source;
        _base = ImageStore.LoadOriginal(source);
        _items = ImageStore.LoadAnnotations(source);

        Title = "Editar imagem — Notes on Top";
        Owner = owner;
        Topmost = owner.Topmost;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = SystemFonts.MessageFontFamily;
        FontSize = 13;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(area.Width * 0.9, Math.Max(1060, _base.PixelWidth + 80));
        Height = Math.Min(area.Height * 0.9, Math.Max(540, _base.PixelHeight + 190));
        MinWidth = 640;
        MinHeight = 420;

        bool dark = Native.IsSystemDark();
        var barBrush = new SolidColorBrush(dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xF7, 0xF7, 0xF7));
        Background = barBrush;
        Foreground = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x1B, 0x1B, 0x1B));

        // ---- barra de ferramentas ----
        var toolbar = new WrapPanel { Margin = new Thickness(8, 6, 8, 6) };
        foreach (var t in Tools)
        {
            var button = new ToggleButton
            {
                Style = (Style)FindResource("EditorTool"),
                Content = IconLabel(t.Icon, t.Label),
                ToolTip = $"{t.Label} ({t.Key})",
            };
            var tool = t.Tool;
            button.Click += (_, _) => SetTool(tool);
            _toolButtons[tool] = button;
            toolbar.Children.Add(button);
        }
        toolbar.Children.Add(Divider());

        var colors = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Width = 3 * 28 };
        foreach (var (hex, name) in Palette)
        {
            var swatch = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Width = 28,
                Height = 25,
                Background = new SolidColorBrush(ColorUtil.Parse(hex)),
                ToolTip = name,
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 10,
            };
            var h = hex;
            swatch.Click += (_, _) => SetColor(h);
            _swatches.Add((swatch, hex));
            colors.Children.Add(swatch);
        }
        toolbar.Children.Add(colors);
        toolbar.Children.Add(Divider());

        foreach (var (level, name) in Widths)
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
            button.Click += (_, _) => SetWidth(l);
            _widthButtons.Add((button, level));
            toolbar.Children.Add(button);
        }
        toolbar.Children.Add(Divider());

        var rotate = ActionButton("⟳", "Girar", "Girar 90° (Ctrl+R)", Rotate);
        _undoButton = ActionButton("↶", "Desfazer", "Desfazer (Ctrl+Z)", Undo);
        _redoButton = ActionButton("↷", "Refazer", "Refazer (Ctrl+Y)", Redo);
        var delete = ActionButton("✕", "Apagar", "Apagar desenho selecionado (Delete)", DeleteSelected);
        toolbar.Children.Add(rotate);
        toolbar.Children.Add(_undoButton);
        toolbar.Children.Add(_redoButton);
        toolbar.Children.Add(delete);

        // ---- área da imagem ----
        _canvas.Image = _base;
        _canvas.Items = _items;
        _canvas.MouseLeftButtonDown += OnCanvasDown;
        _canvas.MouseMove += OnCanvasMove;
        _canvas.MouseLeftButtonUp += OnCanvasUp;
        var viewbox = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = _canvas, Margin = new Thickness(16) };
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
        SetTool(Tool.Arrow);
        SetColor(_color);
        SetWidth(_widthLevel);
        UpdateUndoButtons();
    }

    public bool Saved => _saved;

    // ---------- interface ----------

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

    void SetTool(Tool tool)
    {
        _tool = tool;
        foreach (var (t, button) in _toolButtons) button.IsChecked = t == tool;
        if (tool != Tool.Select) Select(null);
        _canvas.Cursor = tool == Tool.Select ? Cursors.Arrow : Cursors.Cross;
        _status.Text = Tools.First(t => t.Tool == tool).Hint;
    }

    void SetColor(string hex)
    {
        _color = hex;
        foreach (var (button, h) in _swatches) button.Content = h == hex ? "" : null;
        foreach (var (button, h) in _swatches)
            button.Foreground = new SolidColorBrush(ColorUtil.IsDark(ColorUtil.Parse(h)) ? Colors.White : Colors.Black);
        ChangeSelected(a => a.Color = hex);
    }

    void SetWidth(double level)
    {
        _widthLevel = level;
        foreach (var (button, l) in _widthButtons) button.IsChecked = l == level;
        ChangeSelected(a =>
        {
            a.Width = StrokeWidth;
            if (a.Kind is AnnotationKind.Text or AnnotationKind.Number) a.FontSize = TextSize;
        });
    }

    /// <summary>Muda cor/espessura do desenho selecionado (com desfazer).</summary>
    void ChangeSelected(Action<Annotation> change)
    {
        if (_canvas.Selected is not { } selected) return;
        PushUndo();
        change(selected);
        Redraw();
    }

    /// <summary>Espessura proporcional ao tamanho da imagem (fica igual visualmente em prints e fotos).</summary>
    double Scale => Math.Max(1, Math.Max(_base.PixelWidth, _base.PixelHeight) / 800.0);
    double StrokeWidth => _widthLevel * Scale;
    double TextSize => (_widthLevel switch { 2 => 18, 4 => 26, _ => 38 }) * Scale;
    double Tolerance => 6 * Scale;

    void Redraw()
    {
        _canvas.Image = _base;
        _canvas.Items = _items;
        _canvas.InvalidateMeasure();
        _canvas.InvalidateVisual();
    }

    void Select(Annotation? annotation)
    {
        _canvas.Selected = annotation;
        _canvas.InvalidateVisual();
    }

    // ---------- desfazer ----------

    void PushUndo()
    {
        _undo.Push((_base, _items.Select(a => a.Clone()).ToList(), _baseChanged));
        _redo.Clear();
        _dirty = true;
        UpdateUndoButtons();
    }

    void Undo() => Restore(_undo, _redo);
    void Redo() => Restore(_redo, _undo);

    void Restore(Stack<(BitmapSource, List<Annotation>, bool)> from, Stack<(BitmapSource, List<Annotation>, bool)> to)
    {
        if (from.Count == 0) return;
        to.Push((_base, _items.Select(a => a.Clone()).ToList(), _baseChanged));
        (_base, _items, _baseChanged) = from.Pop();
        _dirty = true;
        Select(null);
        Redraw();
        UpdateUndoButtons();
    }

    void UpdateUndoButtons()
    {
        _undoButton.IsEnabled = _undo.Count > 0;
        _redoButton.IsEnabled = _redo.Count > 0;
    }

    // ---------- mouse ----------

    Point ClampToImage(Point p) =>
        new(Math.Clamp(p.X, 0, _base.PixelWidth), Math.Clamp(p.Y, 0, _base.PixelHeight));

    Annotation? AnnotationAt(Point p)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
            if (AnnotationRenderer.HitTest(_items[i], p, Tolerance)) return _items[i];
        return null;
    }

    void OnCanvasDown(object sender, MouseButtonEventArgs e)
    {
        var p = ClampToImage(e.GetPosition(_canvas));
        _canvas.Focus();

        if (_tool == Tool.Select)
        {
            var hit = AnnotationAt(p);
            Select(hit);
            if (hit != null && e.ClickCount == 2 && hit.Kind == AnnotationKind.Text) { EditText(hit); return; }
            if (hit == null) return;
            _dragging = true;
            _movedSelection = false;
            _lastPoint = p;
            _canvas.CaptureMouse();
            return;
        }

        if (_tool == Tool.Text)
        {
            var text = InputDialog.Ask(this, "Texto", "Texto a escrever na imagem:");
            if (string.IsNullOrWhiteSpace(text)) return;
            PushUndo();
            _items.Add(new Annotation { Kind = AnnotationKind.Text, X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Text = text, Color = _color, FontSize = TextSize, Width = 0 });
            Redraw();
            return;
        }

        if (_tool == Tool.Number)
        {
            PushUndo();
            int next = _items.Where(a => a.Kind == AnnotationKind.Number).Select(a => a.Number).DefaultIfEmpty(0).Max() + 1;
            _items.Add(new Annotation { Kind = AnnotationKind.Number, X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Number = next, Color = _color, FontSize = TextSize, Width = 0 });
            Redraw();
            return;
        }

        _dragging = true;
        _dragStart = p;
        _canvas.Preview = new Annotation
        {
            Kind = _tool switch
            {
                Tool.Arrow => AnnotationKind.Arrow,
                Tool.Rect => AnnotationKind.Rect,
                Tool.Ellipse => AnnotationKind.Ellipse,
                Tool.Highlight => AnnotationKind.Highlight,
                Tool.Pen => AnnotationKind.Pen,
                Tool.Pixelate => AnnotationKind.Pixelate,
                _ => AnnotationKind.Crop,
            },
            X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y,
            Color = _color,
            Width = _tool == Tool.Highlight ? 0 : StrokeWidth,
            Path = _tool == Tool.Pen ? new List<double> { p.X, p.Y } : null,
        };
        _canvas.CaptureMouse();
    }

    void OnCanvasMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = ClampToImage(e.GetPosition(_canvas));

        if (_tool == Tool.Select && _canvas.Selected is { } selected)
        {
            var delta = p - _lastPoint;
            if (delta.Length < 0.5) return;
            if (!_movedSelection) { PushUndo(); _movedSelection = true; selected = _canvas.Selected!; }
            selected.Map(pt => pt + delta);
            _lastPoint = p;
            _canvas.InvalidateVisual();
            return;
        }

        if (_canvas.Preview is not { } preview) return;
        if (preview.Kind == AnnotationKind.Pen)
        {
            var path = preview.Path!;
            if ((p - new Point(path[^2], path[^1])).Length >= 1.5 * Scale) { path.Add(p.X); path.Add(p.Y); }
        }
        else
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) p = Constrain(preview.Kind, _dragStart, p);
            preview.X2 = p.X;
            preview.Y2 = p.Y;
        }
        _canvas.InvalidateVisual();
    }

    /// <summary>Shift: seta em múltiplos de 45°, retângulo/círculo com lados iguais.</summary>
    static Point Constrain(string kind, Point start, Point p)
    {
        var v = p - start;
        if (kind == AnnotationKind.Arrow)
        {
            double angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
            return start + new Vector(Math.Cos(angle), Math.Sin(angle)) * v.Length;
        }
        double side = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
        return new Point(start.X + Math.Sign(v.X) * side, start.Y + Math.Sign(v.Y) * side);
    }

    void OnCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _canvas.ReleaseMouseCapture();

        if (_canvas.Preview is not { } preview) return;
        _canvas.Preview = null;
        bool tiny = preview.Kind == AnnotationKind.Pen
            ? preview.Path!.Count < 4
            : (preview.P2 - preview.P1).Length < 4 * Scale;
        if (tiny) { _canvas.InvalidateVisual(); return; }

        if (preview.Kind == AnnotationKind.Crop) { Crop(preview.Box); return; }
        PushUndo();
        _items.Add(preview);
        Redraw();
    }

    void EditText(Annotation annotation)
    {
        var text = InputDialog.Ask(this, "Texto", "Texto a escrever na imagem:", annotation.Text ?? "");
        if (text == null) return;
        PushUndo(); // a pilha guarda cópias; a anotação atual continua sendo a da lista
        if (string.IsNullOrWhiteSpace(text)) _items.Remove(annotation);
        else annotation.Text = text;
        Select(null);
        Redraw();
    }

    // ---------- operações ----------

    void DeleteSelected()
    {
        if (_canvas.Selected is not { } selected) return;
        PushUndo();
        _items.Remove(selected);
        Select(null);
        Redraw();
    }

    void Rotate()
    {
        PushUndo();
        double height = _base.PixelHeight;
        var rotated = new TransformedBitmap(_base, new RotateTransform(90));
        rotated.Freeze();
        _base = rotated;
        foreach (var a in _items) a.Map(p => new Point(height - p.Y, p.X));
        _baseChanged = true;
        Select(null);
        Redraw();
    }

    void Crop(Rect box)
    {
        var area = Rect.Intersect(box, new Rect(0, 0, _base.PixelWidth, _base.PixelHeight));
        if (area.IsEmpty || area.Width < 8 || area.Height < 8) { _canvas.InvalidateVisual(); return; }
        PushUndo();
        var rect = new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height);
        var cropped = new CroppedBitmap(_base, rect);
        cropped.Freeze();
        _base = cropped;
        foreach (var a in _items) a.Map(p => new Point(p.X - rect.X, p.Y - rect.Y));
        _baseChanged = true;
        SetTool(Tool.Select);
        Redraw();
    }

    // ---------- teclado e fechar ----------

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z: Undo(); e.Handled = true; return;
                case Key.Y: Redo(); e.Handled = true; return;
                case Key.S: SaveAndClose(); e.Handled = true; return;
                case Key.R: Rotate(); e.Handled = true; return;
            }
        }
        if (mods != ModifierKeys.None) return;
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; return; }
        if (e.Key == Key.Escape)
        {
            if (_dragging) { _dragging = false; _canvas.Preview = null; _canvas.ReleaseMouseCapture(); _canvas.InvalidateVisual(); }
            else if (_canvas.Selected != null) Select(null);
            else Close();
            e.Handled = true;
            return;
        }
        var tool = Tools.FirstOrDefault(t => t.Key == e.Key);
        if (tool.Label != null) { SetTool(tool.Tool); e.Handled = true; }
    }

    void SaveAndClose()
    {
        try
        {
            ImageStore.SaveEdit(_source, _base, _baseChanged, _items);
            _saved = true;
            _dirty = false;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao salvar a imagem editada {_source}", ex);
            MessageBox.Show(this, "Não foi possível salvar a imagem. Feche o visualizador de imagens, se estiver aberto, e tente de novo.",
                "Notes on Top", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_saved || !_dirty) return;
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

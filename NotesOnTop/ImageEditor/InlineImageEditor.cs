using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace NotesOnTop;

/// <summary>
/// Edição direto na nota: a imagem vira área de desenho no próprio lugar, com uma barra compacta.
/// Clicar fora da imagem ou Enter conclui (salva); Esc cancela. Recortar e girar ficam na janela
/// (botão "abrir em janela" continua a mesma edição lá).
/// </summary>
sealed class InlineImageEditor
{
    const double ButtonSize = 28;

    readonly NoteWindow _note;
    readonly NoteImage _image;
    readonly Grid _layer;
    readonly Action<bool> _done;
    readonly AnnotationSession _session;
    readonly Canvas _surface = new();
    readonly Viewbox _box;
    readonly Border _toolbar;
    readonly Dictionary<AnnotationTool, ToggleButton> _toolButtons = new();
    readonly List<(Button Button, string Hex)> _swatches = new();
    readonly Rectangle _widthSample = new() { Width = 16, RadiusX = 1, RadiusY = 1 };
    Button _undo = null!, _redo = null!;
    bool _finished;

    /// <param name="done">Chamado ao terminar, com true se a imagem foi salva.</param>
    public InlineImageEditor(NoteWindow note, NoteImage image, Grid layer, Action<bool> done)
    {
        _note = note;
        _image = image;
        _layer = layer;
        _done = done;
        _session = new AnnotationSession(image.Source)
        {
            AllowCropAndRotate = false,
            AskText = initial => InputDialog.Ask(note, "Texto", "Texto a escrever na imagem:", initial),
        };

        bool dark = Native.IsSystemDark();
        var foreground = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x1B, 0x1B, 0x1B));
        _widthSample.Fill = foreground;

        // área de desenho por cima da imagem, no mesmo tamanho
        var origin = image.TranslatePoint(new Point(0, 0), layer);
        _box = new Viewbox { Stretch = Stretch.Fill, Width = image.ActualWidth, Height = image.ActualHeight, Child = _session.Canvas };
        RenderOptions.SetBitmapScalingMode(_box, BitmapScalingMode.HighQuality);
        var frame = new Rectangle
        {
            Width = image.ActualWidth + 4,
            Height = image.ActualHeight + 4,
            Stroke = new SolidColorBrush(SystemColors.HighlightColor),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 3, 2 },
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(frame, origin.X - 2);
        Canvas.SetTop(frame, origin.Y - 2);
        Canvas.SetLeft(_box, origin.X);
        Canvas.SetTop(_box, origin.Y);

        _toolbar = new Border
        {
            Background = new SolidColorBrush(dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xFB, 0xFB, 0xFB)),
            BorderBrush = new SolidColorBrush(dark ? Color.FromRgb(0x45, 0x45, 0x45) : Color.FromRgb(0xDD, 0xDD, 0xDD)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(3),
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.25 },
            Child = BuildToolbar(foreground),
        };
        TextElement.SetForeground(_toolbar, foreground);
        _toolbar.MouseLeftButtonDown += (_, e) => e.Handled = true; // clique na barra não conclui

        _surface.Children.Add(frame);
        _surface.Children.Add(_box);
        _surface.Children.Add(_toolbar);
        layer.Children.Add(_surface);
        layer.Visibility = Visibility.Visible;
        PlaceToolbar(origin, image.ActualHeight);

        layer.MouseLeftButtonDown += OnLayerClick;
        note.SizeChanged += OnNoteResized;
        _session.Changed += Refresh;
        Refresh();
        layer.Focusable = true;
        Keyboard.Focus(layer);
    }

    // A camada acabou de ficar visível e ainda não tem tamanho; ela ocupa a mesma área do texto da nota.
    double AreaWidth => _note.Editor.ActualWidth;
    double AreaHeight => _note.Editor.ActualHeight;

    // ---------- barra ----------

    Panel BuildToolbar(Brush foreground)
    {
        var panel = new WrapPanel { MaxWidth = Math.Max(150, AreaWidth - 12) };
        foreach (var t in AnnotationSession.Tools)
        {
            if (t.Tool == AnnotationTool.Crop) continue;
            var button = new ToggleButton
            {
                Style = (Style)_note.FindResource("ToolToggle"),
                Width = ButtonSize,
                Height = ButtonSize,
                Content = Icon(t.Icon, 15),
                ToolTip = $"{t.Label} ({t.Key})",
            };
            var tool = t.Tool;
            button.Click += (_, _) => _session.SetTool(tool);
            _toolButtons[tool] = button;
            panel.Children.Add(button);
        }

        foreach (var (hex, name) in AnnotationSession.Palette)
        {
            var swatch = ImageEditorWindow.Swatch(_note, hex, name, 20, ButtonSize);
            var h = hex;
            swatch.Click += (_, _) => _session.SetColor(h);
            _swatches.Add((swatch, hex));
            panel.Children.Add(swatch);
        }

        var width = new Button
        {
            Style = (Style)_note.FindResource("ToolButton"),
            Width = ButtonSize,
            Height = ButtonSize,
            Content = _widthSample,
            ToolTip = "Espessura (clique para trocar)",
        };
        width.Click += (_, _) => _session.CycleWidth();
        panel.Children.Add(width);

        _undo = ActionButton("↶", "Desfazer (Ctrl+Z)", _session.Undo);
        _redo = ActionButton("↷", "Refazer (Ctrl+Y)", _session.Redo);
        panel.Children.Add(_undo);
        panel.Children.Add(_redo);
        panel.Children.Add(ActionButton("⤢", "Abrir em janela (recortar, girar, mais espaço)", OpenInWindow));
        panel.Children.Add(ActionButton("✕", "Cancelar (Esc)", Cancel));
        var ok = ActionButton("✓", "Concluir (Enter ou clique fora da imagem)", () => Finish(save: true));
        ok.Foreground = new SolidColorBrush(Color.FromRgb(0x2E, 0x9D, 0x46));
        panel.Children.Add(ok);
        return panel;
    }

    static TextBlock Icon(string text, double size) => new()
    {
        Text = text,
        FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI"),
        FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    Button ActionButton(string icon, string tip, Action action)
    {
        var button = new Button
        {
            Style = (Style)_note.FindResource("ToolButton"),
            Width = ButtonSize,
            Height = ButtonSize,
            Content = Icon(icon, 15),
            ToolTip = tip,
        };
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Barra acima da imagem se couber; senão abaixo; senão no rodapé da nota.</summary>
    void PlaceToolbar(Point origin, double imageHeight)
    {
        _toolbar.Measure(new Size(AreaWidth, double.PositiveInfinity));
        double height = _toolbar.DesiredSize.Height;
        double left = Math.Max(4, Math.Min(origin.X, AreaWidth - _toolbar.DesiredSize.Width - 4));
        double top;
        if (origin.Y - height - 6 >= 0) top = origin.Y - height - 6;
        else if (origin.Y + imageHeight + 6 + height <= AreaHeight) top = origin.Y + imageHeight + 6;
        else top = Math.Max(0, AreaHeight - height - 4);
        Canvas.SetLeft(_toolbar, left);
        Canvas.SetTop(_toolbar, top);
    }

    void Refresh()
    {
        foreach (var (tool, button) in _toolButtons) button.IsChecked = tool == _session.Tool;
        foreach (var (button, hex) in _swatches) button.Content = hex == _session.Color ? "" : null;
        _widthSample.Height = _session.WidthLevel + 1;
        _undo.IsEnabled = _session.CanUndo;
        _redo.IsEnabled = _session.CanRedo;
    }

    // ---------- teclado e mouse ----------

    /// <summary>Teclas enquanto a edição está ativa (a nota repassa para cá).</summary>
    public void HandleKey(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Enter) { Finish(save: true); e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Escape)
        {
            if (!_session.CancelDrag() && !_session.ClearSelection()) Cancel();
            e.Handled = true;
            return;
        }
        if (_session.HandleKey(e)) e.Handled = true;
        else if (Keyboard.Modifiers == ModifierKeys.None) e.Handled = true; // não deixa a digitação cair no texto da nota
    }

    /// <summary>Clique fora da imagem e da barra conclui.</summary>
    void OnLayerClick(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        Finish(save: true);
    }

    void OnNoteResized(object sender, SizeChangedEventArgs e) => Finish(save: true);

    // ---------- terminar ----------

    void Cancel()
    {
        if (_session.Dirty && MessageBox.Show(_note, "Descartar os desenhos feitos agora?", "Notes on Top",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        Finish(save: false);
    }

    void Finish(bool save)
    {
        if (_finished) return;
        bool saved = false;
        if (save && _session.Dirty)
        {
            try { _session.Save(); saved = true; }
            catch (Exception ex)
            {
                Log.Error($"Falha ao salvar a imagem editada {_session.Source}", ex);
                MessageBox.Show(_note, "Não foi possível salvar a imagem.", "Notes on Top", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        Detach();
        _done(saved);
    }

    void Detach()
    {
        _finished = true;
        _session.Changed -= Refresh;
        _layer.MouseLeftButtonDown -= OnLayerClick;
        _note.SizeChanged -= OnNoteResized;
        _box.Child = null;
        _layer.Children.Clear();
        _layer.Visibility = Visibility.Collapsed;
    }

    /// <summary>Leva a edição em andamento (com desenhos e desfazer) para a janela grande.</summary>
    void OpenInWindow()
    {
        Detach();
        _note.Dispatcher.BeginInvoke(() =>
        {
            bool saved = false;
            try
            {
                var window = new ImageEditorWindow(_session, _note);
                window.ShowDialog();
                saved = window.Saved;
            }
            catch (Exception ex) { Log.Error($"Falha no editor de imagem ({_session.Source})", ex); }
            _done(saved);
        });
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotesOnTop;

public enum AnnotationTool { Select, Arrow, Rect, Ellipse, Highlight, Pen, Text, Number, Pixelate, Crop }

/// <summary>
/// Lógica de edição de uma imagem, sem interface: ferramentas, mouse sobre a área de desenho,
/// desfazer/refazer, recorte, rotação e gravação. Usada pela janela do editor e pela edição
/// direto na nota, que só montam os botões em volta.
/// </summary>
sealed class AnnotationSession
{
    public static readonly (AnnotationTool Tool, string Icon, string Label, Key Key, string Hint)[] Tools =
    {
        (AnnotationTool.Select, "select", "Selecionar", Key.V, "Clique num desenho para selecionar; arraste para mover; Delete apaga; duplo clique edita o texto"),
        (AnnotationTool.Arrow, "arrow", "Seta", Key.A, "Arraste para desenhar a seta (Shift: ângulos de 45°)"),
        (AnnotationTool.Rect, "rect", "Retângulo", Key.R, "Arraste para contornar uma área (Shift: quadrado)"),
        (AnnotationTool.Ellipse, "ellipse", "Círculo", Key.E, "Arraste para circular uma área (Shift: círculo perfeito)"),
        (AnnotationTool.Highlight, "highlight", "Marca-texto", Key.H, "Arraste sobre o texto da imagem para destacar"),
        (AnnotationTool.Pen, "pen", "Caneta", Key.P, "Desenhe à mão livre"),
        (AnnotationTool.Text, "text", "Texto", Key.T, "Clique onde o texto deve ficar"),
        (AnnotationTool.Number, "number", "Número", Key.N, "Clique para numerar passos (1, 2, 3…)"),
        (AnnotationTool.Pixelate, "pixelate", "Ocultar", Key.B, "Arraste sobre senhas, documentos ou dados para pixelar"),
        (AnnotationTool.Crop, "crop", "Recortar", Key.C, "Arraste a área que deve ficar; o resto é cortado"),
    };

    public static readonly (string Hex, string Name)[] Palette =
    {
        ("#E53935", "Vermelho"), ("#FDD835", "Amarelo"), ("#43A047", "Verde"),
        ("#1E88E5", "Azul"), ("#212121", "Preto"), ("#FFFFFF", "Branco"),
    };

    public static readonly (double Level, string Name)[] Widths = { (2, "Fina"), (4, "Média"), (8, "Grossa") };

    readonly Stack<(BitmapSource Base, List<Annotation> Items, bool BaseChanged)> _undo = new(), _redo = new();
    bool _dragging, _movedSelection;
    Point _dragStart, _lastPoint;

    public AnnotationSession(string source)
    {
        Source = source;
        Base = ImageStore.LoadOriginal(source);
        Items = ImageStore.LoadAnnotations(source);
        Canvas.Image = Base;
        Canvas.Items = Items;
        Canvas.MouseLeftButtonDown += OnDown;
        Canvas.MouseMove += OnMove;
        Canvas.MouseLeftButtonUp += OnUp;
    }

    public string Source { get; }
    public AnnotationCanvas Canvas { get; } = new();
    public BitmapSource Base { get; private set; }
    public List<Annotation> Items { get; private set; }
    public bool BaseChanged { get; private set; }
    public bool Dirty { get; private set; }
    public AnnotationTool Tool { get; private set; } = AnnotationTool.Arrow;
    public string Color { get; private set; } = Palette[0].Hex;
    public double WidthLevel { get; private set; } = 4;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool HasSelection => Canvas.Selected != null;
    public bool IsDragging => _dragging;
    public string Hint => Tools.First(t => t.Tool == Tool).Hint;

    /// <summary>Recorte e rotação mudam o tamanho da imagem; a edição na nota não permite.</summary>
    public bool AllowCropAndRotate { get; set; } = true;

    /// <summary>Pede um texto ao usuário (valor inicial) → texto ou null se cancelado.</summary>
    public Func<string, string?> AskText { get; set; } = _ => null;

    /// <summary>Ferramenta, cor, espessura, seleção ou desfazer mudaram (para a interface se atualizar).</summary>
    public event Action? Changed;

    /// <summary>Espessura proporcional ao tamanho da imagem (fica igual visualmente em prints e fotos).</summary>
    double Scale => Math.Max(1, Math.Max(Base.PixelWidth, Base.PixelHeight) / 800.0);
    double StrokeWidth => WidthLevel * Scale;
    double TextSize => (WidthLevel switch { 2 => 18, 4 => 26, _ => 38 }) * Scale;
    double Tolerance => 6 * Scale;

    // ---------- escolhas ----------

    public void SetTool(AnnotationTool tool)
    {
        if ((tool == AnnotationTool.Crop) && !AllowCropAndRotate) return;
        Tool = tool;
        if (tool != AnnotationTool.Select) Select(null);
        Canvas.Cursor = tool == AnnotationTool.Select ? Cursors.Arrow : Cursors.Cross;
        Changed?.Invoke();
    }

    public void SetColor(string hex)
    {
        Color = hex;
        ChangeSelected(a => a.Color = hex);
        Changed?.Invoke();
    }

    public void SetWidth(double level)
    {
        WidthLevel = level;
        ChangeSelected(a =>
        {
            a.Width = StrokeWidth;
            if (a.Kind is AnnotationKind.Text or AnnotationKind.Number) a.FontSize = TextSize;
        });
        Changed?.Invoke();
    }

    /// <summary>Próxima espessura (fina → média → grossa → fina), para botões compactos.</summary>
    public void CycleWidth()
    {
        int i = Array.FindIndex(Widths, w => w.Level == WidthLevel);
        SetWidth(Widths[(i + 1) % Widths.Length].Level);
    }

    void ChangeSelected(Action<Annotation> change)
    {
        if (Canvas.Selected is not { } selected) return;
        PushUndo();
        change(selected);
        Redraw();
    }

    // ---------- desfazer ----------

    void PushUndo()
    {
        _undo.Push((Base, Items.Select(a => a.Clone()).ToList(), BaseChanged));
        _redo.Clear();
        Dirty = true;
        Changed?.Invoke();
    }

    public void Undo() => Restore(_undo, _redo);
    public void Redo() => Restore(_redo, _undo);

    void Restore(Stack<(BitmapSource, List<Annotation>, bool)> from, Stack<(BitmapSource, List<Annotation>, bool)> to)
    {
        if (from.Count == 0) return;
        to.Push((Base, Items.Select(a => a.Clone()).ToList(), BaseChanged));
        (Base, Items, BaseChanged) = from.Pop();
        Dirty = true;
        Select(null);
        Redraw();
        Changed?.Invoke();
    }

    void Redraw()
    {
        Canvas.Image = Base;
        Canvas.Items = Items;
        Canvas.InvalidateMeasure();
        Canvas.InvalidateVisual();
    }

    void Select(Annotation? annotation)
    {
        if (Canvas.Selected == annotation) return;
        Canvas.Selected = annotation;
        Canvas.InvalidateVisual();
        Changed?.Invoke();
    }

    // ---------- mouse ----------

    Point Clamp(Point p) => new(Math.Clamp(p.X, 0, Base.PixelWidth), Math.Clamp(p.Y, 0, Base.PixelHeight));

    Annotation? AnnotationAt(Point p)
    {
        for (int i = Items.Count - 1; i >= 0; i--)
            if (AnnotationRenderer.HitTest(Items[i], p, Tolerance)) return Items[i];
        return null;
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        var p = Clamp(e.GetPosition(Canvas));
        e.Handled = true;

        if (Tool == AnnotationTool.Select)
        {
            var hit = AnnotationAt(p);
            Select(hit);
            if (hit != null && e.ClickCount == 2 && hit.Kind == AnnotationKind.Text) { EditText(hit); return; }
            if (hit == null) return;
            _dragging = true;
            _movedSelection = false;
            _lastPoint = p;
            Canvas.CaptureMouse();
            return;
        }

        if (Tool == AnnotationTool.Text)
        {
            var text = AskText("");
            if (string.IsNullOrWhiteSpace(text)) return;
            PushUndo();
            Items.Add(new Annotation { Kind = AnnotationKind.Text, X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Text = text, Color = Color, FontSize = TextSize, Width = 0 });
            Redraw();
            return;
        }

        if (Tool == AnnotationTool.Number)
        {
            PushUndo();
            int next = Items.Where(a => a.Kind == AnnotationKind.Number).Select(a => a.Number).DefaultIfEmpty(0).Max() + 1;
            Items.Add(new Annotation { Kind = AnnotationKind.Number, X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Number = next, Color = Color, FontSize = TextSize, Width = 0 });
            Redraw();
            return;
        }

        _dragging = true;
        _dragStart = p;
        Canvas.Preview = new Annotation
        {
            Kind = Tool switch
            {
                AnnotationTool.Arrow => AnnotationKind.Arrow,
                AnnotationTool.Rect => AnnotationKind.Rect,
                AnnotationTool.Ellipse => AnnotationKind.Ellipse,
                AnnotationTool.Highlight => AnnotationKind.Highlight,
                AnnotationTool.Pen => AnnotationKind.Pen,
                AnnotationTool.Pixelate => AnnotationKind.Pixelate,
                _ => AnnotationKind.Crop,
            },
            X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y,
            Color = Color,
            Width = Tool == AnnotationTool.Highlight ? 0 : StrokeWidth,
            Path = Tool == AnnotationTool.Pen ? new List<double> { p.X, p.Y } : null,
        };
        Canvas.CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = Clamp(e.GetPosition(Canvas));

        if (Tool == AnnotationTool.Select && Canvas.Selected is { } selected)
        {
            var delta = p - _lastPoint;
            if (delta.Length < 0.5) return;
            if (!_movedSelection) { PushUndo(); _movedSelection = true; }
            selected.Map(pt => pt + delta);
            _lastPoint = p;
            Canvas.InvalidateVisual();
            return;
        }

        if (Canvas.Preview is not { } preview) return;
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
        Canvas.InvalidateVisual();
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

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Canvas.ReleaseMouseCapture();
        e.Handled = true;

        if (Canvas.Preview is not { } preview) return;
        Canvas.Preview = null;
        bool tiny = preview.Kind == AnnotationKind.Pen
            ? preview.Path!.Count < 4
            : (preview.P2 - preview.P1).Length < 4 * Scale;
        if (tiny) { Canvas.InvalidateVisual(); return; }

        if (preview.Kind == AnnotationKind.Crop) { Crop(preview.Box); return; }
        PushUndo();
        Items.Add(preview);
        Redraw();
    }

    /// <summary>Cancela um desenho em andamento. Devolve false se não havia nada em andamento.</summary>
    public bool CancelDrag()
    {
        if (!_dragging) return false;
        _dragging = false;
        Canvas.Preview = null;
        Canvas.ReleaseMouseCapture();
        Canvas.InvalidateVisual();
        return true;
    }

    void EditText(Annotation annotation)
    {
        var text = AskText(annotation.Text ?? "");
        if (text == null) return;
        PushUndo(); // a pilha guarda cópias; a anotação atual continua sendo a da lista
        if (string.IsNullOrWhiteSpace(text)) Items.Remove(annotation);
        else annotation.Text = text;
        Select(null);
        Redraw();
    }

    // ---------- operações ----------

    public void DeleteSelected()
    {
        if (Canvas.Selected is not { } selected) return;
        PushUndo();
        Items.Remove(selected);
        Select(null);
        Redraw();
    }

    public void Rotate()
    {
        if (!AllowCropAndRotate) return;
        PushUndo();
        double height = Base.PixelHeight;
        var rotated = new TransformedBitmap(Base, new RotateTransform(90));
        rotated.Freeze();
        Base = rotated;
        foreach (var a in Items) a.Map(p => new Point(height - p.Y, p.X));
        BaseChanged = true;
        Select(null);
        Redraw();
    }

    void Crop(Rect box)
    {
        var area = Rect.Intersect(box, new Rect(0, 0, Base.PixelWidth, Base.PixelHeight));
        if (area.IsEmpty || area.Width < 8 || area.Height < 8) { Canvas.InvalidateVisual(); return; }
        PushUndo();
        var rect = new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height);
        var cropped = new CroppedBitmap(Base, rect);
        cropped.Freeze();
        Base = cropped;
        foreach (var a in Items) a.Map(p => new Point(p.X - rect.X, p.Y - rect.Y));
        BaseChanged = true;
        SetTool(AnnotationTool.Select);
        Redraw();
    }

    /// <summary>Atalhos comuns: Ctrl+Z/Y, Ctrl+R, Delete e as letras das ferramentas.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z: Undo(); return true;
                case Key.Y: Redo(); return true;
                case Key.R: Rotate(); return AllowCropAndRotate;
            }
            return false;
        }
        if (mods != ModifierKeys.None) return false;
        if (e.Key == Key.Delete) { DeleteSelected(); return true; }
        var tool = Tools.FirstOrDefault(t => t.Key == e.Key);
        if (tool.Label == null || (tool.Tool == AnnotationTool.Crop && !AllowCropAndRotate)) return false;
        SetTool(tool.Tool);
        return true;
    }

    /// <summary>Tira a seleção. Devolve false se não havia seleção.</summary>
    public bool ClearSelection()
    {
        if (Canvas.Selected == null) return false;
        Select(null);
        return true;
    }

    public void Save()
    {
        ImageStore.SaveEdit(Source, Base, BaseChanged, Items);
        Dirty = false;
    }
}

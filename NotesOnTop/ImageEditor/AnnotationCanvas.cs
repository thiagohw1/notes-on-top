using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotesOnTop;

/// <summary>Área do editor: imagem base, desenhos, desenho em andamento e destaque do selecionado.</summary>
sealed class AnnotationCanvas : FrameworkElement
{
    public BitmapSource? Image { get; set; }
    public List<Annotation> Items { get; set; } = new();
    public Annotation? Preview { get; set; }
    public Annotation? Selected { get; set; }

    public AnnotationCanvas()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Cursor = System.Windows.Input.Cursors.Cross;
    }

    /// <summary>1 unidade = 1 pixel da imagem; o Viewbox em volta ajusta à janela.</summary>
    protected override Size MeasureOverride(Size availableSize) =>
        Image == null ? new Size(0, 0) : new Size(Image.PixelWidth, Image.PixelHeight);

    protected override void OnRender(DrawingContext dc)
    {
        if (Image == null) return;
        dc.DrawImage(Image, new Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
        foreach (var a in Items) AnnotationRenderer.Draw(dc, a, Image);
        if (Preview != null) AnnotationRenderer.Draw(dc, Preview, Image);
        if (Selected != null)
        {
            var box = AnnotationRenderer.Bounds(Selected);
            double w = Math.Max(1.5, Math.Max(Image.PixelWidth, Image.PixelHeight) / 600.0);
            box.Inflate(w * 3, w * 3);
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5)), w) { DashStyle = DashStyles.Dash };
            dc.DrawRectangle(null, pen, box);
        }
    }
}

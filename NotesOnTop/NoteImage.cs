using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotesOnTop;

/// <summary>
/// Imagem dentro do texto da nota (vai num InlineUIContainer). Só <see cref="Source"/> e
/// <see cref="DisplayWidth"/> são salvos no XAML da nota; o arquivo fica em <see cref="ImageStore"/>.
/// Desenha a si mesma (sem elementos filhos), para o XAML salvo ficar com uma linha por imagem.
/// </summary>
public sealed class NoteImage : FrameworkElement
{
    /// <summary>Largura máxima de decodificação: suficiente para notas largas em telas de alta densidade.</summary>
    const int DecodeWidth = 1000;
    const double HandleSize = 10;

    static NoteImage()
    {
        RenderOptions.BitmapScalingModeProperty.OverrideMetadata(typeof(NoteImage),
            new FrameworkPropertyMetadata(BitmapScalingMode.HighQuality));
    }

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(string), typeof(NoteImage),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((NoteImage)d).Reload()));

    /// <summary>Referência "{nota}/{arquivo}" dentro da pasta de imagens.</summary>
    public string Source
    {
        get => (string)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public static readonly DependencyProperty DisplayWidthProperty = DependencyProperty.Register(
        nameof(DisplayWidth), typeof(double), typeof(NoteImage),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Largura exibida em DIPs; 0 = ocupa a largura da nota.</summary>
    public double DisplayWidth
    {
        get => (double)GetValue(DisplayWidthProperty);
        set => SetValue(DisplayWidthProperty, value);
    }

    BitmapSource? _bitmap;
    int _pixelWidth, _pixelHeight;
    bool _selected;

    /// <summary>Seleção visual (borda e alça de redimensionar). Não é salvo.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsSelected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; InvalidateVisual(); } }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int PixelWidth => _pixelWidth;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsMissing => _bitmap == null;

    public string FilePath => ImageStore.FullPath(Source);

    /// <summary>Recarrega o arquivo (ex.: depois de editar a imagem).</summary>
    public void Reload()
    {
        _bitmap = null;
        _pixelWidth = _pixelHeight = 0;
        if (string.IsNullOrEmpty(Source)) return;
        try
        {
            (_pixelWidth, _pixelHeight) = ImageStore.PixelSize(Source);
            _bitmap = ImageStore.Load(Source, Math.Min(_pixelWidth, DecodeWidth));
        }
        catch (Exception ex)
        {
            Log.Error($"Imagem não encontrada: {Source}", ex);
        }
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Largura disponível: a do editor, pois dentro do texto a medida chega como infinita.</summary>
    double AvailableWidth(double available)
    {
        if (!double.IsInfinity(available)) return available;
        for (DependencyObject? d = this; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is RichTextBox box)
                return Math.Max(40, box.ActualWidth - box.Padding.Left - box.Padding.Right - 10);
        return 260;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double max = AvailableWidth(availableSize.Width);
        if (_bitmap == null || _pixelWidth == 0) return new Size(Math.Min(180, max), 44);
        double width = Math.Min(DisplayWidth > 0 ? DisplayWidth : max, max);
        return new Size(width, Math.Round(width * _pixelHeight / _pixelWidth));
    }

    public Rect HandleRect => new(ActualWidth - HandleSize, ActualHeight - HandleSize, HandleSize, HandleSize);

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(RenderSize);
        if (_bitmap != null)
        {
            dc.DrawImage(_bitmap, bounds);
        }
        else
        {
            var gray = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
            dc.DrawRectangle(gray, new Pen(Brushes.Gray, 1), bounds);
            var text = new FormattedText("Imagem não encontrada", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 12, Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point(8, (bounds.Height - text.Height) / 2));
        }

        if (_selected)
        {
            var accent = new SolidColorBrush(SystemColors.HighlightColor);
            var pen = new Pen(accent, 2);
            dc.DrawRectangle(null, pen, new Rect(1, 1, Math.Max(0, bounds.Width - 2), Math.Max(0, bounds.Height - 2)));
            dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5), HandleRect);
        }
    }
}

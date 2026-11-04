using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NotesOnTop;

/// <summary>
/// Imagens na nota: colar (Ctrl+V), arrastar arquivos ou "Inserir imagem…". Clique seleciona,
/// a alça no canto redimensiona, duplo clique abre no visualizador do Windows.
/// </summary>
public sealed partial class NoteEditor
{
    NoteImage? _resizing;
    double _resizeStartX, _resizeStartWidth;

    void HookImages()
    {
        CommandManager.AddPreviewExecutedHandler(_rtb, OnPreviewCommand);
        _rtb.PreviewDragOver += OnPreviewDragOver;
        _rtb.PreviewDrop += OnPreviewDrop;
        _rtb.PreviewMouseLeftButtonUp += OnImageMouseUp;
        _rtb.SelectionChanged += (_, _) => SyncImageSelection();
        // ao redimensionar a nota, imagens na "largura da nota" acompanham
        _rtb.SizeChanged += (_, _) => { foreach (var image in Images()) image.InvalidateMeasure(); };
    }

    public IEnumerable<NoteImage> Images() => Descendants(_rtb.Document).OfType<NoteImage>();

    public bool HasImages => Images().Any();

    // ---------- inserir ----------

    /// <summary>Ctrl+V com imagem na área de transferência (e sem texto) insere a imagem.</summary>
    void OnPreviewCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste) return;
        var data = Clipboard.GetDataObject();
        if (data == null || !ImageStore.HasImage(data)) return;
        bool files = data.GetDataPresent(DataFormats.FileDrop);
        bool text = data.GetDataPresent(DataFormats.UnicodeText);
        if (text && !files) return; // ex.: células do Excel trazem texto + bitmap: cola o texto
        var images = ImageStore.FromData(data);
        if (images.Count == 0) return;
        e.Handled = true;
        InsertImages(images, null);
    }

    void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        if (DroppedImageFiles(e.Data).Length == 0) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    void OnPreviewDrop(object sender, DragEventArgs e)
    {
        var files = DroppedImageFiles(e.Data);
        if (files.Length == 0) return;
        e.Handled = true;
        var at = _rtb.GetPositionFromPoint(e.GetPosition(_rtb), true);
        var images = new List<BitmapSource>();
        foreach (var file in files)
            try { images.Add(ImageStore.LoadFile(file)); }
            catch (Exception ex) { Log.Error($"Imagem ilegível: {file}", ex); }
        InsertImages(images, at);
    }

    static string[] DroppedImageFiles(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(ImageStore.IsImageFile).ToArray()
            : Array.Empty<string>();

    public void InsertImageFromFile(Window owner)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Inserir imagem",
            Filter = "Imagens|" + string.Join(";", ImageStore.Extensions.Select(x => "*" + x)) + "|Todos os arquivos|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(owner) != true) return;
        var images = new List<BitmapSource>();
        foreach (var file in dialog.FileNames)
            try { images.Add(ImageStore.LoadFile(file)); }
            catch (Exception ex) { Log.Error($"Imagem ilegível: {file}", ex); }
        InsertImages(images, null);
    }

    /// <summary>Compacta, grava e coloca cada imagem num parágrafo próprio na posição indicada (ou no cursor).</summary>
    void InsertImages(List<BitmapSource> bitmaps, TextPointer? at)
    {
        if (bitmaps.Count == 0) return;
        _rtb.Focus();
        Mouse.OverrideCursor = Cursors.Wait;
        _rtb.BeginChange();
        try
        {
            if (at == null && !Sel.IsEmpty) Sel.Text = "";
            var pos = at ?? Sel.Start;
            foreach (var bitmap in bitmaps)
            {
                string source;
                try { source = ImageStore.Save(bitmap, _noteId); }
                catch (Exception ex) { Log.Error("Falha ao gravar imagem", ex); continue; }
                pos = InsertImageAt(new NoteImage { Source = source }, pos);
            }
            _rtb.CaretPosition = pos;
        }
        finally
        {
            _rtb.EndChange();
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>Insere a imagem num parágrafo só dela e devolve a posição logo depois, para continuar escrevendo.</summary>
    TextPointer InsertImageAt(NoteImage image, TextPointer pos)
    {
        var imagePara = new Paragraph(new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Bottom });
        var para = pos.Paragraph;
        if (para == null)
        {
            _rtb.Document.Blocks.Add(imagePara);
            var tail = new Paragraph();
            _rtb.Document.Blocks.Add(tail);
            return tail.ContentStart;
        }

        bool blank = new TextRange(para.ContentStart, para.ContentEnd).Text.Length == 0
                     && !Descendants(para).OfType<NoteImage>().Any();
        if (blank)
        {
            para.SiblingBlocks!.InsertBefore(para, imagePara);
            return para.ContentStart;
        }

        // divide o parágrafo no cursor e encaixa a imagem entre as duas partes
        var after = pos.InsertParagraphBreak();
        var afterPara = after.Paragraph!;
        afterPara.SiblingBlocks!.InsertBefore(afterPara, imagePara);
        if (new TextRange(para.ContentStart, para.ContentEnd).Text.Length == 0 && !Descendants(para).OfType<NoteImage>().Any())
            para.SiblingBlocks!.Remove(para);
        return afterPara.ContentStart;
    }

    // ---------- seleção e redimensionamento ----------

    /// <summary>Imagem sob o ponto (coordenadas do editor).</summary>
    NoteImage? ImageAt(Point point)
    {
        NoteImage? found = null;
        VisualTreeHelper.HitTest(_rtb, null, result =>
        {
            for (var d = result.VisualHit; d != null && d != _rtb; d = VisualTreeHelper.GetParent(d))
                if (d is NoteImage image) { found = image; return HitTestResultBehavior.Stop; }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(point));
        return found;
    }

    static InlineUIContainer? ContainerOf(NoteImage image) => image.Parent as InlineUIContainer;

    public void SelectImage(NoteImage image)
    {
        if (ContainerOf(image) is not { } container) return;
        _rtb.Focus();
        Sel.Select(container.ElementStart, container.ElementEnd);
        SyncImageSelection();
    }

    /// <summary>Imagem selecionada sozinha (seleção cobre só ela), ou null.</summary>
    public NoteImage? SelectedImage
    {
        get
        {
            if (Sel.IsEmpty || Sel.Text.Trim().Length > 0) return null;
            var start = Sel.Start;
            var end = Sel.End;
            var inside = Images().Where(i => ContainerOf(i) is { } c
                && c.ElementStart.CompareTo(start) >= 0 && c.ElementEnd.CompareTo(end) <= 0).Take(2).ToList();
            return inside.Count == 1 ? inside[0] : null;
        }
    }

    void SyncImageSelection()
    {
        var selected = Sel.IsEmpty ? null : SelectedImage;
        foreach (var image in Images()) image.IsSelected = image == selected;
    }

    /// <summary>Clique em imagem: seleciona; na alça, começa a redimensionar; duplo clique abre.</summary>
    bool HandleImageMouseDown(MouseButtonEventArgs e)
    {
        if (ImageAt(e.GetPosition(_rtb)) is not { } image) return false;
        if (image.IsSelected && image.HandleRect.Contains(e.GetPosition(image)))
        {
            _resizing = image;
            _resizeStartX = e.GetPosition(_rtb).X;
            _resizeStartWidth = image.ActualWidth;
            _rtb.CaptureMouse();
        }
        else
        {
            SelectImage(image);
            if (e.ClickCount == 2) _rtb.Dispatcher.BeginInvoke(() => EditImage(image));
        }
        e.Handled = true;
        return true;
    }

    /// <summary>Durante o arraste da alça: nova largura. Devolve true se está redimensionando.</summary>
    bool HandleImageMouseMove(MouseEventArgs e)
    {
        if (_resizing == null) return false;
        double max = Math.Max(40, _rtb.ActualWidth - _rtb.Padding.Left - _rtb.Padding.Right - 10);
        _resizing.DisplayWidth = Math.Round(Math.Clamp(_resizeStartWidth + e.GetPosition(_rtb).X - _resizeStartX, 40, max));
        return true;
    }

    void OnImageMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_resizing == null) return;
        _resizing = null;
        _rtb.ReleaseMouseCapture();
        _changed();
        e.Handled = true;
    }

    /// <summary>Cursor sobre a alça da imagem selecionada.</summary>
    bool IsOverImageHandle(Point point) =>
        ImageAt(point) is { IsSelected: true } image && image.HandleRect.Contains(_rtb.TranslatePoint(point, image));

    // ---------- ações ----------

    /// <summary>Abre o desenho no modo escolhido nas configurações (janela ou direto na nota).</summary>
    public void EditImage(NoteImage image)
    {
        if (App.Instance.Settings.ImageEditMode == ImageEditModes.Inline) EditImageInline(image);
        else EditImageInWindow(image);
    }

    public void EditImageInline(NoteImage image)
    {
        if (image.IsMissing || Window.GetWindow(_rtb) is not NoteWindow note) return;
        Sel.Select(Sel.Start, Sel.Start);
        SyncImageSelection();
        note.BeginInlineEdit(image);
    }

    /// <summary>Recarrega a imagem (todas as cópias dela na nota) depois de editada.</summary>
    public void ReloadImage(string source)
    {
        foreach (var same in Images().Where(i => i.Source == source)) same.Reload();
        _changed();
    }

    /// <summary>Abre o editor em janela própria; ao salvar, recarrega a imagem na nota.</summary>
    public void EditImageInWindow(NoteImage image)
    {
        if (image.IsMissing || Window.GetWindow(_rtb) is not { } owner) return;
        bool saved;
        try
        {
            var editor = new ImageEditorWindow(image.Source, owner);
            editor.ShowDialog();
            saved = editor.Saved;
        }
        catch (Exception ex)
        {
            Log.Error($"Falha no editor de imagem ({image.Source})", ex);
            return;
        }
        if (saved) ReloadImage(image.Source);
    }

    public void OpenImage(NoteImage image)
    {
        try { Process.Start(new ProcessStartInfo(image.FilePath) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error($"Falha ao abrir imagem {image.Source}", ex); }
    }

    public void CopyImage(NoteImage image)
    {
        try { Clipboard.SetImage(ImageStore.Load(image.Source)); }
        catch (Exception ex) { Log.Error($"Falha ao copiar imagem {image.Source}", ex); }
    }

    public void SaveImageAs(NoteImage image, Window owner)
    {
        var ext = Path.GetExtension(image.FilePath);
        var dialog = new SaveFileDialog
        {
            Title = "Salvar imagem",
            FileName = $"imagem{ext}",
            Filter = ext == ".png" ? "Imagem PNG|*.png" : "Imagem JPEG|*.jpg",
        };
        if (dialog.ShowDialog(owner) != true) return;
        try { File.Copy(image.FilePath, dialog.FileName, true); }
        catch (Exception ex) { Log.Error("Falha ao salvar imagem", ex); }
    }

    /// <summary>0 = largura da nota; -1 = tamanho original.</summary>
    public void SetImageWidth(NoteImage image, double width)
    {
        image.DisplayWidth = width < 0 ? image.PixelWidth : width;
        _changed();
    }

    public void DeleteImage(NoteImage image)
    {
        if (ContainerOf(image) is not { } container) return;
        _rtb.BeginChange();
        try { container.SiblingInlines.Remove(container); }
        finally { _rtb.EndChange(); }
    }
}

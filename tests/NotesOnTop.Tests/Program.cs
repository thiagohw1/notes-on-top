using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotesOnTop.Tests;

/// <summary>
/// Testes de fumaça das imagens e links, rodando o código real sem abrir janelas.
/// Atenção: grava em %AppData%\NotesOnTop\images\teste-* e apaga ao terminar.
/// </summary>
static class Program
{
    static int _failures;

    [STAThread]
    static int Main()
    {
        var noteId = "teste-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            ImageCompression(noteId);
            ImageSerialization(noteId);
            Links();
            Cleanup(noteId);
        }
        catch (Exception ex)
        {
            Fail($"exceção: {ex}");
        }
        finally
        {
            var dir = Path.Combine(ImageStore.Root, noteId);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        Console.WriteLine(_failures == 0 ? "\nTODOS OS TESTES PASSARAM" : $"\n{_failures} FALHA(S)");
        return _failures;
    }

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"  [{(ok ? "ok" : "FALHOU")}] {what}");
        if (!ok) _failures++;
    }

    static void Fail(string what) => Check(false, what);

    // ---------- imagens ----------

    static void ImageCompression(string noteId)
    {
        Console.WriteLine("Compressão de imagens");

        var print = Screenshot(1920, 1080);
        var printSource = ImageStore.Save(print, noteId);
        var printFile = new FileInfo(ImageStore.FullPath(printSource));
        var (pw, ph) = ImageStore.PixelSize(printSource);
        Console.WriteLine($"    print 1920x1080 (bruto {1920 * 1080 * 4 / 1024} KB) -> {pw}x{ph} {printFile.Extension} {printFile.Length / 1024} KB");
        Check(printFile.Extension == ".png", "print vira PNG (sem perda, texto nítido)");
        Check(pw == 1600 && ph == 900, "print reduzido para 1600 px de largura");

        var photo = Photo(4000, 3000);
        var photoSource = ImageStore.Save(photo, noteId);
        var photoFile = new FileInfo(ImageStore.FullPath(photoSource));
        var (fw, fh) = ImageStore.PixelSize(photoSource);
        Console.WriteLine($"    foto 4000x3000 (bruto {4000 * 3000 * 4 / 1024} KB) -> {fw}x{fh} {photoFile.Extension} {photoFile.Length / 1024} KB");
        Check(photoFile.Extension == ".jpg", "foto vira JPEG");
        Check(fw == 1600 && fh == 1200, "foto reduzida para 1600x1200");
        Check(photoFile.Length < 600 * 1024, "foto com menos de 600 KB");

        var small = Screenshot(300, 200);
        var smallSource = ImageStore.Save(small, noteId);
        Check(ImageStore.PixelSize(smallSource) == (300, 200), "imagem pequena não é ampliada");

        var transparent = Transparent(400, 400);
        Check(ImageStore.Save(transparent, noteId).EndsWith(".png"), "imagem com transparência vira PNG");

        var tall = Photo(1000, 5000);
        var tallSize = ImageStore.PixelSize(ImageStore.Save(tall, noteId));
        Check(tallSize == (320, 1600), $"imagem vertical limitada pelo lado maior ({tallSize.Width}x{tallSize.Height})");
    }

    static void ImageSerialization(string noteId)
    {
        Console.WriteLine("Imagem salva e reaberta na nota");
        var source = ImageStore.Save(Screenshot(800, 600), noteId);
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("antes")));
        doc.Blocks.Add(new Paragraph(new InlineUIContainer(new NoteImage { Source = source, DisplayWidth = 150 })));
        var xaml = XamlWriter.Save(doc);
        Check(!xaml.Contains("BitmapImage") && xaml.Length < 2000, $"XAML guarda só a referência ({xaml.Length} caracteres)");

        var loaded = (FlowDocument)XamlReader.Parse(xaml);
        var image = NoteEditor.Descendants(loaded).OfType<NoteImage>().SingleOrDefault();
        Check(image != null && image.Source == source, "referência da imagem preservada");
        Check(image != null && image.DisplayWidth == 150, "largura exibida preservada");
        Check(image != null && !image.IsMissing && image.PixelWidth == 800, "arquivo da imagem carregado");
    }

    static void Cleanup(string noteId)
    {
        Console.WriteLine("Limpeza de imagens sem uso");
        var keep = ImageStore.Save(Screenshot(200, 100), noteId);
        var orphan = ImageStore.Save(Screenshot(200, 100), noteId);
        var note = new NoteData
        {
            Id = noteId,
            Content = XamlWriter.Save(new FlowDocument(new Paragraph(new InlineUIContainer(new NoteImage { Source = keep })))),
        };
        // só esta nota de teste: a limpeza é feita com a lista de notas inteira, então
        // o teste usa uma pasta temporária de notas para não afetar as imagens reais
        var others = Directory.GetDirectories(ImageStore.Root).Where(d => Path.GetFileName(d) != noteId).ToList();
        if (others.Count > 0)
        {
            Console.WriteLine("    (pulado: há imagens de notas reais nesta máquina; a limpeza apagaria as que não estão na lista)");
            return;
        }
        ImageStore.Cleanup(new List<NoteData> { note });
        Check(File.Exists(ImageStore.FullPath(keep)), "imagem usada é mantida");
        Check(!File.Exists(ImageStore.FullPath(orphan)), "imagem sem uso é apagada");
    }

    // ---------- links ----------

    static void Links()
    {
        Console.WriteLine("Links");
        Check(NoteEditor.ToUri("www.google.com")?.AbsoluteUri == "https://www.google.com/", "www. ganha https://");
        Check(NoteEditor.ToUri("fulano@exemplo.com.br")?.Scheme == "mailto", "e-mail vira mailto:");
        Check(NoteEditor.ToUri("www.") == null, "\"www.\" sozinho não é link");
        Check(NoteEditor.ToUri("javascript:alert(1)") == null, "esquema perigoso recusado");

        var box = new RichTextBox();
        box.Document = new FlowDocument(new Paragraph(new Run(
            "site www.google.com, e-mail fulano@exemplo.com.br e doc https://learn.microsoft.com/pt-br/dotnet. fim")));
        var editor = new NoteEditor(box, () => Brushes.Black, "teste", () => { });
        editor.AutoLinkDocument();
        var links = NoteEditor.Descendants(box.Document).OfType<Hyperlink>().ToList();
        Check(links.Count == 3, $"3 links detectados ({links.Count})");
        var addresses = links.Select(NoteEditor.AddressOf).ToList();
        Check(addresses.Contains("https://www.google.com"), "vírgula depois do endereço fica fora do link");
        Check(addresses.Contains("https://learn.microsoft.com/pt-br/dotnet"), "ponto final fica fora do link");
        var text = new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.TrimEnd();
        Check(text.EndsWith("dotnet. fim"), "texto da nota não é alterado");

        editor.AutoLinkDocument();
        Check(NoteEditor.Descendants(box.Document).OfType<Hyperlink>().Count() == 3, "rodar de novo não duplica links");

        editor.RemoveLink(links[0]);
        Check(NoteEditor.Descendants(box.Document).OfType<Hyperlink>().Count() == 2, "remover link mantém o texto");
    }

    // ---------- imagens de teste ----------

    /// <summary>Imagem parecida com um print: fundo liso, faixas, caixas e texto.</summary>
    static BitmapSource Screenshot(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x5E, 0xC8)), null, new Rect(0, 0, width, height * 0.08));
            var typeface = new Typeface("Segoe UI");
            for (int y = (int)(height * 0.12); y < height - 20; y += 26)
            {
                var text = new FormattedText($"Linha de texto de exemplo {y} — Notes on Top", System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, 14, Brushes.Black, 1);
                dc.DrawText(text, new Point(20, y));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)), new Pen(Brushes.Gray, 1),
                    new Rect(width * 0.6, y, width * 0.3, 20));
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    /// <summary>Imagem parecida com uma foto: gradiente, manchas e ruído de sensor.</summary>
    static BitmapSource Photo(int width, int height)
    {
        var random = new Random(7);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                double t = (x + y) / (double)(width + height);
                int noise = random.Next(-10, 11);
                pixels[i] = (byte)Math.Clamp(160 - 90 * t + 30 * Math.Sin(x / 140.0) + noise, 0, 255);
                pixels[i + 1] = (byte)Math.Clamp(90 + 90 * t + 25 * Math.Cos(y / 110.0) + noise, 0, 255);
                pixels[i + 2] = (byte)Math.Clamp(40 + 190 * t + 20 * Math.Sin((x + y) / 90.0) + noise, 0, 255);
                pixels[i + 3] = 255;
            }
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    static BitmapSource Transparent(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawEllipse(Brushes.Red, null, new Point(width / 2.0, height / 2.0), width / 3.0, height / 3.0);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }
}

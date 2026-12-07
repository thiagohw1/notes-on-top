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
    static int Main(string[] args)
    {
        var noteId = "teste-" + Guid.NewGuid().ToString("N")[..8];
        // tudo numa pasta temporária: os testes nunca tocam nas notas reais
        var root = Path.Combine(Path.GetTempPath(), "NotesOnTop.Tests-" + Guid.NewGuid().ToString("N")[..8]);
        Storage.UseRootForTests(root);
        // estilos do App.xaml (sem iniciar o app: OnStartup só roda com Run())
        new App().InitializeComponent();
        try
        {
            if (args.Length == 2 && args[0] == "--snapshot")
            {
                Snapshot(noteId, args[1]);
                return 0;
            }
            try
            {
                ImageCompression(noteId);
                ImageSerialization(noteId);
                Editor(noteId);
                Links();
                Cleanup(noteId);
                Search();
                Trash();
                Collapse();
                ThemeFollowsWindows();
            }
            catch (Exception ex)
            {
                Fail($"exceção: {ex}");
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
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

    static void Editor(string noteId)
    {
        Console.WriteLine("Editor de desenho");
        var source = ImageStore.Save(Blank(800, 600), noteId);
        var full = ImageStore.FullPath(source);
        var originalBytes = File.ReadAllBytes(full);

        var items = new List<Annotation>
        {
            new() { Kind = AnnotationKind.Rect, X1 = 100, Y1 = 100, X2 = 300, Y2 = 200, Color = "#E53935", Width = 8 },
            new() { Kind = AnnotationKind.Arrow, X1 = 400, Y1 = 400, X2 = 600, Y2 = 300, Color = "#1E88E5", Width = 6 },
            new() { Kind = AnnotationKind.Ellipse, X1 = 500, Y1 = 50, X2 = 700, Y2 = 150, Color = "#43A047", Width = 4 },
            new() { Kind = AnnotationKind.Highlight, X1 = 50, Y1 = 500, X2 = 300, Y2 = 540, Color = "#FDD835" },
            new() { Kind = AnnotationKind.Pen, Path = new List<double> { 10, 10, 50, 40, 90, 20 }, Color = "#212121", Width = 4 },
            new() { Kind = AnnotationKind.Text, X1 = 350, Y1 = 520, Text = "Atenção aqui", FontSize = 28, Color = "#E53935" },
            new() { Kind = AnnotationKind.Number, X1 = 60, Y1 = 300, Number = 1, FontSize = 26, Color = "#E53935" },
        };
        ImageStore.SaveEdit(source, ImageStore.LoadOriginal(source), false, items);
        Check(File.Exists(ImageStore.OriginalPath(source)), "original sem desenhos guardado (.orig)");
        Check(File.Exists(ImageStore.AnnotationsPath(source)), "desenhos guardados (.json)");
        var edited = Pixel(full, 100, 150);
        Check(edited.R > 180 && edited.G < 90, $"retângulo vermelho aparece na imagem da nota (pixel {edited})");
        var untouched = Pixel(ImageStore.OriginalPath(source), 100, 150);
        Check(untouched.R > 240 && untouched.G > 240, "original continua sem desenhos");
        Check(ImageStore.LoadAnnotations(source).Count == items.Count, "desenhos reabrem para edição");

        ImageStore.SaveEdit(source, ImageStore.LoadOriginal(source), false, new List<Annotation>());
        Check(!File.Exists(ImageStore.OriginalPath(source)) && !File.Exists(ImageStore.AnnotationsPath(source)),
            "sem desenhos: arquivos extras removidos");
        Check(File.ReadAllBytes(full).SequenceEqual(originalBytes), "sem desenhos: volta exatamente à imagem original");

        var photoSource = ImageStore.Save(Photo(1200, 900), noteId);
        var pixelate = new List<Annotation> { new() { Kind = AnnotationKind.Pixelate, X1 = 0, Y1 = 0, X2 = 400, Y2 = 300 } };
        var baseImage = ImageStore.LoadOriginal(photoSource);
        var composed = AnnotationRenderer.Compose(baseImage, pixelate);
        int block = AnnotationRenderer.PixelBlock(baseImage);
        var a = Pixel(composed, 1, 1);
        var b = Pixel(composed, block - 2, block - 2);
        Check(a == b, $"ocultar: área vira blocos de {block}px de cor única");

        var crop = new CroppedBitmap(baseImage, new Int32Rect(100, 100, 500, 300));
        crop.Freeze();
        ImageStore.SaveEdit(photoSource, crop, true, new List<Annotation>
            { new() { Kind = AnnotationKind.Arrow, X1 = 10, Y1 = 10, X2 = 200, Y2 = 100, Color = "#E53935", Width = 5 } });
        Check(ImageStore.PixelSize(photoSource) == (500, 300), "recortar muda o tamanho da imagem da nota");
        var originalSize = BitmapDecoder.Create(new Uri(ImageStore.OriginalPath(photoSource)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Check(originalSize.PixelWidth == 500, "original passa a ser a versão recortada");

        var others = Directory.GetDirectories(ImageStore.Root).Where(d => Path.GetFileName(d) != noteId).ToList();
        if (others.Count == 0)
        {
            var note = new NoteData
            {
                Id = noteId,
                Content = XamlWriter.Save(new FlowDocument(new Paragraph(new InlineUIContainer(new NoteImage { Source = photoSource })))),
            };
            ImageStore.Cleanup(new List<NoteData> { note });
            Check(File.Exists(ImageStore.OriginalPath(photoSource)) && File.Exists(ImageStore.AnnotationsPath(photoSource)),
                "limpeza mantém .orig e .json da imagem usada");
        }

        var owner = new Window { Left = -20000, Top = -20000, Width = 10, Height = 10, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        owner.Show();
        try
        {
            var editor = new ImageEditorWindow(photoSource, owner);
            Check(editor.Content != null, "janela do editor monta sem erro");
        }
        finally { owner.Close(); }
    }

    /// <summary>Desenha a janela do editor (fora da tela) num PNG, para conferir o visual.</summary>
    static void Snapshot(string noteId, string output)
    {
        var source = ImageStore.Save(Screenshot(1280, 720), noteId);
        ImageStore.SaveEdit(source, ImageStore.LoadOriginal(source), false, new List<Annotation>
        {
            new() { Kind = AnnotationKind.Rect, X1 = 760, Y1 = 90, X2 = 1180, Y2 = 140, Color = "#E53935", Width = 6 },
            new() { Kind = AnnotationKind.Arrow, X1 = 560, Y1 = 330, X2 = 750, Y2 = 150, Color = "#E53935", Width = 6 },
            new() { Kind = AnnotationKind.Number, X1 = 540, Y1 = 350, Number = 1, FontSize = 30, Color = "#E53935" },
            new() { Kind = AnnotationKind.Highlight, X1 = 15, Y1 = 220, X2 = 520, Y2 = 250, Color = "#FDD835" },
            new() { Kind = AnnotationKind.Ellipse, X1 = 740, Y1 = 400, X2 = 1220, Y2 = 470, Color = "#43A047", Width = 5 },
            new() { Kind = AnnotationKind.Pixelate, X1 = 15, Y1 = 560, X2 = 520, Y2 = 640 },
            new() { Kind = AnnotationKind.Text, X1 = 600, Y1 = 520, Text = "Clique aqui primeiro", FontSize = 34, Color = "#E53935" },
        });
        var owner = new Window { Left = -20000, Top = -20000, Width = 10, Height = 10, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        owner.Show();
        var editor = new ImageEditorWindow(source, owner) { Left = -20000, Top = -20000, Width = 1100, Height = 760, WindowStartupLocation = WindowStartupLocation.Manual };
        editor.Show();
        editor.UpdateLayout();
        var content = (FrameworkElement)editor.Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(output)) encoder.Save(stream);
        editor.Close();
        owner.Close();
        Console.WriteLine($"snapshot: {output}");

        // edição direto na nota: nota de teste fora da tela (Destroy fecha sem gravar nada)
        var noteDoc = new FlowDocument();
        noteDoc.Blocks.Add(new Paragraph(new Run("Passo a passo do cadastro")));
        noteDoc.Blocks.Add(new Paragraph(new InlineUIContainer(new NoteImage { Source = source })));
        noteDoc.Blocks.Add(new Paragraph(new Run("Depois clique em salvar.")));
        var note = new NoteWindow(new NoteData
        {
            Id = noteId,
            Left = -20000,
            Top = -20000,
            Width = 320,
            Height = 420,
            Content = XamlWriter.Save(noteDoc),
        });
        note.Show();
        note.UpdateLayout();
        var image = note.Ed.Images().Single();
        note.BeginInlineEdit(image);
        note.UpdateLayout();
        var noteContent = (FrameworkElement)note.Content;
        var noteBitmap = new RenderTargetBitmap((int)noteContent.ActualWidth, (int)noteContent.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        noteBitmap.Render(noteContent);
        var inlineOutput = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + "-na-nota.png");
        var noteEncoder = new PngBitmapEncoder();
        noteEncoder.Frames.Add(BitmapFrame.Create(noteBitmap));
        using (var stream = File.Create(inlineOutput)) noteEncoder.Save(stream);
        note.Destroy();
        Console.WriteLine($"snapshot: {inlineOutput}");

        // folha de ícones ampliados, em fundo claro e escuro
        var names = new[] { "select", "arrow", "rect", "ellipse", "highlight", "pen", "text", "number", "pixelate", "crop",
                            "rotate", "undo", "redo", "delete", "expand", "cancel", "confirm" };
        var sheet = new StackPanel();
        foreach (var (bg, fg) in new[] { ("#FAFAFA", "#1B1B1B"), ("#2B2B2B", "#F2F2F2") })
        {
            var row = new WrapPanel { Background = new SolidColorBrush(ColorUtil.Parse(bg)) };
            foreach (var name in names)
            {
                var cell = new StackPanel { Margin = new Thickness(10), Width = 72 };
                cell.Children.Add(SvgIcon.Create(name, new SolidColorBrush(ColorUtil.Parse(fg)), 48));
                cell.Children.Add(new TextBlock { Text = name, Foreground = new SolidColorBrush(ColorUtil.Parse(fg)), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11 });
                row.Children.Add(cell);
            }
            sheet.Children.Add(row);
        }
        sheet.Width = 92 * 9;
        sheet.Measure(new Size(sheet.Width, double.PositiveInfinity));
        sheet.Arrange(new Rect(sheet.DesiredSize));
        var sheetBitmap = new RenderTargetBitmap((int)sheet.DesiredSize.Width, (int)sheet.DesiredSize.Height, 96, 96, PixelFormats.Pbgra32);
        sheetBitmap.Render(sheet);
        var sheetPath = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + "-icones.png");
        var sheetEncoder = new PngBitmapEncoder();
        sheetEncoder.Frames.Add(BitmapFrame.Create(sheetBitmap));
        using (var stream = File.Create(sheetPath)) sheetEncoder.Save(stream);
        Console.WriteLine($"snapshot: {sheetPath}");

        // "Todas as notas" com busca, a partir de notas de exemplo fechadas
        App.Instance.AddClosedForTests(new[]
        {
            new NoteData { Theme = "Amarelo", Modified = DateTime.Now.AddMinutes(-5), Content = NoteXaml("Reunião de planejamento", "Ação: revisar o orçamento até sexta", "Levar o relatório impresso") },
            new NoteData { Theme = "Azul", Modified = DateTime.Now.AddHours(-2), Topmost = true, Content = NoteXaml("Senha do Wi-Fi do escritório", "rede: Escritorio-5G") },
            new NoteData { Theme = "Verde", Modified = DateTime.Now.AddDays(-1), Content = NoteXaml("Passo a passo do cadastro", new NoteImage { Source = source }, "Orçamento aprovado pelo cliente") },
            new NoteData { Theme = "Rosa", Modified = DateTime.Now.AddDays(-3), Content = NoteXaml("Lista do mercado", "☑ leite", "☐ ovos") },
        });
        foreach (var (query, suffix) in new[] { ("", "-todas"), ("orcamento", "-busca") })
        {
            var manager = new NotesManagerWindow { Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual };
            manager.Show();
            ((TextBox)((Grid)((DockPanel)manager.Content).Children[0]).Children[0]).Text = query;
            manager.Refresh();
            manager.UpdateLayout();
            var view = (FrameworkElement)manager.Content;
            var shot = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            shot.Render(view);
            var path = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + suffix + ".png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(shot));
            using (var stream = File.Create(path)) enc.Save(stream);
            manager.Close();
            Console.WriteLine($"snapshot: {path}");
        }
    }

    static Color Pixel(string path, int x, int y) =>
        Pixel(BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad).Frames[0], x, y);

    static Color Pixel(BitmapSource image, int x, int y)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var px = new byte[4];
        bgra.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return Color.FromArgb(px[3], px[2], px[1], px[0]);
    }

    static BitmapSource Blank(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    // ---------- busca, lixeira, recolher ----------

    static string NoteXaml(params object[] blocks)
    {
        var doc = new FlowDocument();
        foreach (var b in blocks)
            doc.Blocks.Add(b is string s ? new Paragraph(new Run(s)) : new Paragraph(new InlineUIContainer((UIElement)b)));
        return XamlWriter.Save(doc);
    }

    static void Search()
    {
        Console.WriteLine("Busca");
        var text = NoteText.FromXaml(NoteXaml("Reunião de planejamento", "Ação: revisar o orçamento até sexta"));
        Check(text.StartsWith("Reunião de planejamento\n"), "texto extraído do XAML, um parágrafo por linha");
        Check(NoteText.Title(text) == "Reunião de planejamento", "título é a primeira linha");
        Check(NoteText.Find(text, "acao") >= 0, "\"acao\" encontra \"Ação\" (sem acento e maiúscula)");
        Check(NoteText.Find(text, "ORÇAMENTO") >= 0, "maiúsculas não importam");
        Check(NoteText.Find(text, "inexistente") < 0, "termo ausente não é encontrado");
        var index = NoteText.Find(text, "orcamento");
        var (before, match, after) = NoteText.Snippet(text, "orcamento", index);
        Check(match == "orçamento", $"trecho destacado é o texto real (\"{match}\")");
        Check(before.Contains("revisar") && after.Contains("sexta"), "trecho mostra o contexto em volta");
        Check(NoteText.Title(NoteText.FromXaml(NoteXaml("☐ comprar pão"))) == "comprar pão", "título ignora a caixa da checklist");
    }

    static void Trash()
    {
        Console.WriteLine("Lixeira");
        var id = Guid.NewGuid().ToString("N");
        var source = ImageStore.Save(Screenshot(300, 200), id);
        var note = new NoteData { Id = id, Content = NoteXaml("Nota para a lixeira", new NoteImage { Source = source }) };
        Storage.SaveNote(note);
        Storage.DeleteNote(id);
        Check(!File.Exists(ImageStore.FullPath(source)), "excluir tira a nota e as imagens do lugar");
        var item = Storage.LoadTrash().SingleOrDefault(t => t.Note.Id == id);
        Check(item != null, "nota aparece na lixeira");
        if (item == null) return;
        Check((DateTime.Now - item.DeletedAt).TotalMinutes < 2, "data da exclusão lida do arquivo");

        var restored = Storage.RestoreFromTrash(item);
        Check(Storage.LoadNotes().Any(n => n.Id == restored.Id && !n.Closed), "restaurar devolve a nota, aberta");
        Check(File.Exists(ImageStore.FullPath(source)), "restaurar devolve as imagens");
        Check(!Storage.LoadTrash().Any(t => t.Note.Id == id), "restaurada sai da lixeira");

        Storage.DeleteNote(restored.Id);
        var again = Storage.LoadTrash().Single(t => t.Note.Id == id);
        Storage.Purge(again);
        Check(!Storage.LoadTrash().Any(t => t.Note.Id == id), "excluir de vez remove da lixeira");
        Check(!Directory.Exists(Path.Combine(Storage.Root, "deleted", "images", Path.GetFileNameWithoutExtension(again.File))),
            "excluir de vez remove as imagens");
    }

    static void Collapse()
    {
        Console.WriteLine("Recolher nota");
        var note = new NoteWindow(new NoteData
        {
            Id = Guid.NewGuid().ToString("N"), Left = -20000, Top = -20000, Width = 280, Height = 300,
            Content = NoteXaml("Lista do mercado", "leite"),
        });
        note.Show();
        try
        {
            note.SetCollapsed(true);
            note.UpdateLayout();
            Check(note.ActualHeight <= 30, $"recolhida vira só a faixa ({note.ActualHeight:0} px)");
            // a janela de verdade (Win32) também precisa encolher; senão sobra uma área preta sem pintura
            var rect = WindowRect(note);
            double dpi = VisualTreeHelper.GetDpi(note).DpiScaleY;
            Check(rect.Height / dpi <= 32, $"janela do Windows também encolhe ({rect.Height / dpi:0} px)");
            Check(note.Data.Height == 300, "altura aberta fica guardada");
            note.SaveNow();
            Check(Storage.LoadNotes().Single(n => n.Id == note.Data.Id) is { Collapsed: true, Height: 300 }, "estado recolhido é salvo");
            note.SetCollapsed(false);
            note.UpdateLayout();
            Check(Math.Abs(note.ActualHeight - 300) < 1, "expandir volta à altura de antes");
        }
        finally { note.Destroy(); }

        var startsCollapsed = new NoteWindow(new NoteData
        {
            Id = Guid.NewGuid().ToString("N"), Left = -20000, Top = -20000, Width = 280, Height = 300, Collapsed = true,
            Content = NoteXaml("Abre recolhida"),
        });
        startsCollapsed.Show();
        try
        {
            startsCollapsed.UpdateLayout();
            double dpi = VisualTreeHelper.GetDpi(startsCollapsed).DpiScaleY;
            Check(WindowRect(startsCollapsed).Height / dpi <= 32, "nota salva recolhida já abre só com a faixa");
        }
        finally { startsCollapsed.Destroy(); }
    }

    static bool HasStyle(ResourceDictionary d, Type type) =>
        d.Contains(type) || d.MergedDictionaries.Any(m => HasStyle(m, type));

    static void ThemeFollowsWindows()
    {
        Console.WriteLine("Tema do Windows");
        foreach (var variant in new[] { "Light", "Dark" })
        {
            var dict = new ResourceDictionary { Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{variant}.xaml") };
            Check(HasStyle(dict, typeof(ContextMenu)) && HasStyle(dict, typeof(MenuItem)) && HasStyle(dict, typeof(ComboBox)),
                $"Fluent.{variant} traz os estilos dos menus e controles");
        }
        App.Instance.ApplySystemTheme(force: true);
        bool dark = Native.IsSystemDark();
        var fluent = App.Instance.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source?.OriginalString.Contains("PresentationFramework.Fluent") == true);
        Check(fluent?.Source?.OriginalString.EndsWith(dark ? "Fluent.Dark.xaml" : "Fluent.Light.xaml") == true,
            $"app usa o estilo {(dark ? "escuro" : "claro")}, como o Windows agora");
        Check(App.Instance.Resources.MergedDictionaries.Count(d => d.Source?.OriginalString.Contains("PresentationFramework.Fluent") == true) == 1,
            "trocar o tema não duplica o estilo");

        var auto = Themes.Resolve(new NoteData { Theme = Themes.AutoName });
        Check(ColorUtil.IsDark(auto.Background) == dark, "nota \"Automático\" fica clara/escura como o Windows");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    /// <summary>Tamanho real da janela no Windows (pixels físicos).</summary>
    static Rect WindowRect(Window window)
    {
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(window).Handle, out var r);
        return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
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

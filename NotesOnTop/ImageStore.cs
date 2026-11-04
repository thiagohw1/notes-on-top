using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotesOnTop;

/// <summary>
/// Imagens das notas: cada uma é um arquivo em %AppData%\NotesOnTop\images\{nota}\, e a nota guarda
/// só a referência "{nota}/{arquivo}". Ao salvar, a imagem é reduzida e compactada:
/// - lado maior limitado a <see cref="MaxSide"/> px (o maior ganho de tamanho);
/// - prints, desenhos e imagens com transparência → PNG (sem perda, texto continua nítido);
/// - fotos → JPEG qualidade <see cref="JpegQuality"/> (ou PNG, se este ficar menor);
/// - metadados (EXIF, GPS) são descartados; a rotação da foto é aplicada antes.
/// </summary>
static class ImageStore
{
    public const int MaxSide = 1600;
    const int JpegQuality = 85;

    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic" };

    public static string Root => Path.Combine(Storage.Root, "images");

    public static string FullPath(string source) =>
        Path.Combine(Root, source.Replace('/', Path.DirectorySeparatorChar));

    public static bool IsImageFile(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    // ---------- entrada ----------

    /// <summary>Abre um arquivo de imagem aplicando a rotação gravada pela câmera (EXIF).</summary>
    public static BitmapSource LoadFile(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        int orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort o)
                orientation = o;
        }
        catch { }
        double angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        return angle == 0 ? frame : new TransformedBitmap(frame, new RotateTransform(angle));
    }

    /// <summary>Imagem da área de transferência: PNG (prints, navegador), arquivos copiados ou bitmap.</summary>
    public static List<BitmapSource> FromData(IDataObject data)
    {
        var result = new List<BitmapSource>();
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var file in files.Where(IsImageFile))
                    try { result.Add(LoadFile(file)); } catch (Exception ex) { Log.Error($"Imagem ilegível: {file}", ex); }
                return result;
            }
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream png)
            {
                result.Add(BitmapDecoder.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]);
                return result;
            }
            if (data.GetDataPresent(DataFormats.Dib) && data.GetData(DataFormats.Dib) is MemoryStream dib && FromDib(dib.ToArray()) is { } fromDib)
            {
                result.Add(fromDib);
                return result;
            }
            if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
                result.Add(bitmap);
        }
        catch (Exception ex) { Log.Error("Falha ao ler imagem da área de transferência", ex); }
        return result;
    }

    /// <summary>Formatos que indicam imagem na área de transferência.</summary>
    public static bool HasImage(IDataObject data) =>
        (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Any(IsImageFile))
        || data.GetDataPresent("PNG") || data.GetDataPresent(DataFormats.Dib) || data.GetDataPresent(DataFormats.Bitmap);

    /// <summary>
    /// DIB (bitmap sem cabeçalho de arquivo) → BMP decodificável. Prints guardados assim costumam vir
    /// com canal alfa zerado, por isso o resultado é tratado como opaco.
    /// </summary>
    static BitmapSource? FromDib(byte[] dib)
    {
        if (dib.Length < 40) return null;
        int headerSize = BitConverter.ToInt32(dib, 0);
        int bitCount = BitConverter.ToInt16(dib, 14);
        int compression = BitConverter.ToInt32(dib, 16);
        int colorsUsed = BitConverter.ToInt32(dib, 32);
        int palette = (colorsUsed == 0 && bitCount <= 8 ? 1 << bitCount : colorsUsed) * 4;
        if (compression == 3 && headerSize == 40) palette += 12; // máscaras BI_BITFIELDS
        int offset = 14 + headerSize + palette;

        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BitConverter.GetBytes(file.Length).CopyTo(file, 2);
        BitConverter.GetBytes(offset).CopyTo(file, 10);
        dib.CopyTo(file, 14);
        var frame = BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
    }

    // ---------- compressão ----------

    /// <summary>Reduz, compacta e grava a imagem. Retorna a referência "{nota}/{arquivo}".</summary>
    public static string Save(BitmapSource image, string noteId)
    {
        var (pixels, width, height) = Prepare(image);
        bool alpha = HasTransparency(pixels);
        var bgra = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);

        byte[] data;
        string ext;
        var png = Encode(new PngBitmapEncoder(), bgra);
        if (alpha || LooksLikeGraphic(pixels, width, height))
        {
            (data, ext) = (png, "png");
        }
        else
        {
            var jpg = Encode(new JpegBitmapEncoder { QualityLevel = JpegQuality }, new FormatConvertedBitmap(bgra, PixelFormats.Bgr24, null, 0));
            (data, ext) = png.Length <= jpg.Length ? (png, "png") : (jpg, "jpg");
        }

        var name = $"{Guid.NewGuid():N}.{ext}";
        var dir = Path.Combine(Root, noteId);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name), data);
        Log.Info($"Imagem {name}: {image.PixelWidth}x{image.PixelHeight} -> {width}x{height}, {data.Length / 1024} KB");
        return $"{noteId}/{name}";
    }

    /// <summary>Redimensiona (lado maior ≤ MaxSide) e devolve os pixels em BGRA 32 bits.</summary>
    static (byte[] Pixels, int Width, int Height) Prepare(BitmapSource image)
    {
        BitmapSource source = image;
        int longest = Math.Max(image.PixelWidth, image.PixelHeight);
        if (longest > MaxSide)
        {
            double scale = (double)MaxSide / longest;
            source = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        }
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);
        return (pixels, width, height);
    }

    static bool HasTransparency(byte[] bgra)
    {
        for (int i = 3; i < bgra.Length; i += 4)
            if (bgra[i] < 250) return true;
        return false;
    }

    /// <summary>
    /// Print/desenho x foto, por amostragem: prints têm áreas lisas (muitos vizinhos idênticos)
    /// e poucas cores distintas; fotos têm ruído e milhares de tons.
    /// </summary>
    static bool LooksLikeGraphic(byte[] bgra, int width, int height)
    {
        int step = Math.Max(1, (int)Math.Sqrt((double)width * height / 20000));
        var colors = new HashSet<int>();
        int samples = 0, flat = 0;
        for (int y = 0; y < height; y += step)
        {
            for (int x = 0; x + 1 < width; x += step)
            {
                int i = (y * width + x) * 4;
                int color = BitConverter.ToInt32(bgra, i) & 0xFFFFFF;
                int right = BitConverter.ToInt32(bgra, i + 4) & 0xFFFFFF;
                colors.Add(color);
                if (color == right) flat++;
                samples++;
            }
        }
        if (samples == 0) return true;
        return (double)flat / samples > 0.45 || (double)colors.Count / samples < 0.15;
    }

    static byte[] Encode(BitmapEncoder encoder, BitmapSource source)
    {
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // ---------- leitura para exibição ----------

    /// <summary>Tamanho original em pixels, lendo só o cabeçalho do arquivo.</summary>
    public static (int Width, int Height) PixelSize(string source)
    {
        using var stream = File.OpenRead(FullPath(source));
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    /// <summary>Carrega a imagem sem travar o arquivo; com decodeWidth &gt; 0 decodifica já reduzida (menos memória).</summary>
    public static BitmapImage Load(string source, int decodeWidth = 0)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        // sem cache por endereço: depois de editar, o mesmo arquivo precisa ser lido de novo
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.UriSource = new Uri(FullPath(source));
        if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // ---------- edição (desenhos) ----------
    // Para "abc.png" exibido na nota: "abc.orig.png" guarda a imagem sem desenhos (criado na
    // primeira edição) e "abc.json" guarda os desenhos. A versão exibida é sempre gerada a partir
    // do original + desenhos numa única compressão, então editar várias vezes não degrada a imagem.

    public static string OriginalPath(string source)
    {
        var full = FullPath(source);
        return Path.Combine(Path.GetDirectoryName(full)!, Path.GetFileNameWithoutExtension(full) + ".orig" + Path.GetExtension(full));
    }

    public static string AnnotationsPath(string source) => Path.ChangeExtension(FullPath(source), ".json");

    /// <summary>Imagem base para editar: o original sem desenhos, se já existir.</summary>
    public static BitmapSource LoadOriginal(string source)
    {
        var path = File.Exists(OriginalPath(source)) ? OriginalPath(source) : FullPath(source);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static List<Annotation> LoadAnnotations(string source)
    {
        try
        {
            var path = AnnotationsPath(source);
            if (File.Exists(path))
                return System.Text.Json.JsonSerializer.Deserialize<List<Annotation>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) { Log.Error($"Desenhos ilegíveis em {source}", ex); }
        return new();
    }

    /// <summary>
    /// Grava o resultado do editor. <paramref name="baseChanged"/>: houve recorte/rotação.
    /// Sem desenhos, a imagem exibida passa a ser a própria base e os arquivos extras são apagados.
    /// </summary>
    public static void SaveEdit(string source, BitmapSource baseImage, bool baseChanged, List<Annotation> items)
    {
        var full = FullPath(source);
        var original = OriginalPath(source);
        var annotations = AnnotationsPath(source);
        bool png = Path.GetExtension(full).Equals(".png", StringComparison.OrdinalIgnoreCase);
        BitmapEncoder NewEncoder(int jpegQuality) => png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = jpegQuality };
        BitmapSource ForEncoder(BitmapSource b) => png ? b : new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0);

        if (items.Count == 0)
        {
            if (baseChanged) WriteAtomic(full, Encode(NewEncoder(90), ForEncoder(baseImage)));
            else if (File.Exists(original)) File.Copy(original, full, true);
            if (File.Exists(original)) File.Delete(original);
            if (File.Exists(annotations)) File.Delete(annotations);
            return;
        }

        if (baseChanged) WriteAtomic(original, Encode(NewEncoder(92), ForEncoder(baseImage)));
        else if (!File.Exists(original)) File.Copy(full, original);
        WriteAtomic(annotations, System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(items)));
        var composed = AnnotationRenderer.Compose(baseImage, items);
        WriteAtomic(full, Encode(NewEncoder(90), ForEncoder(composed)));
        Log.Info($"Imagem {Path.GetFileName(full)} editada: {items.Count} desenho(s), {new FileInfo(full).Length / 1024} KB");
    }

    static void WriteAtomic(string path, byte[] data)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }

    // ---------- limpeza ----------

    static readonly Regex SourceAttribute = new(@"NoteImage\b[^>]*?\sSource=""([^""]+)""", RegexOptions.Compiled);

    /// <summary>
    /// Na inicialização: apaga imagens que nenhuma nota usa mais (removidas do texto) e pastas de
    /// notas que não existem. Feito só ao abrir o app, para o Desfazer da sessão nunca perder imagem.
    /// </summary>
    public static void Cleanup(IEnumerable<NoteData> notes)
    {
        if (!Directory.Exists(Root)) return;
        try
        {
            var noteIds = new HashSet<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var note in notes)
            {
                noteIds.Add(note.Id);
                foreach (Match m in SourceAttribute.Matches(note.Content))
                    used.Add(Stem(FullPath(m.Groups[1].Value)));
            }
            int removed = 0;
            foreach (var dir in Directory.GetDirectories(Root))
            {
                if (!noteIds.Contains(Path.GetFileName(dir)))
                {
                    Directory.Delete(dir, true);
                    removed++;
                    continue;
                }
                // abc.png, abc.orig.png e abc.json pertencem à mesma imagem
                foreach (var file in Directory.GetFiles(dir).Where(f => !used.Contains(Stem(f))))
                {
                    File.Delete(file);
                    removed++;
                }
            }
            if (removed > 0) Log.Info($"Limpeza de imagens: {removed} item(ns) sem uso removido(s)");
        }
        catch (Exception ex) { Log.Error("Falha na limpeza de imagens", ex); }
    }

    /// <summary>Caminho sem nada a partir do primeiro ponto do nome: identifica a imagem e seus arquivos extras.</summary>
    static string Stem(string path)
    {
        var name = Path.GetFileName(path);
        int dot = name.IndexOf('.');
        return Path.Combine(Path.GetDirectoryName(path)!, dot < 0 ? name : name[..dot]);
    }

    /// <summary>Leva as imagens de uma nota excluída para a lixeira.</summary>
    public static void MoveToTrash(string noteId, string trashDir, string stamp)
    {
        var dir = Path.Combine(Root, noteId);
        if (!Directory.Exists(dir)) return;
        var target = Path.Combine(trashDir, "images", $"{noteId}_{stamp}");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(dir, target);
    }
}

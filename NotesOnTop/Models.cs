using System;

namespace NotesOnTop;

public sealed class NoteData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 280;
    public double Height { get; set; } = 260;
    public bool Topmost { get; set; }
    /// <summary>Nota fechada pelo usuário: continua salva, mas só volta pelo menu da bandeja.</summary>
    public bool Closed { get; set; }
    /// <summary>Recolhida: só a faixa do topo com o título aparece (Height guarda a altura aberta).</summary>
    public bool Collapsed { get; set; }
    public string Theme { get; set; } = "Amarelo";
    /// <summary>Cor de fundo personalizada (#RRGGBB). Quando definida, substitui o tema.</summary>
    public string? CustomBackground { get; set; }
    public string FontFamily { get; set; } = "Segoe UI";
    public double FontSize { get; set; } = 14;
    /// <summary>FlowDocument serializado em XAML.</summary>
    public string Content { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;

    /// <summary>Primeira linha com texto, lida direto do XAML salvo (sem criar a janela da nota).</summary>
    public string DisplayTitle() => NoteText.Title(NoteText.FromXaml(Content));
}

public sealed class AppSettings
{
    public string DefaultTheme { get; set; } = "Amarelo";
    public string DefaultFontFamily { get; set; } = "Segoe UI";
    public double DefaultFontSize { get; set; } = 14;
    public bool DefaultTopmost { get; set; }
    public double DefaultWidth { get; set; } = 280;
    public double DefaultHeight { get; set; } = 260;
    /// <summary>Atalho global para criar nota (ex.: "Ctrl+Alt+N"); vazio desativa.</summary>
    public string NewNoteHotkey { get; set; } = "Ctrl+Alt+N";
    /// <summary>Atalho global para esconder/trazer todas as notas; vazio desativa.</summary>
    public string ToggleNotesHotkey { get; set; } = "Ctrl+Alt+M";
    /// <summary>Atalho global para a janela "Todas as notas"; vazio desativa.</summary>
    public string SearchNotesHotkey { get; set; } = "Ctrl+Alt+F";
    /// <summary>Onde o duplo clique na imagem abre o desenho: <see cref="ImageEditModes"/>.</summary>
    public string ImageEditMode { get; set; } = ImageEditModes.Window;
}

public static class ImageEditModes
{
    public const string Window = "window";
    public const string Inline = "inline";
}

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotesOnTop;

public partial class NoteWindow : Window
{
    const string PinGlyph = "";
    const string PinnedGlyph = "";

    public NoteData Data { get; }
    public NoteEditor Ed { get; }

    readonly DispatcherTimer _saveTimer;
    readonly ContextMenu _menu = new();
    bool _ready, _deleted, _barHover;
    Brush _themeForeground = Brushes.Black;
    Brush _barHoverBrush = Brushes.Transparent;
    Color _borderColor;

    public NoteWindow(NoteData data)
    {
        InitializeComponent();
        Data = data;

        Width = data.Width;
        Height = data.Height;
        Left = data.Left;
        Top = data.Top;
        Topmost = data.Topmost;
        EnsureOnScreen();

        LoadContent();
        ApplyTheme();
        ApplyNoteFont();
        UpdateBar();

        Ed = new NoteEditor(Editor, () => _themeForeground);
        Editor.ContextMenu = _menu;
        Editor.ContextMenuOpening += (_, _) => NoteMenu.Populate(_menu, this);

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) => SaveNow();
        Editor.TextChanged += (_, _) => MarkDirty();
        LocationChanged += (_, _) => MarkDirty();
        SizeChanged += (_, _) => MarkDirty();
        StateChanged += (_, _) => { if (WindowState != WindowState.Normal) WindowState = WindowState.Normal; };
        SourceInitialized += (_, _) =>
        {
            Native.SetRoundedCorners(this);
            Native.SetBorderColor(this, _borderColor);
        };
        PreviewKeyDown += OnWindowKeyDown;
        Closing += OnClosing;
        _ready = true;
    }

    // ---------- conteúdo e persistência ----------

    void LoadContent()
    {
        if (string.IsNullOrWhiteSpace(Data.Content)) return;
        try
        {
            if (XamlReader.Parse(Data.Content) is FlowDocument doc) Editor.Document = doc;
        }
        catch (Exception ex)
        {
            Log.Error($"Conteúdo inválido na nota {Data.Id}", ex);
        }
    }

    void MarkDirty()
    {
        if (!_ready || _deleted) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        _saveTimer?.Stop();
        if (_deleted) return;
        try
        {
            if (WindowState == WindowState.Normal)
            {
                Data.Left = Left;
                Data.Top = Top;
                Data.Width = Width;
                Data.Height = Height;
            }
            Data.Topmost = Topmost;
            Data.Content = XamlWriter.Save(Editor.Document);
            Data.Modified = DateTime.Now;
            Storage.SaveNote(Data);
        }
        catch (Exception ex)
        {
            Log.Error($"Falha ao salvar nota {Data.Id}", ex);
        }
    }

    public void SetWelcomeContent()
    {
        var blocks = Editor.Document.Blocks;
        blocks.Clear();
        blocks.Add(new Paragraph(new Run("Bem-vindo ao Notes on Top!") { FontWeight = FontWeights.Bold }));
        foreach (var line in new[]
        {
            "Botão direito: formatar texto, cor da nota e sempre visível",
            "Digite [] para criar uma checklist",
            "Digite 1. e espaço para uma lista numerada",
            "Arraste pela faixa de cima para mover",
        })
        {
            blocks.Add(new Paragraph(new Run($"{NoteEditor.Unchecked} {line}")));
        }
        SaveNow();
    }

    public bool IsEmpty =>
        new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd).Text.Trim().Length == 0;

    // ---------- aparência ----------

    public void ApplyTheme()
    {
        var (bg, fg) = Themes.Resolve(Data);
        var accent = ColorUtil.IsDark(bg) ? Colors.White : Colors.Black;

        Background = Frozen(bg);
        _themeForeground = Frozen(fg);
        Editor.Foreground = _themeForeground;
        Editor.Document.Foreground = _themeForeground;
        Editor.CaretBrush = _themeForeground;
        PinIcon.Foreground = _themeForeground;
        Grip.Background = Frozen(ColorUtil.Mix(bg, accent, 0.3));
        _barHoverBrush = Frozen(ColorUtil.Mix(bg, accent, 0.05));
        _borderColor = ColorUtil.Mix(bg, accent, 0.18);
        Native.SetBorderColor(this, _borderColor);
        UpdateBar();
    }

    void ApplyNoteFont()
    {
        var family = new FontFamily(Data.FontFamily);
        Editor.FontFamily = family;
        Editor.FontSize = Data.FontSize;
        Editor.Document.FontFamily = family;
        Editor.Document.FontSize = Data.FontSize;
        Editor.Document.PagePadding = new Thickness(0);
        Editor.Document.TextAlignment = TextAlignment.Left;
    }

    static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    void UpdateBar()
    {
        DragBar.Background = _barHover ? _barHoverBrush : Brushes.Transparent;
        Grip.Opacity = _barHover ? 1 : 0;
        PinIcon.Text = Topmost ? PinnedGlyph : PinGlyph;
        PinIcon.Opacity = Topmost ? 0.75 : _barHover ? 0.4 : 0;
    }

    public void SetTheme(string name)
    {
        Data.Theme = name;
        Data.CustomBackground = null;
        ApplyTheme();
        MarkDirty();
    }

    public void SetCustomBackground(Color color)
    {
        Data.CustomBackground = ColorUtil.ToHex(color);
        ApplyTheme();
        MarkDirty();
    }

    public void SetNoteFont(string family)
    {
        Data.FontFamily = family;
        ApplyNoteFont();
        MarkDirty();
    }

    public void SetNoteFontSize(double size)
    {
        Data.FontSize = size;
        ApplyNoteFont();
        MarkDirty();
    }

    public void ToggleTopmost()
    {
        Topmost = !Topmost;
        Data.Topmost = Topmost;
        UpdateBar();
        MarkDirty();
    }

    public void UseAsDefaults()
    {
        var s = App.Instance.Settings;
        s.DefaultTheme = Data.Theme;
        s.DefaultFontFamily = Data.FontFamily;
        s.DefaultFontSize = Data.FontSize;
        s.DefaultTopmost = Topmost;
        s.DefaultWidth = Width;
        s.DefaultHeight = Height;
        App.Instance.SaveSettings();
    }

    // ---------- janela ----------

    public void FocusEditor()
    {
        Activate();
        Editor.Focus();
        Editor.CaretPosition = Editor.Document.ContentEnd;
    }

    public void RequestDelete()
    {
        if (!IsEmpty && MessageBox.Show(this, "Excluir esta nota?", "Notes on Top",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        App.Instance.DeleteNote(this);
    }

    public void CloseForDelete()
    {
        _deleted = true;
        _saveTimer.Stop();
        Close();
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_deleted && !App.Instance.IsQuitting)
        {
            // Alt+F4 apenas oculta; "Mostrar todas as notas" traz de volta.
            e.Cancel = true;
            SaveNow();
            Hide();
        }
    }

    void EnsureOnScreen()
    {
        double l = SystemParameters.VirtualScreenLeft, t = SystemParameters.VirtualScreenTop;
        double r = l + SystemParameters.VirtualScreenWidth, b = t + SystemParameters.VirtualScreenHeight;
        if (double.IsNaN(Left) || double.IsNaN(Top) || Left > r - 40 || Left + Width < l + 40 || Top < t - 4 || Top > b - 30)
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - Width) / 2;
            Top = area.Top + (area.Height - Height) / 2;
        }
    }

    void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.N) { App.Instance.NewNote(); e.Handled = true; }
        else if (e.Key == Key.T) { ToggleTopmost(); e.Handled = true; }
    }

    void DragBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    void DragBar_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        NoteMenu.Populate(_menu, this);
        _menu.PlacementTarget = DragBar;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
        e.Handled = true;
    }

    void DragBar_MouseEnter(object sender, MouseEventArgs e) { _barHover = true; UpdateBar(); }
    void DragBar_MouseLeave(object sender, MouseEventArgs e) { _barHover = false; UpdateBar(); }

    void PinIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ToggleTopmost();
        e.Handled = true;
    }
}

using System;
using System.ComponentModel;
using System.Linq;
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
    const string CheckGlyph = "";

    public NoteData Data { get; }
    public NoteEditor Ed { get; }

    readonly DispatcherTimer _saveTimer;
    readonly ContextMenu _menu = new();
    bool _ready, _destroyed, _barHover, _windowHover, _syncingSettings;
    DateTime _settingsClosedAt;
    Brush _themeForeground = Brushes.Black;
    Brush _barHoverBrush = Brushes.Transparent;
    Color _borderColor;

    public NoteWindow(NoteData data)
    {
        var tag = $"nota {data.Id[..8]}";
        App.Trace($"{tag}: criando janela");
        InitializeComponent();
        Data = data;

        Width = data.Width;
        Height = data.Height;
        Left = data.Left;
        Top = data.Top;
        Topmost = data.Topmost;
        EnsureOnScreen();

        App.Trace($"{tag}: carregando conteúdo");
        LoadContent();
        App.Trace($"{tag}: aplicando tema e fonte");
        ApplyTheme();
        ApplyNoteFont();
        UpdatePlaceholder();
        UpdateBar();
        SettingsPopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) => new[]
        {
            // borda direita do cartão alinhada à engrenagem (o cartão tem 12px de margem para a sombra)
            new CustomPopupPlacement(new Point(targetSize.Width - popupSize.Width + 12, targetSize.Height - 8), PopupPrimaryAxis.Horizontal),
        };

        App.Trace($"{tag}: editor");
        Ed = new NoteEditor(Editor, () => _themeForeground, data.Id, MarkDirty);
        Ed.AutoLinkDocument();
        if (data.Collapsed) ApplyCollapsed();
        // o ContextMenu herda a fonte do editor; mantém o menu sempre na fonte do sistema
        _menu.FontFamily = SystemFonts.MessageFontFamily;
        _menu.FontSize = 14;
        _menu.FontStyle = FontStyles.Normal;
        _menu.FontWeight = FontWeights.Normal;
        Editor.ContextMenu = _menu;
        Editor.ContextMenuOpening += (_, _) => NoteMenu.Populate(_menu, this);

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) => SaveNow();
        Editor.TextChanged += (_, _) => { UpdatePlaceholder(); MarkDirty(); };
        LocationChanged += (_, _) => MarkDirty();
        SizeChanged += (_, _) => MarkDirty();
        StateChanged += (_, _) => { if (WindowState != WindowState.Normal) WindowState = WindowState.Normal; };
        SourceInitialized += (_, _) =>
        {
            App.Trace($"{tag}: moldura da janela (DWM)");
            Native.SetupNoteFrame(this);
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
        if (!_ready || _destroyed) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        _saveTimer?.Stop();
        if (_destroyed) return;
        try
        {
            if (WindowState == WindowState.Normal)
            {
                Data.Left = Left;
                Data.Top = Top;
                Data.Width = Width;
                if (!Data.Collapsed) Data.Height = Height; // recolhida: Height guarda a altura aberta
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
            "Selecione um texto e clique com o botão direito para formatar",
            "Engrenagem no topo: cor, fonte e tamanho da nota",
            "Alfinete no topo: deixar sempre visível",
            "Digite [] para checklist, 1. para lista numerada",
            "Arraste pela faixa de cima para mover",
        })
        {
            blocks.Add(new Paragraph(new Run($"{NoteEditor.Unchecked} {line}")));
        }
        SaveNow();
    }

    /// <summary>Sem texto e sem imagens (fechar uma nota vazia a descarta).</summary>
    public bool IsEmpty =>
        new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd).Text.Trim().Length == 0 && !Ed.HasImages;

    /// <summary>Roda a cada tecla: olha só a estrutura do documento, sem ler o texto todo.</summary>
    void UpdatePlaceholder()
    {
        var blocks = Editor.Document.Blocks;
        bool empty = blocks.Count == 0
            || (blocks.Count == 1 && blocks.FirstBlock is Paragraph p && p.Inlines.All(i => i is Run { Text.Length: 0 }));
        Placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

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
        Placeholder.Foreground = _themeForeground;
        Editor.Resources["NoteLinkBrush"] = Frozen(ColorUtil.IsDark(bg) ? Color.FromRgb(0x8A, 0xC4, 0xFF) : Color.FromRgb(0x0B, 0x57, 0xD0));
        NewButton.Foreground = PinButton.Foreground = SettingsButton.Foreground = CloseButton.Foreground =
            CollapseButton.Foreground = BarTitle.Foreground = _themeForeground;
        Grip.Background = Frozen(ColorUtil.Mix(bg, accent, 0.3));
        _barHoverBrush = Frozen(ColorUtil.Mix(bg, accent, 0.04));
        _borderColor = ColorUtil.Mix(bg, accent, 0.18);
        Native.SetBorderColor(this, _borderColor);
        UpdateBar();
        UpdateSwatchSelection();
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
        Placeholder.FontFamily = family;
        Placeholder.FontSize = Data.FontSize;
    }

    static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    /// <summary>Ícones da faixa só aparecem com o mouse sobre a nota; o alfinete fica visível enquanto fixada.</summary>
    void UpdateBar()
    {
        bool showIcons = _windowHover || SettingsPopup.IsOpen;
        DragBar.Background = _barHover ? _barHoverBrush : Brushes.Transparent;
        Grip.Opacity = _barHover ? 1 : 0;
        NewButton.Opacity = SettingsButton.Opacity = CloseButton.Opacity = CollapseButton.Opacity = showIcons ? 0.7 : 0;
        // recolhida: o título dá lugar aos ícones quando o mouse passa
        BarTitle.Opacity = showIcons ? 0.35 : 0.9;
        PinButton.Content = Topmost ? PinnedGlyph : PinGlyph;
        PinButton.Opacity = Topmost || showIcons ? 0.7 : 0;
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
        TopmostBox.IsChecked = Topmost;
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

    // ---------- painel de configurações ----------

    /// <summary>Monta as amostras de cor e a lista de fontes na primeira abertura do painel.</summary>
    void EnsureSettingsPanel()
    {
        if (ColorSwatches.Children.Count > 0) return;

        foreach (var theme in Themes.All)
        {
            var name = theme.Name;
            var swatch = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Width = 30,
                Height = 30,
                Background = Themes.SwatchBrush(theme),
                Foreground = theme.IsAuto ? Frozen(Color.FromRgb(0x1E, 0x88, 0xE5)) : Frozen(theme.Foreground),
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 11,
                ToolTip = theme.IsAuto ? "Automático (claro ou escuro, como o Windows)" : name,
                Tag = name,
            };
            swatch.Click += (_, _) => SetTheme(name);
            ColorSwatches.Children.Add(swatch);
        }

        var custom = new Button
        {
            Style = (Style)FindResource("SwatchButton"),
            Width = 30,
            Height = 30,
            Background = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0xFF, 0x8A, 0x80), 0), new(Color.FromRgb(0xFF, 0xE0, 0x82), 0.35),
                    new(Color.FromRgb(0x80, 0xD8, 0xFF), 0.7), new(Color.FromRgb(0xB3, 0x88, 0xFF), 1),
                }, 45),
            Foreground = Brushes.Black,
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 11,
            ToolTip = "Cor personalizada…",
            Tag = "custom",
        };
        custom.Click += (_, _) =>
        {
            SettingsPopup.IsOpen = false;
            Dispatcher.BeginInvoke(() =>
            {
                if (ColorPicker.TryPick(this, Themes.Resolve(Data).Background, out var c)) SetCustomBackground(c);
            }, DispatcherPriority.Background);
        };
        ColorSwatches.Children.Add(custom);

        foreach (var family in NoteMenu.Fonts)
            FontBox.Items.Add(new ComboBoxItem { Content = family, FontFamily = new FontFamily(family), Tag = family });

        UpdateSwatchSelection();
    }

    void UpdateSwatchSelection()
    {
        if (ColorSwatches == null) return;
        foreach (var child in ColorSwatches.Children)
        {
            if (child is not Button b) continue;
            bool selected = (string)b.Tag == "custom"
                ? Data.CustomBackground != null
                : Data.CustomBackground == null && (string)b.Tag == Data.Theme;
            b.Content = selected ? CheckGlyph : null;
        }
    }

    public void OpenSettings()
    {
        Activate();
        EnsureSettingsPanel();
        SettingsPopup.IsOpen = true;
    }

    void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        // o clique que fecha o painel (StaysOpen=False) não deve reabri-lo
        if ((DateTime.Now - _settingsClosedAt).TotalMilliseconds < 250) return;
        EnsureSettingsPanel();
        SettingsPopup.IsOpen = true;
    }

    void SettingsPopup_Opened(object? sender, EventArgs e)
    {
        bool dark = Native.IsSystemDark();
        SettingsCard.Background = Frozen(dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xFB, 0xFB, 0xFB));
        SettingsCard.BorderBrush = Frozen(dark ? Color.FromRgb(0x40, 0x40, 0x40) : Color.FromRgb(0xE3, 0xE3, 0xE3));
        TextElement.SetForeground(SettingsCard, Frozen(dark ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x1B, 0x1B, 0x1B)));

        _syncingSettings = true;
        foreach (ComboBoxItem item in FontBox.Items)
            if ((string)item.Tag == Data.FontFamily) FontBox.SelectedItem = item;
        SizeSlider.Value = Data.FontSize;
        SizeValue.Text = $"{Data.FontSize:0.#}";
        TopmostBox.IsChecked = Topmost;
        foreach (ComboBoxItem item in ImageEditModeBox.Items)
            if ((string)item.Tag == App.Instance.Settings.ImageEditMode) ImageEditModeBox.SelectedItem = item;
        DefaultsLabel.Text = "Definir como padrão";
        UpdateSwatchSelection();
        _syncingSettings = false;
        UpdateBar();
    }

    void SettingsPopup_Closed(object? sender, EventArgs e)
    {
        _settingsClosedAt = DateTime.Now;
        UpdateBar();
    }

    void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && !_syncingSettings && FontBox.SelectedItem is ComboBoxItem { Tag: string family }) SetNoteFont(family);
    }

    void SizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SizeValue == null) return;
        SizeValue.Text = $"{e.NewValue:0.#}";
        if (_ready && !_syncingSettings) SetNoteFontSize(e.NewValue);
    }

    void ImageEditModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncingSettings || ImageEditModeBox.SelectedItem is not ComboBoxItem { Tag: string mode }) return;
        App.Instance.Settings.ImageEditMode = mode;
        App.Instance.SaveSettings();
    }

    void TopmostBox_Click(object sender, RoutedEventArgs e)
    {
        if (TopmostBox.IsChecked != Topmost) ToggleTopmost();
    }

    void UseAsDefaults_Click(object sender, RoutedEventArgs e)
    {
        UseAsDefaults();
        DefaultsLabel.Text = "✓ Padrão salvo";
    }

    void DeleteNote_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        Dispatcher.BeginInvoke(RequestDelete, DispatcherPriority.Background);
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

    /// <summary>Destrói a janela de vez (nota excluída ou fechada); os dados ficam com o App.</summary>
    public void Destroy()
    {
        _destroyed = true;
        _saveTimer.Stop();
        Close();
    }

    /// <summary>Fecha a nota: ela continua salva e volta por "Notas fechadas" na bandeja.</summary>
    public void CloseNote()
    {
        if (_destroyed) return;
        SettingsPopup.IsOpen = false;
        App.Instance.CloseNote(this);
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_destroyed || App.Instance.IsQuitting) return;
        // Alt+F4 = fechar nota (não encerra o app); feito fora do evento para poder excluir a janela
        e.Cancel = true;
        Dispatcher.BeginInvoke(CloseNote);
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

    // ---------- edição de imagem direto na nota ----------

    InlineImageEditor? _inline;

    public void BeginInlineEdit(NoteImage image)
    {
        if (_inline != null) return;
        SettingsPopup.IsOpen = false;
        UpdateLayout();
        _inline = new InlineImageEditor(this, image, InlineLayer, saved =>
        {
            _inline = null;
            if (saved) Ed.ReloadImage(image.Source);
            Editor.Focus();
        });
    }

    void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (_inline != null) { _inline.HandleKey(e); return; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.N) { App.Instance.NewNote(); e.Handled = true; }
        else if (e.Key == Key.T) { ToggleTopmost(); e.Handled = true; }
        else if (e.Key == Key.K && (Ed.LinkAtCaret != null || Ed.CanInsertLink))
        {
            NoteMenu.AskLink(this, Ed.LinkAtCaret is { } link ? NoteEditor.AddressOf(link) : "");
            e.Handled = true;
        }
        else if (e.Key == Key.W) { CloseNote(); e.Handled = true; }
    }

    void Window_MouseEnter(object sender, MouseEventArgs e) { _windowHover = true; UpdateBar(); }
    void Window_MouseLeave(object sender, MouseEventArgs e) { _windowHover = false; UpdateBar(); }

    void DragBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            SetCollapsed(!Data.Collapsed);
            e.Handled = true;
            return;
        }
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    // ---------- recolher ----------

    const double CollapsedHeight = 28;
    const double ExpandedMinHeight = 100;

    public bool IsCollapsed => Data.Collapsed;

    public string PlainText => new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd).Text;

    /// <summary>Recolhida, a nota vira só a faixa do topo com o título; a altura aberta fica guardada.</summary>
    public void SetCollapsed(bool collapsed)
    {
        if (collapsed == Data.Collapsed) return;
        if (collapsed && WindowState == WindowState.Normal) Data.Height = Height;
        Data.Collapsed = collapsed;
        ApplyCollapsed();
        MarkDirty();
    }

    void ApplyCollapsed()
    {
        bool collapsed = Data.Collapsed;
        Editor.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        if (collapsed) Placeholder.Visibility = Visibility.Collapsed;
        else UpdatePlaceholder();
        BarTitle.Text = collapsed ? NoteText.Title(PlainText) : "";
        BarTitle.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        // Ordem importa: o limite mínimo precisa cair ANTES da altura mudar; senão o Windows
        // mantém a janela com a altura mínima antiga e sobra uma faixa preta sem pintura.
        if (collapsed)
        {
            MinHeight = CollapsedHeight;
            MaxHeight = CollapsedHeight;
            Height = CollapsedHeight;
        }
        else
        {
            MaxHeight = double.PositiveInfinity;
            MinHeight = ExpandedMinHeight;
            Height = Math.Max(ExpandedMinHeight, Data.Height);
        }
        CollapseButton.Content = collapsed ? "" : "";
        CollapseButton.ToolTip = collapsed ? "Expandir nota (duplo clique na faixa)" : "Recolher nota (duplo clique na faixa)";
        UpdateBar();
    }

    void CollapseButton_Click(object sender, RoutedEventArgs e) => SetCollapsed(!Data.Collapsed);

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

    void NewButton_Click(object sender, RoutedEventArgs e) => App.Instance.NewNote();
    void PinButton_Click(object sender, RoutedEventArgs e) => ToggleTopmost();
    void CloseButton_Click(object sender, RoutedEventArgs e) => CloseNote();
}

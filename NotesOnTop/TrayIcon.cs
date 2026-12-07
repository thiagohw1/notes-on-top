using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace NotesOnTop;

/// <summary>Ícone da bandeja. Clique: mostra as notas. Duplo clique: nova nota. Botão direito: menu.</summary>
sealed class TrayIcon : IDisposable
{
    readonly App _app;
    readonly WF.NotifyIcon _icon;
    readonly WF.ContextMenuStrip _menu = new();
    // criados uma vez: o menu é remontado a cada abertura e não pode recriar objetos GDI
    readonly SD.Font _boldFont;
    readonly SD.Image[] _themeSwatches;

    public TrayIcon(App app)
    {
        _app = app;
        _boldFont = new SD.Font(_menu.Font, SD.FontStyle.Bold);
        _themeSwatches = Themes.All.Select(Swatch).ToArray();
        _icon = new WF.NotifyIcon
        {
            Text = "Notes on Top",
            Icon = LoadIcon(),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _menu.Opening += (_, _) => Build();
        Build();
        _icon.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) _app.ShowAll(); };
        _icon.MouseDoubleClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) _app.NewNote(); };
    }

    public void ShowTip(string text) => _icon.ShowBalloonTip(4000, "Notes on Top", text, WF.ToolTipIcon.Info);

    static SD.Icon LoadIcon()
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
        using var stream = resource!.Stream;
        return new SD.Icon(stream, WF.SystemInformation.SmallIconSize);
    }

    /// <summary>Opções de atalho para cada ação (a letra muda: N nova nota, M mostrar/ocultar, F buscar).</summary>
    static (string Gesture, string Label)[] HotkeyOptions(char letter) => new[]
    {
        ($"Ctrl+Alt+{letter}", $"Ctrl+Alt+{letter} (recomendado)"),
        ($"Ctrl+Alt+Shift+{letter}", $"Ctrl+Alt+Shift+{letter}"),
        ($"Win+Shift+{letter}", $"Win+Shift+{letter}"),
        ("", "Desativado"),
    };

    WF.ToolStripMenuItem HotkeyMenu(string title, HotkeyAction action, char letter)
    {
        var current = _app.HotkeyFor(action);
        var menu = new WF.ToolStripMenuItem(title) { ShortcutKeyDisplayString = current };
        foreach (var (gesture, label) in HotkeyOptions(letter))
        {
            var g = gesture;
            menu.DropDownItems.Add(new WF.ToolStripMenuItem(label, null, (_, _) =>
            {
                if (!_app.SetHotkey(action, g))
                    ShowTip($"{g} já é usado por outro programa. Escolha outra combinação.");
            })
            { Checked = current == g });
        }
        return menu;
    }

    void Build()
    {
        var s = _app.Settings;
        _icon.Text = string.IsNullOrEmpty(s.NewNoteHotkey) ? "Notes on Top" : $"Notes on Top — {s.NewNoteHotkey} cria uma nota";
        foreach (var old in _menu.Items.Cast<WF.ToolStripItem>().ToList()) old.Dispose();
        _menu.Items.Clear();

        var newNote = new WF.ToolStripMenuItem("+ Nova nota", null, (_, _) => _app.NewNote())
        {
            ShortcutKeyDisplayString = s.NewNoteHotkey,
            Font = _boldFont,
        };
        _menu.Items.Add(newNote);
        _menu.Items.Add(new WF.ToolStripMenuItem("Todas as notas e busca…", null, (_, _) => _app.ShowManager())
        {
            ShortcutKeyDisplayString = s.SearchNotesHotkey,
        });
        _menu.Items.Add(new WF.ToolStripMenuItem("Mostrar / ocultar notas", null, (_, _) => _app.ToggleAllNotes())
        {
            ShortcutKeyDisplayString = s.ToggleNotesHotkey,
        });

        var closed = _app.ClosedNotes.ToList();
        var reopen = new WF.ToolStripMenuItem($"Notas fechadas ({closed.Count})") { Enabled = closed.Count > 0 };
        foreach (var note in closed)
        {
            var n = note;
            reopen.DropDownItems.Add(n.DisplayTitle(), null, (_, _) => _app.Reopen(n));
        }
        if (closed.Count > 1)
        {
            reopen.DropDownItems.Add(new WF.ToolStripSeparator());
            reopen.DropDownItems.Add("Reabrir todas", null, (_, _) => _app.ReopenAll());
        }
        _menu.Items.Add(reopen);
        _menu.Items.Add(new WF.ToolStripSeparator());

        var defaults = new WF.ToolStripMenuItem("Padrões para novas notas");

        var color = new WF.ToolStripMenuItem("Cor");
        for (int i = 0; i < Themes.All.Length; i++)
        {
            var name = Themes.All[i].Name;
            color.DropDownItems.Add(new WF.ToolStripMenuItem(name, _themeSwatches[i], (_, _) => { s.DefaultTheme = name; _app.SaveSettings(); })
            { Checked = s.DefaultTheme == name });
        }
        defaults.DropDownItems.Add(color);

        var font = new WF.ToolStripMenuItem("Fonte");
        foreach (var family in NoteMenu.Fonts)
        {
            var name = family;
            font.DropDownItems.Add(new WF.ToolStripMenuItem(name, null, (_, _) => { s.DefaultFontFamily = name; _app.SaveSettings(); })
            { Checked = s.DefaultFontFamily == name });
        }
        defaults.DropDownItems.Add(font);

        var size = new WF.ToolStripMenuItem("Tamanho da fonte");
        foreach (var value in NoteEditor.Sizes)
        {
            var v = value;
            size.DropDownItems.Add(new WF.ToolStripMenuItem(v.ToString(), null, (_, _) => { s.DefaultFontSize = v; _app.SaveSettings(); })
            { Checked = Math.Abs(s.DefaultFontSize - v) < 0.1 });
        }
        defaults.DropDownItems.Add(size);

        defaults.DropDownItems.Add(new WF.ToolStripMenuItem("Sempre visível", null, (_, _) => { s.DefaultTopmost = !s.DefaultTopmost; _app.SaveSettings(); })
        { Checked = s.DefaultTopmost });
        _menu.Items.Add(defaults);

        var hotkeys = new WF.ToolStripMenuItem("Atalhos");
        hotkeys.DropDownItems.Add(HotkeyMenu("Nova nota", HotkeyAction.NewNote, 'N'));
        hotkeys.DropDownItems.Add(HotkeyMenu("Mostrar / ocultar notas", HotkeyAction.ToggleNotes, 'M'));
        hotkeys.DropDownItems.Add(HotkeyMenu("Todas as notas e busca", HotkeyAction.SearchNotes, 'F'));
        _menu.Items.Add(hotkeys);

        var editMode = new WF.ToolStripMenuItem("Edição de imagens");
        foreach (var (mode, label) in new[] { (ImageEditModes.Window, "Em janela própria (maior)"), (ImageEditModes.Inline, "Direto na nota (rápido)") })
        {
            var m = mode;
            editMode.DropDownItems.Add(new WF.ToolStripMenuItem(label, null, (_, _) => { s.ImageEditMode = m; _app.SaveSettings(); })
            { Checked = s.ImageEditMode == m });
        }
        _menu.Items.Add(editMode);

        _menu.Items.Add(new WF.ToolStripMenuItem("Iniciar com o Windows", null, (_, _) => StartupManager.SetEnabled(!StartupManager.IsEnabled))
        { Checked = StartupManager.IsEnabled });
        _menu.Items.Add("Abrir pasta das notas", null, (_, _) => Process.Start("explorer.exe", Storage.Root));
        _menu.Items.Add(new WF.ToolStripSeparator());
        _menu.Items.Add("Sair", null, (_, _) => _app.Quit());
    }

    /// <summary>Quadradinho da cor; o tema automático fica metade claro, metade escuro.</summary>
    static SD.Image Swatch(NoteTheme theme)
    {
        var bmp = new SD.Bitmap(16, 16);
        using var g = SD.Graphics.FromImage(bmp);
        var c = theme.Background;
        using var brush = new SD.SolidBrush(SD.Color.FromArgb(c.R, c.G, c.B));
        g.FillRectangle(brush, 1, 1, 14, 14);
        if (theme.IsAuto)
        {
            var d = Themes.DarkBackground;
            using var dark = new SD.SolidBrush(SD.Color.FromArgb(d.R, d.G, d.B));
            g.FillPolygon(dark, new[] { new SD.Point(15, 1), new SD.Point(15, 15), new SD.Point(1, 15) });
        }
        g.DrawRectangle(SD.Pens.Gray, 1, 1, 13, 13);
        return bmp;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _boldFont.Dispose();
        foreach (var image in _themeSwatches) image.Dispose();
    }
}

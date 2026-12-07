using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NotesOnTop;

/// <summary>Caixa simples para digitar um valor (ex.: endereço de um link).</summary>
sealed class InputDialog : Window
{
    readonly TextBox _box;

    InputDialog(Window owner, string title, string label, string initial)
    {
        Title = title;
        Owner = owner;
        Topmost = owner.Topmost;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = SystemFonts.MessageFontFamily;
        FontSize = 14;
        bool dark = Native.IsSystemDark();
        Native.FollowSystemTitleBar(this);
        Background = new SolidColorBrush(dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xFB, 0xFB, 0xFB));
        Foreground = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x1B, 0x1B, 0x1B));

        _box = new TextBox { Text = initial, Margin = new Thickness(0, 6, 0, 14) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 90 };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(_box);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    /// <summary>Mostra a caixa; devolve o texto ou null se cancelado.</summary>
    public static string? Ask(Window owner, string title, string label, string initial = "")
    {
        var dialog = new InputDialog(owner, title, label, initial);
        return dialog.ShowDialog() == true ? dialog._box.Text.Trim() : null;
    }
}

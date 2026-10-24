using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace NotesOnTop;

static class Native
{
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Cantos arredondados do Windows 11 (sem efeito no Windows 10).</summary>
    public static void SetRoundedCorners(Window window)
    {
        int value = DWMWCP_ROUND;
        DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int));
    }

    /// <summary>true quando o Windows está no modo escuro para aplicativos.</summary>
    public static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    public static void SetBorderColor(Window window, Color color)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int value = color.R | (color.G << 8) | (color.B << 16);
        DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref value, sizeof(int));
    }
}

/// <summary>Permite usar uma janela WPF como dona de diálogos WinForms.</summary>
sealed class Win32Owner(Window window) : WF.IWin32Window
{
    public IntPtr Handle { get; } = new WindowInteropHelper(window).Handle;
}

static class ColorPicker
{
    public static bool TryPick(Window owner, Color initial, out Color result)
    {
        using var dialog = new WF.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = SD.Color.FromArgb(initial.R, initial.G, initial.B),
        };
        if (dialog.ShowDialog(new Win32Owner(owner)) == WF.DialogResult.OK)
        {
            result = Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
            return true;
        }
        result = initial;
        return false;
    }
}

static class StartupManager
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "NotesOnTop";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(ValueName, false);
    }
}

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

    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMSBT_NONE = 1;

    /// <summary>
    /// Cantos arredondados do Windows 11 e nenhum fundo Mica/acrílico: a nota pinta a própria cor.
    /// Sem efeito no Windows 10.
    /// </summary>
    public static void SetupNoteFrame(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        int corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int backdrop = DWMSBT_NONE;
        DwmSetWindowAttribute(handle, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
    }

    /// <summary>true quando o Windows está no modo escuro para aplicativos.</summary>
    public static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>Barra de título escura/clara conforme o Windows (janelas com barra de título padrão).</summary>
    public static void FollowSystemTitleBar(Window window)
    {
        void Apply()
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int dark = IsSystemDark() ? 1 : 0;
            DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Apply();
        else window.SourceInitialized += (_, _) => Apply();
    }

    public static void SetBorderColor(Window window, Color color)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int value = color.R | (color.G << 8) | (color.B << 16);
        DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref value, sizeof(int));
    }
}

/// <summary>Atalho de teclado global (funciona com o app só na bandeja), via RegisterHotKey.</summary>
sealed class GlobalHotkey : IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const int HotkeyId = 0x4E4F;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    readonly HwndSource _source;
    readonly Action _pressed;
    bool _registered;

    public GlobalHotkey(Action pressed)
    {
        _pressed = pressed;
        // janela só de mensagens (HWND_MESSAGE) para receber WM_HOTKEY
        _source = new HwndSource(new HwndSourceParameters("NotesOnTopHotkey") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(WndProc);
    }

    /// <summary>Registra o atalho. Retorna false se outro programa já usa a combinação.</summary>
    public bool Register(string? gesture)
    {
        Unregister();
        if (string.IsNullOrWhiteSpace(gesture)) return true;
        if (!TryParse(gesture, out uint modifiers, out uint vk)) return false;
        _registered = RegisterHotKey(_source.Handle, HotkeyId, modifiers | MOD_NOREPEAT, vk);
        return _registered;
    }

    static bool TryParse(string gesture, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        foreach (var part in gesture.Split('+'))
        {
            switch (part.Trim().ToLowerInvariant())
            {
                case "ctrl": modifiers |= MOD_CONTROL; break;
                case "alt": modifiers |= MOD_ALT; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                case "win": modifiers |= MOD_WIN; break;
                default:
                    if (Enum.TryParse<System.Windows.Input.Key>(part.Trim(), true, out var key))
                        vk = (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(key);
                    break;
            }
        }
        return modifiers != 0 && vk != 0;
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            _pressed();
            handled = true;
        }
        return IntPtr.Zero;
    }

    void Unregister()
    {
        if (_registered) UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    public void Dispose()
    {
        Unregister();
        _source.Dispose();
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

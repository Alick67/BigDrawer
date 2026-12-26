using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace BigDrawer.Services;

/// <summary>全局热键：注册到窗口句柄，用于随时呼出主窗口。</summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private HwndSource? _source;
    private int _id;

    public event Action? Pressed;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public bool Register(Window window, string gesture, out string? error)
    {
        error = null;
        Unregister();

        if (!TryParse(gesture, out var modifiers, out var key))
        {
            error = "快捷键格式无法识别，应形如 Ctrl+Alt+D";
            return false;
        }

        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (handle == IntPtr.Zero)
        {
            error = "窗口尚未初始化";
            return false;
        }

        _id = 0x4A00 + new Random().Next(1, 0xFF);
        if (!RegisterHotKey(handle, _id, modifiers | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key)))
        {
            error = $"快捷键 {gesture} 已被其他程序占用";
            _id = 0;
            return false;
        }

        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(OnHook);
        return true;
    }

    public void Unregister()
    {
        var handle = _source?.Handle ?? IntPtr.Zero;

        if (_source != null)
        {
            _source.RemoveHook(OnHook);
            _source = null;
        }

        if (_id != 0 && handle != IntPtr.Zero)
        {
            try
            {
                UnregisterHotKey(handle, _id);
            }
            catch
            {
                // 忽略
            }
        }

        _id = 0;
    }

    public void Dispose() => Unregister();

    private IntPtr OnHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == _id)
        {
            Pressed?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private static bool TryParse(string? gesture, out uint modifiers, out Key key)
    {
        modifiers = 0;
        key = Key.None;

        if (string.IsNullOrWhiteSpace(gesture)) return false;

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= ModControl;
                    break;
                case "alt":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win" or "windows":
                    modifiers |= ModWin;
                    break;
                default:
                    if (!Enum.TryParse<Key>(part, ignoreCase: true, out key)) return false;
                    break;
            }
        }

        return key != Key.None;
    }
}

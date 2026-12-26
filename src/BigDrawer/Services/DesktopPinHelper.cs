using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace BigDrawer.Services;

/// <summary>
/// 将无边框悬浮窗口钉在桌面层，避免点击「显示桌面」、按 Win+D 或悬停「速览桌面（Aero Peek）」时被隐藏。
/// 完全基于 Win32 样式 + SetWinEventHook 事件驱动（空闲 0 CPU，无轮询、无外部依赖），
/// 兼容 Windows 10 及 Windows 11 22H2–26H2（Progman 直挂与 WorkerW 两种桌面宿主架构）。
/// </summary>
public sealed class DesktopPinHelper
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;

    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;
    private const long WsExTopmost = 0x00000008L;

    private const int WmWindowPosChanged = 0x0047;
    private const int WmSysCommand = 0x0112;
    private const long ScMinimize = 0xF020;

    private const int DwmwaExcludedFromPeek = 12;

    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;

    private const uint GwHwndPrev = 3;
    private const int SwShowNoActivate = 4;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    private static readonly IntPtr HwndTop = IntPtr.Zero;
    private static readonly IntPtr HwndTopmost = new(-1);

    private static readonly string[] ShellClasses =
    [
        "Progman",
        "WorkerW",
        "SHELLDLL_DefView",
        "SysListView32",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
    ];

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly Window _window;
    private readonly Func<bool> _isTopmost;
    private readonly Func<bool>? _shouldSkipZOrder;
    private readonly WinEventDelegate _winEventProc; // 强引用，防止 GC 回收回调委托
    private readonly DispatcherTimer _recheckTimer;

    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private IntPtr _foregroundHook;
    private IntPtr _minimizeHook;
    private int _remainingRechecks;
    private bool _pinScheduled;
    private bool _pinning;
    private bool _attached;
    private bool _disposed;

    private DesktopPinHelper(Window window, Func<bool> isTopmost, Func<bool>? shouldSkipZOrder)
    {
        _window = window;
        _isTopmost = isTopmost;
        _shouldSkipZOrder = shouldSkipZOrder;
        _winEventProc = OnWinEvent;

        _recheckTimer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(90),
        };
        _recheckTimer.Tick += OnRecheckTick;

        _window.SourceInitialized += OnSourceInitialized;
        _window.StateChanged += OnWindowStateChanged;
        _window.Closed += OnWindowClosed;

        if (new WindowInteropHelper(_window).Handle != IntPtr.Zero)
        {
            AttachNative();
        }
    }

    public static DesktopPinHelper Attach(Window window, Func<bool> isTopmost, Func<bool>? shouldSkipZOrder = null)
        => new(window, isTopmost, shouldSkipZOrder);

    public void SyncZOrder()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        EnsurePinned();
    }

    private void OnSourceInitialized(object? sender, EventArgs e) => AttachNative();

    private void AttachNative()
    {
        if (_disposed || _attached) return;

        var hwnd = new WindowInteropHelper(_window).Handle;
        if (hwnd == IntPtr.Zero) return;

        _hwnd = hwnd;
        _attached = true;

        // 移除最小化/最大化样式；设为 ToolWindow 避免进入 Alt+Tab 或被 Shell 当作普通应用最小化
        var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        style &= ~(WsMinimizeBox | WsMaximizeBox);
        SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style));

        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle |= WsExToolWindow;
        exStyle &= ~WsExAppWindow;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle));

        // 悬停任务栏右下角「速览桌面（Aero Peek）」时保持可见不淡出
        try
        {
            var exclude = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaExcludedFromPeek, ref exclude, sizeof(int));
        }
        catch
        {
            // 低版本或精简系统不支持该 DWM 属性时忽略
        }

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        _foregroundHook = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            WinEventOutOfContext | WinEventSkipOwnProcess);

        _minimizeHook = SetWinEventHook(
            EventSystemMinimizeStart,
            EventSystemMinimizeStart,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            WinEventOutOfContext | WinEventSkipOwnProcess);

        EnsurePinned();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSysCommand && (wParam.ToInt64() & 0xFFF0) == ScMinimize)
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WmWindowPosChanged && !_disposed && !_pinning && !_pinScheduled && !_isTopmost())
        {
            if (_shouldSkipZOrder?.Invoke() != true)
            {
                var desktopHwnd = FindDesktopHostWindow();
                if (desktopHwnd != IntPtr.Zero && IsDesktopAboveWindow(hwnd, desktopHwnd))
                {
                    ScheduleEnsurePinned();
                }
            }
        }

        return IntPtr.Zero;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_disposed || _window.WindowState != WindowState.Minimized) return;
        _window.WindowState = WindowState.Normal;
        EnsurePinned();
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed) return;

        if (_isTopmost() && eventType == EventSystemForeground && !IsShellOrDesktopWindow(hwnd))
        {
            return;
        }

        ScheduleEnsurePinned();

        if (eventType == EventSystemMinimizeStart || IsShellOrDesktopWindow(hwnd))
        {
            _remainingRechecks = 2;
            _recheckTimer.Stop();
            _recheckTimer.Start();
        }
    }

    private void OnRecheckTick(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            _recheckTimer.Stop();
            return;
        }

        EnsurePinned();

        _remainingRechecks--;
        if (_remainingRechecks <= 0)
        {
            _recheckTimer.Stop();
        }
    }

    private void ScheduleEnsurePinned()
    {
        if (_disposed || _pinScheduled) return;
        _pinScheduled = true;

        _window.Dispatcher.BeginInvoke(new Action(() =>
        {
            _pinScheduled = false;
            EnsurePinned();
        }), DispatcherPriority.Background);
    }

    private void EnsurePinned()
    {
        if (_disposed || _pinning || _hwnd == IntPtr.Zero || !IsWindow(_hwnd)) return;
        if (_shouldSkipZOrder?.Invoke() == true) return;

        _pinning = true;
        try
        {
            if (IsIconic(_hwnd) || _window.WindowState == WindowState.Minimized)
            {
                ShowWindow(_hwnd, SwShowNoActivate);
                _window.WindowState = WindowState.Normal;
            }

            if (_isTopmost())
            {
                SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
                return;
            }

            var desktopHwnd = FindDesktopHostWindow();
            if (desktopHwnd == IntPtr.Zero) return;

            // 当前已激活且未被桌面盖住时不干扰前台状态
            if (GetForegroundWindow() == _hwnd && !IsDesktopAboveWindow(_hwnd, desktopHwnd))
            {
                return;
            }

            PlaceDirectlyAbove(_hwnd, desktopHwnd);
        }
        finally
        {
            _pinning = false;
        }
    }

    private static void PlaceDirectlyAbove(IntPtr hwnd, IntPtr desktopHwnd)
    {
        var prev = GetWindow(desktopHwnd, GwHwndPrev);
        if (prev == hwnd) return;

        var insertAfter = prev == IntPtr.Zero || IsTopmostWindow(prev) ? HwndTop : prev;
        SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    private static IntPtr FindDesktopHostWindow()
    {
        // Win11 24H2/26H2：SHELLDLL_DefView 可能直接挂在 Progman 下
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            return progman;
        }

        // Win10 / Win11 23H2：SHELLDLL_DefView 挂在顶层 WorkerW 下
        var workerHost = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                workerHost = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return workerHost != IntPtr.Zero ? workerHost : progman;
    }

    private static bool IsDesktopAboveWindow(IntPtr hwnd, IntPtr desktopHwnd)
    {
        var current = GetWindow(hwnd, GwHwndPrev);
        for (var i = 0; i < 512 && current != IntPtr.Zero; i++)
        {
            if (current == desktopHwnd) return true;
            current = GetWindow(current, GwHwndPrev);
        }
        return false;
    }

    private static bool IsTopmostWindow(IntPtr hwnd)
        => (GetWindowLongPtr(hwnd, GwlExStyle).ToInt64() & WsExTopmost) != 0;

    private static bool IsShellOrDesktopWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var buffer = new StringBuilder(64);
        var len = GetClassName(hwnd, buffer, buffer.Capacity);
        if (len <= 0) return false;

        var cls = buffer.ToString();
        foreach (var candidate in ShellClasses)
        {
            if (string.Equals(cls, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static IntPtr GetWindowLongPtr(IntPtr hwnd, int index)
        => IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : new IntPtr(GetWindowLong32(hwnd, index));

    private static void SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, index, value);
        else SetWindowLong32(hwnd, index, value.ToInt32());
    }

    private void OnWindowClosed(object? sender, EventArgs e) => Detach();

    private void Detach()
    {
        if (_disposed) return;
        _disposed = true;

        _recheckTimer.Stop();
        _recheckTimer.Tick -= OnRecheckTick;

        _window.SourceInitialized -= OnSourceInitialized;
        _window.StateChanged -= OnWindowStateChanged;
        _window.Closed -= OnWindowClosed;

        if (_foregroundHook != IntPtr.Zero)
        {
            UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }

        if (_minimizeHook != IntPtr.Zero)
        {
            UnhookWinEvent(_minimizeHook);
            _minimizeHook = IntPtr.Zero;
        }

        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        _hwnd = IntPtr.Zero;
    }
}

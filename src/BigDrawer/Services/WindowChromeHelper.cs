using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using BigDrawer.Controls;

namespace BigDrawer.Services;

/// <summary>
/// 纯透明无边框窗口辅助：矢量圆角裁剪、边缘拖拽缩放（WM_NCHITTEST）与工作区最大化（不遮挡任务栏）。
/// 完全不依赖 Win11 DWM Backdrop，因此能直接看清下层窗口/壁纸，且激活与失焦时颜色完全一致。
/// </summary>
public static class WindowChromeHelper
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmNcHitTest = 0x0084;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int ResizeBorder = 6;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left; public int top; public int right; public int bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    public static void Attach(Window window, FrameworkElement rootCard, double cornerRadius = 14, bool resizable = false)
    {
        void UpdateClip()
        {
            var w = rootCard.ActualWidth;
            var h = rootCard.ActualHeight;
            if (w <= 0 || h <= 0) return;

            var r = window.WindowState == WindowState.Maximized ? 0 : cornerRadius;
            if (rootCard is SquircleBorder sq) sq.CornerRadius = new CornerRadius(r);
            else if (rootCard is Border bd) bd.CornerRadius = new CornerRadius(r);
            rootCard.Clip = SquircleGeometry.Create(w, h, r);
        }

        rootCard.SizeChanged += (_, _) => UpdateClip();
        window.StateChanged += (_, _) => UpdateClip();
        window.Loaded += (_, _) => UpdateClip();

        if (!resizable) return;

        HwndSource? hwndSource = null;

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmGetMinMaxInfo)
            {
                var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                        mmi.ptMaxPosition.x = info.rcWork.left - info.rcMonitor.left;
                        mmi.ptMaxPosition.y = info.rcWork.top - info.rcMonitor.top;
                        mmi.ptMaxSize.x = info.rcWork.right - info.rcWork.left;
                        mmi.ptMaxSize.y = info.rcWork.bottom - info.rcWork.top;
                        Marshal.StructureToPtr(mmi, lParam, true);
                        handled = true;
                    }
                }
                return IntPtr.Zero;
            }

            if (msg == WmNcHitTest && window.WindowState == WindowState.Normal)
            {
                var raw = lParam.ToInt64();
                var screen = new Point((short)(raw & 0xFFFF), (short)((raw >> 16) & 0xFFFF));
                var point = window.PointFromScreen(screen);

                var left = point.X <= ResizeBorder;
                var right = point.X >= window.ActualWidth - ResizeBorder;
                var top = point.Y <= ResizeBorder;
                var bottom = point.Y >= window.ActualHeight - ResizeBorder;

                var hit = 0;
                if (top && left) hit = 13;        // HTTOPLEFT
                else if (top && right) hit = 14;  // HTTOPRIGHT
                else if (bottom && left) hit = 16;// HTBOTTOMLEFT
                else if (bottom && right) hit = 17;// HTBOTTOMRIGHT
                else if (left) hit = 10;          // HTLEFT
                else if (right) hit = 11;         // HTRIGHT
                else if (top) hit = 12;           // HTTOP
                else if (bottom) hit = 15;        // HTBOTTOM

                if (hit != 0)
                {
                    handled = true;
                    return new IntPtr(hit);
                }
            }

            return IntPtr.Zero;
        }

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            hwndSource = hwnd != IntPtr.Zero ? HwndSource.FromHwnd(hwnd) : null;
            hwndSource?.AddHook(Hook);
        };

        window.Closed += (_, _) =>
        {
            hwndSource?.RemoveHook(Hook);
            hwndSource = null;
        };
    }
}

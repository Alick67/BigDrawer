using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BigDrawer.Controls;
using BigDrawer.Models;
using BigDrawer.Services;
using BigDrawer.ViewModels;

namespace BigDrawer.Views;

/// <summary>
/// 极简悬浮底部应用栏：
/// - 默认无边框纯净悬浮 + 图标微倒影；可选显示透明玻璃边框
/// - 未锁定前可自由拖动并记住位置；支持拖入桌面图标
/// - 悬停以图标中心点向四周弹性放大，移走/点击后可靠还原
/// - 锁定后右键快捷方式弹出原生 Windows 桌面图标右键菜单，右键菜单图标弹出底部应用栏菜单
/// </summary>
public partial class BottomDockWindow : Window
{
    public sealed class DockEntryVM : ObservableObject
    {
        private ImageSource? _icon;
        private bool _iconLoading;

        public DockEntryVM(DockItem model) => Model = model;

        public DockItem Model { get; }

        public string DisplayName => Model.DisplayName;

        private string IconPath => Model.IconSource ?? (Model.Kind == ItemKind.App && !string.IsNullOrEmpty(Model.LaunchTarget)
            ? Model.LaunchTarget!
            : Model.Path);

        public ImageSource Icon
        {
            get
            {
                if (_icon != null) return _icon;

                if (IconService.TryGetCached(IconPath, Model.Kind, Model.Ext, out var cached))
                {
                    _icon = cached;
                    return cached;
                }

                if (!_iconLoading)
                {
                    _iconLoading = true;
                    _ = LoadIconAsync();
                }

                return IconService.GetFallback(Model.Kind, Model.Ext);
            }
        }

        public void EnsureIconSync()
        {
            _icon = IconService.Get(IconPath, Model.Kind, Model.Ext);
            OnPropertyChanged(nameof(Icon));
        }

        private async Task LoadIconAsync()
        {
            try
            {
                var loaded = await IconService.GetAsync(IconPath, Model.Kind, Model.Ext).ConfigureAwait(false);
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher == null) return;

                await dispatcher.InvokeAsync(() =>
                {
                    _icon = loaded;
                    _iconLoading = false;
                    OnPropertyChanged(nameof(Icon));
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
            catch
            {
                _iconLoading = false;
            }
        }
    }

    private const double HoverScale = 1.24;
    private const double PressScale = 1.10;
    private const int VkShift = 0x10;
    private const uint MonitorDefaultToNearest = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private readonly LibraryStore _store;
    private readonly SettingsService _settings;
    private readonly bool _previewMode;
    private readonly List<DockEntryVM> _entries = new();
    private DockEntryVM? _rightClickedEntry;
    private DesktopPinHelper? _desktopPin;
    private BackgroundTrayWindow? _trayBar;
    private bool _trayOpenOnPress;

    private bool _isDragging;
    private POINT _dragStartCursorPx;
    private double _dragStartWindowLeft;
    private double _dragStartWindowTop;

    public BottomDockWindow(LibraryStore store, SettingsService settings, bool previewMode = false)
    {
        InitializeComponent();

        _store = store;
        _settings = settings;
        _previewMode = previewMode;

        Loaded += OnLoaded;
        SizeChanged += OnSizeChanged;
        Deactivated += (_, _) => ResetAllIconScales();
        MouseEnter += (_, _) => UpdateDragGripOpacity();
        MouseLeave += (_, _) =>
        {
            UpdateDragGripOpacity();
            ResetAllIconScales();
        };
        MouseMove += (_, _) => { if (_isDragging) UpdateDragPosition(); };
        MouseLeftButtonUp += (_, _) => EndDrag();
        LostMouseCapture += (_, _) => EndDrag();
        PreviewKeyDown += (_, e) => { if (_isDragging && (e.Key == Key.LeftShift || e.Key == Key.RightShift)) UpdateDragPosition(); };
        PreviewKeyUp += (_, e) => { if (_isDragging && (e.Key == Key.LeftShift || e.Key == Key.RightShift)) UpdateDragPosition(); };

        if (!_previewMode)
        {
            _desktopPin = DesktopPinHelper.Attach(
                this,
                isTopmost: () => _settings.Current.BottomDockTopmost,
                shouldSkipZOrder: () => _isDragging || DockMenu.IsOpen || _trayBar is { IsVisible: true });
        }

        Closed += (_, _) =>
        {
            try { _trayBar?.Close(); } catch { /* 忽略 */ }
            _trayBar = null;
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyAppearance();
        RefreshItems();
        ApplyPosition();
        _desktopPin?.SyncZOrder();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_previewMode && (double.IsNaN(_settings.Current.BottomDockX) || double.IsNaN(_settings.Current.BottomDockY)))
        {
            PositionBottomCenter();
        }
    }

    public void ApplyAppearance()
    {
        var showBorder = _settings.Current.BottomDockShowBorder;
        var locked = _settings.Current.BottomDockLocked;

        Topmost = _settings.Current.BottomDockTopmost;
        _desktopPin?.SyncZOrder();

        if (showBorder)
        {
            DockShell.SetResourceReference(SquircleBorder.BackgroundProperty, "DesktopGroupBrush");
            DockShell.SetResourceReference(SquircleBorder.BorderBrushProperty, "GlassRimBrush");
            DockShell.BorderThickness = new Thickness(1);
            DockShell.Padding = new Thickness(12, 2, 12, 2);
        }
        else
        {
            DockShell.ClearValue(SquircleBorder.BackgroundProperty);
            DockShell.ClearValue(SquircleBorder.BorderBrushProperty);
            DockShell.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            DockShell.BorderBrush = Brushes.Transparent;
            DockShell.BorderThickness = new Thickness(0);
            DockShell.Padding = new Thickness(12, 2, 12, 2);
        }

        DragGrip.Visibility = locked ? Visibility.Hidden : Visibility.Visible;
        DragGrip.IsHitTestVisible = !locked;
        UpdateDragGripOpacity();
    }

    private void UpdateDragGripOpacity()
    {
        if (_settings.Current.BottomDockLocked) return;
        DragGrip.Opacity = IsMouseOver ? 0.78 : 0.22;
    }

    public void RefreshItems()
    {
        _entries.Clear();
        foreach (var model in _store.Data.DockItems)
        {
            _entries.Add(new DockEntryVM(model));
        }

        UserItemsHost.ItemsSource = null;
        UserItemsHost.ItemsSource = _entries;
        UserSep.Visibility = _entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ApplyPosition()
    {
        var area = SystemParameters.WorkArea;
        if (double.IsNaN(_settings.Current.BottomDockX) || double.IsNaN(_settings.Current.BottomDockY))
        {
            PositionBottomCenter();
            return;
        }

        UpdateLayout();
        var w = ActualWidth > 0 ? ActualWidth : 200;
        Left = Math.Clamp(_settings.Current.BottomDockX, area.Left, Math.Max(area.Left, area.Right - w));
        Top = Math.Clamp(_settings.Current.BottomDockY, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    public void ResetPosition()
    {
        _settings.Current.BottomDockX = double.NaN;
        _settings.Current.BottomDockY = double.NaN;
        _settings.Save();
        PositionBottomCenter();
    }

    public Point? GetMenuButtonCenterDip()
    {
        if (!IsVisible || MainBtn.ActualWidth <= 0 || MainBtn.ActualHeight <= 0) return null;

        try
        {
            var screenPx = MainBtn.PointToScreen(new Point(MainBtn.ActualWidth / 2.0, MainBtn.ActualHeight / 2.0));
            var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            return fromDevice.Transform(screenPx);
        }
        catch
        {
            return null;
        }
    }

    private double GetIconsCenterOffsetX()
    {
        UpdateLayout();

        if (StartBtn.ActualWidth > 0 && MainBtn.ActualWidth > 0)
        {
            var startLeft = StartBtn.TranslatePoint(new Point(0, 0), this).X;
            FrameworkElement lastElement = TrayChevronBtn.ActualWidth > 0
                ? TrayChevronBtn
                : _entries.Count > 0 && UserItemsHost.ActualWidth > 0
                    ? UserItemsHost
                    : MainBtn;
            var endRight = lastElement.TranslatePoint(new Point(lastElement.ActualWidth, 0), this).X;
            if (endRight > startLeft)
            {
                return (startLeft + endRight) / 2.0;
            }
        }

        // 兜底：布局未完成时扣除左侧 DragGrip（Width 16 + Margin.Right 4）
        const double gripReserve = 20.0;
        var w = ActualWidth > 0 ? ActualWidth : 184;
        return gripReserve + (w - gripReserve) / 2.0;
    }

    private double GetCenteredLeft(Rect screenArea)
        => screenArea.Left + screenArea.Width / 2.0 - GetIconsCenterOffsetX();

    private double GetCenteredLeftForCursor(POINT cursorPx)
    {
        var monitor = MonitorFromPoint(cursorPx, MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                var topLeft = fromDevice.Transform(new Point(info.rcMonitor.Left, info.rcMonitor.Top));
                var bottomRight = fromDevice.Transform(new Point(info.rcMonitor.Right, info.rcMonitor.Bottom));
                return GetCenteredLeft(new Rect(topLeft, bottomRight));
            }
        }

        return GetCenteredLeft(SystemParameters.WorkArea);
    }

    private static bool IsShiftPressed()
        => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 || (GetAsyncKeyState(VkShift) & 0x8000) != 0;

    private void PositionBottomCenter()
    {
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = GetCenteredLeft(area);
        Top = area.Bottom - Height - 6;
    }

    // ───────────────────────── 中心点弹性放大动画（保证 100% 还原） ─────────────────────────

    private static ScaleTransform? GetIconScale(Button button)
    {
        if (button.Template?.FindName("Host", button) is not FrameworkElement host) return null;

        // ControlTemplate 里的 ScaleTransform 默认会被 WPF 冻结，首次动画前换成独立可变实例
        if (host.RenderTransform is ScaleTransform existing && !existing.IsFrozen)
        {
            return existing;
        }

        var mutable = new ScaleTransform(1, 1);
        host.RenderTransform = mutable;
        return mutable;
    }

    private static void AnimateIconScale(Button button, double target, int durationMs, bool springy, double amplitude = 0.28)
    {
        var scale = GetIconScale(button);
        if (scale == null) return;

        var duration = TimeSpan.FromMilliseconds(durationMs);
        IEasingFunction easing = springy
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude }
            : durationMs <= 60
                ? new QuadraticEase { EasingMode = EasingMode.EaseOut }
                : new CubicEase { EasingMode = EasingMode.EaseOut };

        var animX = new DoubleAnimation(target, duration) { EasingFunction = easing };
        var animY = new DoubleAnimation(target, duration) { EasingFunction = easing };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animX, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animY, HandoffBehavior.SnapshotAndReplace);
    }

    private void ResetAllIconScales()
    {
        if (!StartBtn.IsMouseOver) AnimateIconScale(StartBtn, 1.0, 110, springy: false);
        if (!MainBtn.IsMouseOver) AnimateIconScale(MainBtn, 1.0, 110, springy: false);

        for (var i = 0; i < UserItemsHost.Items.Count; i++)
        {
            if (UserItemsHost.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter cp) continue;
            var btn = FindVisualChild<Button>(cp);
            if (btn != null && !btn.IsMouseOver) AnimateIconScale(btn, 1.0, 110, springy: false);
        }
    }

    private void IconBtn_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Button btn) AnimateIconScale(btn, HoverScale, 145, springy: true, amplitude: 0.28);
    }

    private void IconBtn_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Button btn) AnimateIconScale(btn, 1.0, 110, springy: false);
    }

    private void IconBtn_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button btn) AnimateIconScale(btn, PressScale, 45, springy: false);
    }

    private void IconBtn_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button btn)
        {
            if (btn.IsMouseOver) AnimateIconScale(btn, HoverScale, 110, springy: true, amplitude: 0.35);
            else AnimateIconScale(btn, 1.0, 100, springy: false);
        }
    }

    private void IconBtn_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (sender is Button btn && !btn.IsMouseOver)
        {
            AnimateIconScale(btn, 1.0, 100, springy: false);
        }
    }

    // ───────────────────────── 拖动与点击 ─────────────────────────

    private void DockShell_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging || _settings.Current.BottomDockLocked || e.LeftButton != MouseButtonState.Pressed) return;
        if (e.OriginalSource is DependencyObject src && FindAncestor<Button>(src) != null) return;
        if (!GetCursorPos(out _dragStartCursorPx)) return;

        _dragStartWindowLeft = Left;
        _dragStartWindowTop = Top;
        _isDragging = true;
        e.Handled = true;

        Focus();
        if (!CaptureMouse())
        {
            _isDragging = false;
            return;
        }

        UpdateDragPosition();
    }

    private void UpdateDragPosition()
    {
        if (!_isDragging || !GetCursorPos(out var curPx)) return;

        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var deltaX = (curPx.X - _dragStartCursorPx.X) * fromDevice.M11;
        var deltaY = (curPx.Y - _dragStartCursorPx.Y) * fromDevice.M22;

        Top = _dragStartWindowTop + deltaY;
        Left = IsShiftPressed() ? GetCenteredLeftForCursor(curPx) : _dragStartWindowLeft + deltaX;
    }

    private void EndDrag()
    {
        if (!_isDragging) return;
        _isDragging = false;

        if (IsMouseCaptured) ReleaseMouseCapture();

        _settings.Current.BottomDockX = Left;
        _settings.Current.BottomDockY = Top;
        _settings.Save();
    }

    private void StartMenu_Click(object sender, RoutedEventArgs e)
    {
        ResetAllIconScales();
        Launcher.OpenStartMenu();
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e)
    {
        ResetAllIconScales();
        (Application.Current.MainWindow as MainWindow)?.ToggleFromDock();
    }

    private void TrayChevronBtn_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        => _trayOpenOnPress = _trayBar is { IsVisible: true };

    private void TrayChevronBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_trayOpenOnPress)
        {
            _trayOpenOnPress = false;
            _trayBar?.Hide();
            return;
        }

        _trayBar ??= new BackgroundTrayWindow();
        _trayBar.ShowAbove(TrayChevronBtn, DockShell);
    }

    private void UserItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DockEntryVM entry }) return;
        var item = entry.Model.ToItem();
        _ = Task.Run(() => Launcher.Open(item));
    }

    // ───────────────────────── 右键菜单（锁定后快捷方式走 Windows 原生菜单） ─────────────────────────

    private void UserItem_PreviewRightMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { Tag: DockEntryVM entry }) return;

        _rightClickedEntry = entry;
        AnimateIconScale((Button)sender, 1.0, 100, springy: false);

        // 锁定状态：弹出与桌面图标完全一致的 Windows 原生系统右键菜单
        if (_settings.Current.BottomDockLocked)
        {
            var screenPt = PointToScreen(e.GetPosition(this));
            var shellPath = ResolveShellMenuPath(entry.Model);

            if (shellPath != null && ShellContextMenu.ShowForPath(this, shellPath, screenPt, () => RemoveEntry(entry)))
            {
                e.Handled = true;
                return;
            }
        }
        // 未锁定或协议类条目：继续走 DockMenu（顶部显示打开/定位/移除）
    }

    private static string? ResolveShellMenuPath(DockItem model)
    {
        if (!string.IsNullOrWhiteSpace(model.Path) && (File.Exists(model.Path) || Directory.Exists(model.Path)))
        {
            return model.Path;
        }

        if (!string.IsNullOrWhiteSpace(model.LaunchTarget) && File.Exists(model.LaunchTarget))
        {
            return model.LaunchTarget;
        }

        // 反查桌面/开始菜单中的同名 .lnk 及其目标 exe（兼容 DeepSeek Harness 等旧记录）
        var lnk = InstalledAppsService.FindShortcutByName(model.DisplayName);
        if (lnk != null)
        {
            var target = ShortcutResolver.ResolveTarget(lnk);
            if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
            {
                return target;
            }

            return lnk;
        }

        // 纯 UWP 应用：shell:AppsFolder\... 交给 SHParseDisplayName 原生解析
        if (!string.IsNullOrWhiteSpace(model.Path) && model.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return model.Path;
        }

        return null;
    }

    private void Dock_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var hitUserItem = e.OriginalSource is DependencyObject src && FindAncestor<Button>(src)?.Tag is DockEntryVM;
        if (!hitUserItem) _rightClickedEntry = null;

        var showItemActions = hitUserItem && _rightClickedEntry != null;
        MenuOpenItem.Visibility = showItemActions ? Visibility.Visible : Visibility.Collapsed;
        MenuRevealItem.Visibility = showItemActions ? Visibility.Visible : Visibility.Collapsed;
        MenuRemoveItem.Visibility = showItemActions ? Visibility.Visible : Visibility.Collapsed;
        MenuItemSep.Visibility = showItemActions ? Visibility.Visible : Visibility.Collapsed;

        // 打勾状态
        MenuLockItem.IsChecked = _settings.Current.BottomDockLocked;
        MenuBorderItem.IsChecked = _settings.Current.BottomDockShowBorder;
        MenuTopmostItem.IsChecked = _settings.Current.BottomDockTopmost;
    }

    private void RemoveEntry(DockEntryVM entry)
    {
        _store.Data.DockItems.Remove(entry.Model);
        _store.Save();
        _rightClickedEntry = null;
        RefreshItems();
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_rightClickedEntry != null) Launcher.Open(_rightClickedEntry.Model.ToItem());
    }

    private void MenuReveal_Click(object sender, RoutedEventArgs e)
    {
        if (_rightClickedEntry != null) Launcher.RevealInExplorer(_rightClickedEntry.Model.ToItem());
    }

    private void MenuRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_rightClickedEntry != null) RemoveEntry(_rightClickedEntry);
    }

    private void MenuLock_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.BottomDockLocked = !_settings.Current.BottomDockLocked;
        _settings.Save();
        ApplyAppearance();
    }

    private void MenuBorder_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.BottomDockShowBorder = !_settings.Current.BottomDockShowBorder;
        _settings.Save();
        ApplyAppearance();
    }

    private void MenuTopmost_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.BottomDockTopmost = !_settings.Current.BottomDockTopmost;
        _settings.Save();
        ApplyAppearance();
    }

    private void MenuResetPos_Click(object sender, RoutedEventArgs e) => ResetPosition();

    private void MenuCustomize_Click(object sender, RoutedEventArgs e)
        => (Application.Current as App)?.OpenCustomizeFromOutside("dock");

    private void MenuHide_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.ShowBottomDock = false;
        _settings.Save();
        (Application.Current as App)?.SyncBottomDock();
    }

    // ───────────────────────── 拖入桌面图标 ─────────────────────────

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        var changed = false;
        foreach (var path in paths)
        {
            if (_store.Data.DockItems.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            var item = Launcher.BuildDockItemFromPath(path);
            if (item == null) continue;
            _store.Data.DockItems.Add(item);
            changed = true;
        }

        if (!changed) return;
        _store.Save();
        RefreshItems();
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    // ───────────────────────── 开发截图 ─────────────────────────

    public void EnsureIconsLoadedForShot()
    {
        foreach (var entry in _entries) entry.EnsureIconSync();
    }

    public void SaveShot(string path)
    {
        UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(RootGrid.ActualHeight > 0 ? RootGrid.ActualHeight : ActualHeight));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new LinearGradientBrush(
                Color.FromRgb(0x09, 0x1E, 0x5C),
                Color.FromRgb(0x06, 0x10, 0x36),
                new Point(0, 0),
                new Point(1, 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, width + 24, height + 24));
            var vb = new VisualBrush(RootGrid) { Stretch = Stretch.None };
            dc.DrawRectangle(vb, null, new Rect(12, 12, width, height));
        }

        var bitmap = new RenderTargetBitmap(width + 24, height + 24, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}

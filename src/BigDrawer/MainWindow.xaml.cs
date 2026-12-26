using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BigDrawer.Services;
using BigDrawer.ViewModels;
using BigDrawer.Views;

namespace BigDrawer;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _searchTimer;
    private HotkeyService? _hotkey;
    private SettingsWindow? _settingsWindow;
    private GuideWindow? _guideWindow;
    private bool _exiting;
    private bool _pinned;
    private bool _isListView;
    private bool _navPillReady;
    private bool _isHiding;
    private int _animToken;
    private CancellationTokenSource? _idleTrimCts;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, nint dwMinimumWorkingSetSize, nint dwMaximumWorkingSetSize);

    public MainWindow(LibraryStore store, SettingsService settingsService, bool deferInitialLoad = false)
    {
        InitializeComponent();
        Icon = LoadWindowIcon();

        // 一体式纯透明玻璃无边框窗口（固定尺寸、禁用边缘鼠标缩放，连续曲率圆角）
        WindowChromeHelper.Attach(this, RootCard, cornerRadius: 26, resizable: false);

        _vm = new MainViewModel(store, settingsService, deferInitialLoad);
        DataContext = _vm;
        ApplyWindowSize();
        ApplySidebarStyle();

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _vm.SearchText = SearchBox.Text;
        };

        Loaded += OnLoaded;
        GroupList.SelectedItem = _vm.SelectedGroup;
        GroupList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => MoveNavSelectionPill(animate: false)));
        NavListHost.SizeChanged += (_, _) => MoveNavSelectionPill(animate: false);
        SearchPill.SizeChanged += (_, _) => UpdateSearchBlurViewport();
        AppContentLayer.SizeChanged += (_, _) =>
        {
            UpdateSearchBlurViewport();
            UpdateAppFadeMask();
        };
        ItemGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => UpdateAppFadeMask()));
        ItemList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => UpdateAppFadeMask()));

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedSide) && !ReferenceEquals(SideList.SelectedItem, _vm.SelectedSide))
            {
                SideList.SelectedItem = _vm.SelectedSide;
            }

            if (e.PropertyName == nameof(MainViewModel.SelectedGroup) && !ReferenceEquals(GroupList.SelectedItem, _vm.SelectedGroup))
            {
                GroupList.SelectedItem = _vm.SelectedGroup;
            }

            if (e.PropertyName == nameof(MainViewModel.IsFilesGroup))
            {
                Dispatcher.BeginInvoke(UpdateSearchBlurViewport, DispatcherPriority.Loaded);
            }
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        RegisterHotkey();
        UpdateSearchBlurViewport();
        UpdateAppFadeMask();
        UpdateSearchPlaceholder();
        MoveNavSelectionPill(animate: false);
        _navPillReady = true;

        var args = Environment.GetCommandLineArgs();
        if (!args.Contains("--screenshot") && !_vm.Settings.HasCompletedGuide)
        {
            _ = Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(350);
                if (IsVisible && !_exiting && !_vm.Settings.HasCompletedGuide) OpenGuide();
            }), DispatcherPriority.Background);
        }

        await ExportScreenshotIfRequestedAsync();
    }

    public void EnsureBackgroundReady() => RegisterHotkey();

    public void RefreshAppsFromCacheUpdate() => _vm.OnAppsCacheRefreshed();

    private void RegisterHotkey()
    {
        if (_hotkey != null) return;
        _hotkey = new HotkeyService();
        _hotkey.Pressed += ShowFromTray;

        if (!_hotkey.Register(this, _vm.Settings.Hotkey, out var error))
        {
            foreach (var fallback in new[] { "Ctrl+Alt+Shift+D", "Ctrl+Alt+F12", "Ctrl+Shift+D" })
            {
                if (!_hotkey.Register(this, fallback, out _)) continue;
                DebugLog.Write($"热键 {_vm.Settings.Hotkey} 被占用，已改用 {fallback}");
                _vm.Settings.Hotkey = fallback;
                _vm.SettingsService.Save();
                error = null;
                break;
            }

            if (error != null) DebugLog.Write("全局热键注册失败: " + error);
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_exiting || _vm == null) return;

        e.Cancel = true;
        if (_vm.Settings.CloseToTray)
        {
            HideToTray();
            return;
        }

        ((App)Application.Current).ExitApplication();
    }

    private (double AnchorX, double AnchorY, double ShiftY) ComputePullMetrics(double finalLeft, double finalTop)
    {
        var area = SystemParameters.WorkArea;
        var origin = (Application.Current as App)?.GetBottomDockMenuOriginDip()
                     ?? new Point(area.Left + area.Width / 2.0, area.Bottom - 20);

        var anchorX = Math.Clamp((origin.X - finalLeft) / Math.Max(1, Width), 0.08, 0.92);
        if (origin.Y >= finalTop + Height / 2.0)
        {
            var shiftY = Math.Clamp(origin.Y - (finalTop + Height), 0, 260);
            return (anchorX, 1.0, shiftY);
        }

        var topShiftY = Math.Clamp(origin.Y - finalTop, -260, 0);
        return (anchorX, 0.0, topShiftY);
    }

    private void ResetVisualToRest(double finalTop)
    {
        BeginAnimation(TopProperty, null);
        RootCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        RootCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RootCard.BeginAnimation(OpacityProperty, null);

        Top = finalTop;
        RootCardScale.ScaleX = 1.0;
        RootCardScale.ScaleY = 1.0;
        RootCard.Opacity = 1.0;
    }

    private void HideToTray()
    {
        if (!IsVisible || _isHiding) return;

        if (!_vm.Settings.MainPullAnimation || _exiting)
        {
            Hide();
            IconService.TrimMemory();
            if (!_exiting) ScheduleIdleMemoryTrim();
            return;
        }

        var token = ++_animToken;
        _isHiding = true;

        var area = SystemParameters.WorkArea;
        var finalLeft = area.Left + (area.Width - Width) / 2.0;
        var finalTop = area.Top + (area.Height - Height) / 2.0;
        var (anchorX, anchorY, shiftY) = ComputePullMetrics(finalLeft, finalTop);

        RootCard.RenderTransformOrigin = new Point(anchorX, anchorY);

        var scaleDuration = TimeSpan.FromMilliseconds(200);
        var fadeDuration = TimeSpan.FromMilliseconds(165);
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };

        var animScaleX = new DoubleAnimation(0.18, scaleDuration) { EasingFunction = easeIn };
        var animScaleY = new DoubleAnimation(0.08, scaleDuration) { EasingFunction = easeIn };
        var animTop = new DoubleAnimation(finalTop + shiftY, scaleDuration) { EasingFunction = easeIn };
        var animOpacity = new DoubleAnimation(0.0, fadeDuration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };

        animScaleY.Completed += (_, _) =>
        {
            if (token != _animToken || !_isHiding) return;
            _isHiding = false;
            Hide();
            ResetVisualToRest(finalTop);
            // 隐藏到托盘时释放内存中的图标位图引用（磁盘 PNG 缓存保留）
            IconService.TrimMemory();
            ScheduleIdleMemoryTrim();
        };

        RootCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, animScaleX, HandoffBehavior.SnapshotAndReplace);
        RootCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, animScaleY, HandoffBehavior.SnapshotAndReplace);
        BeginAnimation(TopProperty, animTop, HandoffBehavior.SnapshotAndReplace);
        RootCard.BeginAnimation(OpacityProperty, animOpacity, HandoffBehavior.SnapshotAndReplace);
    }

    private void UpdateSearchBlurViewport()
    {
        var w = SearchBlurHost.ActualWidth;
        var h = SearchBlurHost.ActualHeight;
        if (w <= 0 || h <= 0 || AppContentLayer.ActualWidth <= 0 || AppContentLayer.ActualHeight <= 0) return;

        var radius = h / 2.0;
        SearchBlurHost.Clip = Controls.SquircleGeometry.Create(w, h, radius);

        try
        {
            var origin = SearchBlurHost.TranslatePoint(new Point(0, 0), AppContentLayer);
            SearchBackdropBrush.Viewbox = new Rect(origin.X - 24, origin.Y - 24, w + 48, h + 48);
        }
        catch
        {
            // 布局尚未完全连通时等待下次尺寸变化
        }
    }

    private void UpdateAppFadeMask()
    {
        var h = AppContentLayer.ActualHeight;
        if (h <= 40) return;

        var host = _isListView ? ItemList : ItemGrid;
        var sv = FindVisualChild<ScrollViewer>(host);
        var offset = sv?.VerticalOffset ?? 0.0;
        var scrollable = sv?.ScrollableHeight ?? 0.0;

        // 未滚动时顶部羽化紧贴第一行上方（62px，不压暗首行）；滚动时平滑扩大到 104px 渐变消失带
        var topScrollFactor = Math.Clamp(offset / 28.0, 0.0, 1.0);
        var topFadePx = Math.Min(h * 0.28, 62.0 + 42.0 * topScrollFactor);

        // 下方仍有内容时底部保留 92px 羽化消失带；滚到底部或无需滚动时收窄为 16px，保证末行清晰
        var botScrollFactor = scrollable <= 1.0 ? 0.0 : Math.Clamp((scrollable - offset) / 36.0, 0.0, 1.0);
        var botFadePx = Math.Min(h * 0.26, 16.0 + 76.0 * botScrollFactor);

        var t = topFadePx / h;
        var b = botFadePx / h;

        FadeTop0.Offset = 0.0;
        FadeTop1.Offset = t * 0.24;
        FadeTop2.Offset = t * 0.52;
        FadeTop3.Offset = t * 0.78;
        FadeTop4.Offset = t;

        FadeBot0.Offset = 1.0 - b;
        FadeBot1.Offset = 1.0 - b * 0.76;
        FadeBot2.Offset = 1.0 - b * 0.48;
        FadeBot3.Offset = 1.0 - b * 0.20;
        FadeBot4.Offset = 1.0;
    }

    private void MoveNavSelectionPill(bool animate)
    {
        if (GroupList.SelectedItem == null)
        {
            NavSelectionPill.Opacity = 0;
            return;
        }

        GroupList.UpdateLayout();
        if (GroupList.ItemContainerGenerator.ContainerFromItem(GroupList.SelectedItem) is not ListBoxItem container)
        {
            Dispatcher.BeginInvoke(new Action(() => MoveNavSelectionPill(animate: false)), DispatcherPriority.Loaded);
            return;
        }

        var targetElement = container.Template?.FindName("Bd", container) as FrameworkElement ?? container;
        if (targetElement.ActualHeight <= 0)
        {
            Dispatcher.BeginInvoke(new Action(() => MoveNavSelectionPill(animate: false)), DispatcherPriority.Loaded);
            return;
        }

        try
        {
            var topLeft = targetElement.TranslatePoint(new Point(0, 0), NavListHost);
            var targetY = topLeft.Y;
            NavSelectionPill.Height = targetElement.ActualHeight;

            if (!animate || NavSelectionPill.Opacity < 0.5)
            {
                NavPillTransform.BeginAnimation(TranslateTransform.YProperty, null);
                NavPillTransform.Y = targetY;
                NavSelectionPill.Opacity = 1;
                return;
            }

            NavSelectionPill.Opacity = 1;
            var anim = new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.12 },
            };
            NavPillTransform.BeginAnimation(TranslateTransform.YProperty, anim, HandoffBehavior.SnapshotAndReplace);
        }
        catch
        {
            // 忽略瞬时布局异常
        }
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

    public void CenterOnScreen()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2.0;
        Top = area.Top + (area.Height - Height) / 2.0;
    }

    public void ApplyWindowSize(double? width = null, double? height = null)
    {
        var area = SystemParameters.WorkArea;
        var maxW = Math.Max(AppSettings.MinMainWidth, Math.Min(AppSettings.MaxMainWidth, area.Width - 40));
        var maxH = Math.Max(AppSettings.MinMainHeight, Math.Min(AppSettings.MaxMainHeight, area.Height - 40));

        var targetW = width ?? _vm.Settings.MainWindowWidth;
        var targetH = height ?? _vm.Settings.MainWindowHeight;

        Width = Math.Round(Math.Clamp(targetW, AppSettings.MinMainWidth, maxW));
        Height = Math.Round(Math.Clamp(targetH, AppSettings.MinMainHeight, maxH));
        CenterOnScreen();

        Dispatcher.BeginInvoke(() =>
        {
            UpdateSearchBlurViewport();
            UpdateAppFadeMask();
            MoveNavSelectionPill(animate: false);
        }, DispatcherPriority.Loaded);
    }

    public void ApplySidebarStyle(SidebarStyle? overrideStyle = null)
    {
        var style = overrideStyle ?? _vm.Settings.SidebarStyle;
        var isCapsule = style == SidebarStyle.Capsule;

        if (isCapsule)
        {
            NavCapsule.Width = 56;
            NavCapsule.MinHeight = 0;
            NavCapsule.Margin = new Thickness(20, 76, 0, 76);
            NavCapsule.VerticalAlignment = VerticalAlignment.Center;
            NavCapsule.CornerRadius = new CornerRadius(28);

            NavListHost.Margin = new Thickness(0, 5.5, 0, 5.5);
            NavListHost.VerticalAlignment = VerticalAlignment.Center;

            NavSelectionPill.Width = 40;
            NavSelectionPill.Height = 40;
            NavSelectionPill.Margin = new Thickness(0);
            NavSelectionPill.HorizontalAlignment = HorizontalAlignment.Center;
            NavSelectionPill.CornerRadius = new CornerRadius(20);

            GroupList.ItemContainerStyle = (Style)Resources["GroupItemStyleCapsule"];
            GroupList.ItemTemplate = (DataTemplate)Resources["GroupItemTemplateCapsule"];
        }
        else
        {
            NavCapsule.Width = 128;
            NavCapsule.MinHeight = 0;
            NavCapsule.Margin = new Thickness(20, 74, 0, 74);
            NavCapsule.VerticalAlignment = VerticalAlignment.Stretch;
            NavCapsule.CornerRadius = new CornerRadius(22);

            NavListHost.Margin = new Thickness(0, 10, 0, 10);
            NavListHost.VerticalAlignment = VerticalAlignment.Stretch;

            NavSelectionPill.Width = double.NaN;
            NavSelectionPill.Height = 40;
            NavSelectionPill.Margin = new Thickness(8, 0, 8, 0);
            NavSelectionPill.HorizontalAlignment = HorizontalAlignment.Stretch;
            NavSelectionPill.CornerRadius = new CornerRadius(14);

            GroupList.ItemContainerStyle = (Style)Resources["GroupItemStyleClassic"];
            GroupList.ItemTemplate = (DataTemplate)Resources["GroupItemTemplateClassic"];
        }

        Dispatcher.BeginInvoke(() =>
        {
            MoveNavSelectionPill(animate: false);
            UpdateSearchBlurViewport();
        }, DispatcherPriority.Loaded);
    }

    public void ToggleFromDock()
    {
        if (IsVisible && !_isHiding && WindowState != WindowState.Minimized)
        {
            HideToTray();
            return;
        }

        ShowFromTray();
    }

    private void ScheduleIdleMemoryTrim()
    {
        _idleTrimCts?.Cancel();
        _idleTrimCts?.Dispose();
        var cts = new CancellationTokenSource();
        _idleTrimCts = cts;
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, ct);
                if (ct.IsCancellationRequested || _exiting) return;
                var stillHidden = await Dispatcher.InvokeAsync(() => !IsVisible && !_exiting);
                if (!stillHidden || ct.IsCancellationRequested) return;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
                SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, -1, -1);
            }
            catch (OperationCanceledException)
            {
                // 窗口重新呼出，取消回收
            }
            catch
            {
                // 忽略回收异常
            }
        }, ct);
    }

    private static ImageSource? LoadWindowIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path)) return null;
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ico == null) return null;
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
    }

    public void ShowFromTray()
    {
        _idleTrimCts?.Cancel();
        _idleTrimCts?.Dispose();
        _idleTrimCts = null;
        _vm.EnsureInitialLoaded();

        var token = ++_animToken;
        _isHiding = false;

        var wasVisible = IsVisible;
        ApplyWindowSize();
        var finalLeft = Left;
        var finalTop = Top;

        if (!_vm.Settings.MainPullAnimation)
        {
            ResetVisualToRest(finalTop);
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = _pinned;
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, RootCard);
            UpdateSearchPlaceholder();
            return;
        }

        var (anchorX, anchorY, shiftY) = ComputePullMetrics(finalLeft, finalTop);
        RootCard.RenderTransformOrigin = new Point(anchorX, anchorY);

        if (!wasVisible)
        {
            BeginAnimation(TopProperty, null);
            RootCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            RootCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RootCard.BeginAnimation(OpacityProperty, null);

            RootCardScale.ScaleX = 0.18;
            RootCardScale.ScaleY = 0.08;
            RootCard.Opacity = 0.0;
            Left = finalLeft;
            Top = finalTop + shiftY;
            Show();
        }

        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = _pinned;
        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, RootCard);
        UpdateSearchPlaceholder();

        var animScaleX = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var animScaleY = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.07 },
        };
        var animTop = new DoubleAnimation(finalTop, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var animOpacity = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        animScaleY.Completed += (_, _) =>
        {
            if (token != _animToken || _isHiding) return;
            ResetVisualToRest(finalTop);
            UpdateSearchBlurViewport();
            MoveNavSelectionPill(animate: false);
        };

        RootCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, animScaleX, HandoffBehavior.SnapshotAndReplace);
        RootCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, animScaleY, HandoffBehavior.SnapshotAndReplace);
        BeginAnimation(TopProperty, animTop, HandoffBehavior.SnapshotAndReplace);
        RootCard.BeginAnimation(OpacityProperty, animOpacity, HandoffBehavior.SnapshotAndReplace);
    }

    public void ReloadGroups()
    {
        _vm.ReloadGroups();
        Dispatcher.BeginInvoke(new Action(() => MoveNavSelectionPill(animate: false)), DispatcherPriority.Loaded);
    }

    public async Task ImportFromTrayAsync()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择要收进叠页的文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        ShowFromTray();
        await _vm.ImportPathsAsync(new[] { dialog.SelectedPath });
    }

    public void ReRegisterHotkey()
    {
        _hotkey?.Unregister();
        _hotkey?.Register(this, _vm.Settings.Hotkey, out _);
    }

    public void OpenSettings(string? initialTab = null)
    {
        if (_settingsWindow is { IsVisible: true })
        {
            if (!string.IsNullOrEmpty(initialTab)) _settingsWindow.SelectTab(initialTab);
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_vm.Store, _vm.SettingsService, initialTab) { Owner = this };
        _settingsWindow.Closed += (_, _) =>
        {
            ReRegisterHotkey();
            _vm.ReloadGroups();
            (Application.Current as App)?.SyncDesktopGroups();
            (Application.Current as App)?.SyncBottomDock();
            _settingsWindow = null;
        };
        _settingsWindow.Show();
    }

    public void OpenCustomize(string? initialTab = null) => OpenSettings(initialTab ?? "groups");

    public void OpenGuide(int initialStep = 0)
    {
        if (_guideWindow is { IsVisible: true })
        {
            _guideWindow.Activate();
            return;
        }

        _guideWindow = new GuideWindow(_vm.SettingsService, initialStep) { Owner = this };
        _guideWindow.Closed += (_, _) => _guideWindow = null;
        _guideWindow.Show();
    }

    public void ExitApplication()
    {
        _exiting = true;
        _searchTimer.Stop();
        _hotkey?.Dispose();
        Close();
    }

    // ───────────────────────── 顶栏 ─────────────────────────

    private void UpdateSearchPlaceholder()
    {
        var hasText = !string.IsNullOrEmpty(SearchBox.Text);
        var focused = SearchBox.IsKeyboardFocusWithin;
        SearchPlaceholder.Visibility = hasText || focused ? Visibility.Collapsed : Visibility.Visible;
        ClearSearchBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_FocusChanged(object sender, KeyboardFocusChangedEventArgs e)
        => UpdateSearchPlaceholder();

    private void SearchPill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && IsDescendantOf(src, ClearSearchBtn)) return;
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text.Length;
        UpdateSearchPlaceholder();
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!SearchBox.IsKeyboardFocusWithin) return;
        if (e.OriginalSource is DependencyObject src && IsDescendantOf(src, SearchPill)) return;

        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, RootCard);
        UpdateSearchPlaceholder();
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        var current = node;
        while (current != null)
        {
            if (ReferenceEquals(current, ancestor)) return true;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateSearchPlaceholder();
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        _searchTimer.Stop();
        _vm.SearchText = "";
        SearchBox.Focus();
        UpdateSearchPlaceholder();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        Topmost = _pinned;
        if (_pinned)
        {
            PinButton.Foreground = (Brush)FindResource("AccentBrush");
            PinButton.Background = (Brush)FindResource("AccentSoftBrush");
            PinButton.BorderBrush = (Brush)FindResource("AccentBorderBrush");
        }
        else
        {
            PinButton.ClearValue(ForegroundProperty);
            PinButton.ClearValue(BackgroundProperty);
            PinButton.ClearValue(BorderBrushProperty);
        }
    }

    private void Customize_Click(object sender, RoutedEventArgs e) => OpenCustomize();

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Settings.CloseToTray)
        {
            HideToTray();
            return;
        }

        ((App)Application.Current).ExitApplication();
    }

    // ───────────────────────── 一级 / 二级菜单 ─────────────────────────

    private void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GroupList.SelectedItem is TopGroup group)
        {
            _vm.SelectedGroup = group;
            MoveNavSelectionPill(animate: _navPillReady);
        }
    }

    private void SideList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SideList.SelectedItem is SideNode node) _vm.SelectSide(node);
    }

    private void SideList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(SideList, source) is ListBoxItem item && !item.IsSelected)
        {
            SideList.SelectedItem = item.DataContext;
        }
    }

    private void Chevron_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SideNode node }) return;
        _vm.ToggleExpand(node);
        e.Handled = true;
    }

    private void AddMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var menu = (ContextMenu)FindResource(_vm.IsFilesGroup ? "AddMenuFiles" : "AddMenu");
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void AddShortcut_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.OpenFileDialog
        {
            Title = "选择要收进叠页的文件或应用",
            Multiselect = true,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        foreach (var file in dialog.FileNames) _vm.AddShortcut(file);
    }

    private async void ImportFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择要收进叠页的文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        await _vm.ImportPathsAsync(new[] { dialog.SelectedPath });
    }

    private void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = TextPromptWindow.Prompt(this, "新增网址", "例如 https://www.example.com");
        if (string.IsNullOrWhiteSpace(url)) return;
        _vm.AddUrl(url);
    }

    private void RenameSide_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSide is not { Kind: SideKind.Category } node) return;
        var result = TextPromptWindow.Prompt(this, "重命名分类", "只改显示名，不动磁盘文件夹。", node.Title);
        if (result == null) return;
        _vm.RenameCategory(node, result);
    }

    private void DeleteSide_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSide is { Kind: SideKind.Category } node) _vm.DeleteCategory(node);
    }

    private void OpenSideFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = _vm.SelectedSide switch
        {
            { Kind: SideKind.Category } node => _vm.GetCategoryRootPath(node.CategoryId ?? Guid.Empty),
            { Kind: SideKind.Folder } node => node.Path,
            { Kind: SideKind.Desktop } node => node.Path,
            _ => null,
        };

        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { /* 忽略 */ }
    }

    // ───────────────────────── 内容区 ─────────────────────────

    private void MoreMenu_Click(object sender, RoutedEventArgs e)
    {
        MoreImportFolderItem.Visibility = _vm.IsFilesGroup ? Visibility.Visible : Visibility.Collapsed;
        MoreListViewItem.IsChecked = _isListView;
        MoreSortNameItem.IsChecked = _vm.SortMode == SortMode.Name;
        MoreSortMtimeItem.IsChecked = _vm.SortMode == SortMode.Mtime;
        MoreSortSizeItem.IsChecked = _vm.SortMode == SortMode.Size;
        MoreSortUsageItem.IsChecked = _vm.SortMode == SortMode.Usage;

        MoreMenu.PlacementTarget = MoreBtn;
        MoreMenu.Placement = PlacementMode.Bottom;
        MoreMenu.IsOpen = true;
    }

    private void SortPick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        _vm.SortMode = tag switch
        {
            "Mtime" => SortMode.Mtime,
            "Size" => SortMode.Size,
            "Usage" => SortMode.Usage,
            _ => SortMode.Name,
        };
    }

    private void MoreListView_Click(object sender, RoutedEventArgs e) => SetListView(!_isListView);

    private void SetListView(bool isList)
    {
        _isListView = isList;
        ItemGrid.Visibility = isList ? Visibility.Collapsed : Visibility.Visible;
        ItemList.Visibility = isList ? Visibility.Visible : Visibility.Collapsed;
        MoreListViewItem.IsChecked = isList;
        Dispatcher.BeginInvoke(UpdateAppFadeMask, DispatcherPriority.Loaded);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await _vm.RefreshAsync();

    private void CancelImport_Click(object sender, RoutedEventArgs e) => _vm.CancelImport();

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            if (_vm.IsFilesGroup)
            {
                await _vm.ImportPathsAsync(paths);
            }
            else
            {
                foreach (var path in paths) _vm.AddShortcut(path);
            }
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.Text) && e.Data.GetData(DataFormats.Text) is string text)
        {
            text = text.Trim();
            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                _vm.AddUrl(text);
            }
        }
    }

    private void ItemGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenClicked(ItemGrid, e);

    private void ItemList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenClicked(ItemList, e);

    private static void OpenClicked(ListBox host, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(host, source) is ListBoxItem { DataContext: ItemVM item })
        {
            if (host.DataContext is MainViewModel vm) vm.Open(item);
        }
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox host || e.OriginalSource is not DependencyObject source) return;
        e.Handled = true;

        if (ItemsControl.ContainerFromElement(host, source) is ListBoxItem item)
        {
            if (!item.IsSelected)
            {
                host.SelectedItems.Clear();
                item.IsSelected = true;
            }

            OpenContextMenu(host, "ItemMenu");
            return;
        }

        OpenContextMenu(host, _vm.IsFilesGroup ? "EmptyMenuFiles" : "EmptyMenu");
    }

    private void OpenContextMenu(ListBox host, string key)
    {
        var menu = (ContextMenu)FindResource(key);

        if (key == "ItemMenu")
        {
            var assign = menu.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Tag as string) == "assign-root");
            var selected = host.SelectedItems.Cast<ItemVM>().ToList();

            if (assign != null)
            {
                if (selected.Count == 1 && selected[0].Model.IsInstalledApp)
                {
                    assign.Items.Clear();
                    foreach (var grp in _vm.CustomGroups)
                    {
                        var mi = new MenuItem { Header = grp.Title, Tag = grp.Key };
                        mi.Click += MenuAssign_Click;
                        assign.Items.Add(mi);
                    }

                    assign.Items.Add(new Separator());
                    var clearItem = new MenuItem { Header = "取消手动归类", Tag = "assign-none" };
                    clearItem.Click += MenuAssign_Click;
                    assign.Items.Add(clearItem);
                    assign.Visibility = Visibility.Visible;
                }
                else
                {
                    assign.Visibility = Visibility.Collapsed;
                }
            }
        }

        menu.PlacementTarget = host;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // ───────────────────────── 右键菜单 ─────────────────────────

    private List<ItemVM> MenuSelection(object sender)
    {
        if (sender is not MenuItem menuItem) return new List<ItemVM>();

        ContextMenu? menu = null;
        DependencyObject? current = menuItem;

        while (current != null)
        {
            if (current is ContextMenu found)
            {
                menu = found;
                break;
            }

            current = current is MenuItem item
                ? item.Parent ?? ItemsControl.ItemsControlFromItemContainer(item)
                : LogicalTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent;
        }

        return menu?.PlacementTarget is ListBox listBox
            ? listBox.SelectedItems.Cast<ItemVM>().ToList()
            : new List<ItemVM>();
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        var first = MenuSelection(sender).FirstOrDefault();
        if (first != null) _vm.Open(first);
    }

    private void MenuReveal_Click(object sender, RoutedEventArgs e)
    {
        var first = MenuSelection(sender).FirstOrDefault();
        if (first != null) _vm.Reveal(first);
    }

    private void MenuOpenWith_Click(object sender, RoutedEventArgs e)
    {
        var first = MenuSelection(sender).FirstOrDefault();
        if (first != null) _vm.OpenWith(first);
    }

    private void MenuAssign_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string group }) return;
        var items = MenuSelection(sender);
        if (items.Count != 1) return;
        _vm.SetAppGroup(items[0], group == "assign-none" ? null : group);
    }

    private void MenuRemove_Click(object sender, RoutedEventArgs e)
    {
        var items = MenuSelection(sender);
        if (items.Count == 1) _vm.Remove(items[0]);
        else if (items.Count > 1) _vm.RemoveMany(items);
    }

    // ───────────────────────── 键盘 ─────────────────────────

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5)
        {
            await _vm.RefreshAsync();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin)
        {
            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Clear();
            }
            else
            {
                Keyboard.ClearFocus();
                FocusManager.SetFocusedElement(this, RootCard);
                UpdateSearchPlaceholder();
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && SearchBox.IsKeyboardFocusWithin)
        {
            _searchTimer.Stop();
            _vm.SearchText = SearchBox.Text;
            TryOpenTypedTarget();
            e.Handled = true;
            return;
        }

        if (SearchBox.IsKeyboardFocusWithin) return;

        var selected = (ItemGrid.SelectedItems.Count > 0 ? ItemGrid.SelectedItems : ItemList.SelectedItems)
            .Cast<ItemVM>()
            .ToList();

        if (e.Key == Key.Enter && selected.Count == 1)
        {
            _vm.Open(selected[0]);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && selected.Count > 0)
        {
            if (selected.Count == 1) _vm.Remove(selected[0]);
            else _vm.RemoveMany(selected);
            e.Handled = true;
        }
    }

    private void TryOpenTypedTarget()
    {
        var text = SearchBox.Text.Trim();
        if (text.Length == 0) return;

        var isUrl = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        if (!isUrl && !File.Exists(text) && !Directory.Exists(text)) return;

        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(text) { UseShellExecute = true }); }
        catch { /* 忽略 */ }
    }

    // ───────────────────────── 截图（开发与视觉验收用） ─────────────────────────

    private async Task ExportScreenshotIfRequestedAsync()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, "--screenshot");
        if (index < 0 || index + 1 >= args.Length) return;

        var path = args[index + 1];

        if (args.Contains("--dark")) ThemeManager.Apply(true, force: true);
        else if (args.Contains("--light")) ThemeManager.Apply(false, force: true);

        if (args.Contains("--sidebar-capsule")) ApplySidebarStyle(SidebarStyle.Capsule);
        else if (args.Contains("--sidebar-classic")) ApplySidebarStyle(SidebarStyle.Classic);

        var groupIndex = Array.IndexOf(args, "--group");
        if (groupIndex >= 0 && groupIndex + 1 < args.Length)
        {
            var target = _vm.Groups.FirstOrDefault(g => g.Key == args[groupIndex + 1]);
            if (target != null)
            {
                GroupList.SelectedItem = target;
                _vm.SelectedGroup = target;
            }
        }

        if (args.Contains("--list"))
        {
            SetListView(true);
        }

        if (args.Contains("--guide"))
        {
            var step = 0;
            var stepIdx = Array.IndexOf(args, "--step");
            if (stepIdx >= 0 && stepIdx + 1 < args.Length && int.TryParse(args[stepIdx + 1], out var parsed))
            {
                step = Math.Clamp(parsed - 1, 0, 3);
            }

            var guide = new GuideWindow(_vm.SettingsService, step) { Owner = this };
            guide.Show();
            await Task.Delay(400);
            SaveVisual(guide.Content as FrameworkElement, path);
            guide.Close();
            _exiting = true;
            Close();
            return;
        }

        if (args.Contains("--settings") || args.Contains("--customize"))
        {
            var tab = args.Contains("--groups-tab")
                ? "groups"
                : args.Contains("--apps-tab")
                    ? "apps"
                    : args.Contains("--dock-tab")
                        ? "dock"
                        : args.Contains("--desktop-tab")
                            ? "desktop"
                            : args.Contains("--customize") ? "groups" : "general";

            var dialog = new SettingsWindow(_vm.Store, _vm.SettingsService, tab) { Owner = this };
            dialog.Show();
            await Task.Delay(700);
            SaveVisual(dialog.Content as FrameworkElement, path);
            dialog.Close();
            _exiting = true;
            Close();
            return;
        }

        await Task.Delay(900);
        // 截图前同步加载前 40 个可见图标，确保截图画面饱满
        foreach (var item in _vm.VisibleItems.Take(40)) item.EnsureIconSync();
        await Task.Delay(250);

        var scrollIndex = Array.IndexOf(args, "--scroll");
        if (scrollIndex >= 0 && scrollIndex + 1 < args.Length && double.TryParse(args[scrollIndex + 1], out var scrollOffset))
        {
            var host = _isListView ? ItemList : ItemGrid;
            host.UpdateLayout();
            var scrollViewer = FindVisualChild<ScrollViewer>(host);
            scrollViewer?.ScrollToVerticalOffset(scrollOffset);
            host.UpdateLayout();
            await Task.Delay(120);
        }

        UpdateSearchBlurViewport();
        UpdateAppFadeMask();
        MoveNavSelectionPill(animate: false);
        await Task.Delay(80);

        try
        {
            SaveVisual(Content as FrameworkElement, path);
        }
        catch (Exception ex)
        {
            DebugLog.Write("截图失败: " + ex);
        }

        _exiting = true;
        Close();
    }

    private static void SaveVisual(FrameworkElement? content, string path)
    {
        if (content == null) return;
        content.UpdateLayout();

        var width = (int)Math.Ceiling(content.ActualWidth);
        var height = (int)Math.Ceiling(content.ActualHeight);
        if (width <= 0 || height <= 0) return;

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var stream = File.Create(path);
        encoder.Save(stream);
        DebugLog.Write("截图：已保存 " + path);
    }
}

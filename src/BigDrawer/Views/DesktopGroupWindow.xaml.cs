using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BigDrawer.Models;
using BigDrawer.Services;
using BigDrawer.ViewModels;

namespace BigDrawer.Views;

/// <summary>
/// 液态玻璃桌面分组框（可在设置或托盘菜单中开关）：
/// 支持悬停展开、拖拽移动、锁定位置、宽度调整、拖入文件自动收纳到本分组。
/// </summary>
public partial class DesktopGroupWindow : Window
{
    private const double DefaultWidth = 188;
    private const double MinPanelWidth = 160;
    private const double MaxPanelWidth = 680;
    private const double CollapsedHeight = 42;

    private readonly LibraryStore _store;
    private readonly SettingsService _settings;
    private readonly bool _previewMode;
    private GroupConfig _config;

    private double _width = DefaultWidth;
    private bool _collapsed = true;
    private bool _locked;
    private bool _hoverOpen;
    private bool _loaded;
    private bool _waitingForApps;
    private int _columns = 2;
    private List<ItemVM> _entries = new();

    private DispatcherTimer? _closeTimer;

    public DesktopGroupWindow(LibraryStore store, SettingsService settings, GroupConfig config, bool previewMode = false)
    {
        InitializeComponent();
        WindowChromeHelper.Attach(this, Card, cornerRadius: 12, resizable: false);

        _store = store;
        _settings = settings;
        _config = config;
        _previewMode = previewMode;

        UpdateConfig(config);

        Loaded += OnLoaded;
        MouseEnter += OnMouseEnter;
        MouseLeave += OnMouseLeave;
    }

    public string GroupKey => _config.Key;

    public bool IsLocked => _locked;

    public void UpdateConfig(GroupConfig config)
    {
        _config = config;
        TitleText.Text = config.Title;
        Title = config.Title;
        GroupIcon.Data = Geometry.Parse(IconCatalog.GetPath(config.IconKey));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Refresh();

        var layout = GetLayout();
        _collapsed = !_previewMode && layout.Collapsed;
        _locked = layout.Locked;
        _width = layout.Width > 0 ? Math.Clamp(layout.Width, MinPanelWidth, MaxPanelWidth) : DefaultWidth;
        if (_previewMode) _width = 248;

        UpdateLockVisual();
        ApplyCollapsedState(animate: false);
        ApplyPosition(layout);

        _loaded = true;
    }

    private GroupLayout GetLayout()
    {
        var groups = _settings.Current.DesktopGroups;
        if (!groups.TryGetValue(_config.Key, out var layout))
        {
            layout = new GroupLayout();
            groups[_config.Key] = layout;
        }
        return layout;
    }

    private void ApplyPosition(GroupLayout layout)
    {
        var area = SystemParameters.WorkArea;
        if (double.IsNaN(layout.X) || double.IsNaN(layout.Y))
        {
            var ordered = GroupContent.GetOrderedGroups(_store.Data).Where(g => g.ShowOnDesktop).ToList();
            var index = ordered.FindIndex(g => string.Equals(g.Key, _config.Key, StringComparison.OrdinalIgnoreCase));
            if (index < 0) index = 0;

            Left = Math.Min(area.Right - _width - 16, area.Left + 24 + index * (_width + 14));
            Top = area.Top + 20;
        }
        else
        {
            Left = Math.Clamp(layout.X, area.Left, Math.Max(area.Left, area.Right - _width));
            Top = Math.Clamp(layout.Y, area.Top, Math.Max(area.Top, area.Bottom - 60));
        }
    }

    public void ResetPosition(int index)
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Min(area.Right - _width - 16, area.Left + 24 + index * (_width + 14));
        Top = area.Top + 20;
        SaveLayout();
    }

    public void Refresh()
    {
        if (!InstalledAppsService.HasCache)
        {
            var localOnly = new List<ItemVM>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _store.Data.Items)
            {
                if (!string.Equals(item.Group, _config.Key, StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(item.Path)) continue;
                localOnly.Add(new ItemVM(item));
            }

            _entries = localOnly;
            ItemsHost.ItemsSource = _entries;
            CountBadge.Text = _entries.Count.ToString();
            ApplyColumns();

            if (!_waitingForApps)
            {
                _waitingForApps = true;
                _ = InstalledAppsService.GetAllAsync().ContinueWith(_ =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _waitingForApps = false;
                        if (IsLoaded) Refresh();
                    }), DispatcherPriority.Background);
                }, TaskScheduler.Default);
            }
            return;
        }

        _entries = GroupContent.Build(_store, _config.Key);
        ItemsHost.ItemsSource = _entries;
        CountBadge.Text = _entries.Count.ToString();
        ApplyColumns();
    }

    public void SetCollapsed(bool collapsed)
    {
        _collapsed = collapsed;
        ApplyCollapsedState(animate: true);
        SaveLayout();
    }

    public void SetLocked(bool locked)
    {
        _locked = locked;
        UpdateLockVisual();
        SaveLayout();
    }

    private void ApplyCollapsedState(bool animate)
    {
        var expanded = !_collapsed;
        _hoverOpen = false;

        ContentBox.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        ArrowIcon.Data = Geometry.Parse(expanded ? IconCatalog.ChevronUp : IconCatalog.ChevronDown);

        SetWidth(_width, animate);
    }

    private void SetWidth(double width, bool animate = false)
    {
        _width = Math.Clamp(width, MinPanelWidth, MaxPanelWidth);

        Card.Width = _width;
        MinWidth = _width;
        MaxWidth = _width;
        Width = _width;

        ApplyColumns();

        var expanded = !_collapsed || _hoverOpen;
        var targetHeight = expanded ? ComputeExpandedHeight() : CollapsedHeight;
        if (animate) AnimateHeight(targetHeight);
        else
        {
            BeginAnimation(HeightProperty, null);
            Height = targetHeight;
        }

        UpdateLayout();
    }

    private void AnimateHeight(double target)
    {
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(HeightProperty, animation);
    }

    private void ApplyColumns()
    {
        var grid = FindChild<UniformGrid>(ItemsHost);
        if (grid == null) return;

        _columns = Math.Clamp((int)((_width - 14) / 76), 2, 8);
        grid.Columns = _columns;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private double ComputeExpandedHeight()
    {
        var count = ItemsHost.Items.Count;
        var columns = Math.Max(2, _columns);
        var rows = Math.Max(1, (int)Math.Ceiling(count / (double)columns));
        return Math.Min(42 + rows * 68 + 10, 448);
    }

    // ───────── 悬停展开 / 收起 ─────────

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        if (!_collapsed) return;
        _hoverOpen = true;
        _closeTimer?.Stop();

        ContentBox.Visibility = Visibility.Visible;
        ArrowIcon.Data = Geometry.Parse(IconCatalog.ChevronUp);
        SetWidth(_width, animate: true);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_hoverOpen) return;

        _closeTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _closeTimer.Tick -= CloseTimer_Tick;
        _closeTimer.Tick += CloseTimer_Tick;
        _closeTimer.Stop();
        _closeTimer.Start();
    }

    private void CloseTimer_Tick(object? sender, EventArgs e)
    {
        _closeTimer?.Stop();
        if (IsMouseOver) return;
        _hoverOpen = false;
        ApplyCollapsedState(animate: true);
    }

    // ───────── 交互 ─────────

    private void Collapse_Click(object sender, RoutedEventArgs e) => SetCollapsed(!_collapsed);

    private void Lock_Click(object sender, RoutedEventArgs e) => SetLocked(!_locked);

    private void UpdateLockVisual()
    {
        LockIcon.Data = Geometry.Parse(_locked ? IconCatalog.Lock : IconCatalog.Unlock);
        LockBtn.ToolTip = _locked ? "已锁定位置，点击解锁" : "点击锁定位置";
        LockIcon.Stroke = _locked
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("MutedBrush");
    }

    private void RightResize_DragDelta(object sender, DragDeltaEventArgs e)
        => SetWidth(_width + e.HorizontalChange, animate: false);

    private void LeftResize_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var target = _width - e.HorizontalChange;
        if (target < MinPanelWidth) return;
        Left += e.HorizontalChange;
        SetWidth(target, animate: false);
    }

    private void Resize_DragCompleted(object sender, DragCompletedEventArgs e) => SaveLayout();

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_locked || e.LeftButton != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { /* 忽略 */ }
        SaveLayout();
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        foreach (var path in paths)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            var item = LibraryImporter.AddSingleEntry(_store.Data, path);
            if (item == null) continue;
            item.Group = _config.Key;
            item.CategoryId = null;
        }

        _store.Save();
        Refresh();
        (Application.Current as App)?.NotifyGroupsChanged();
    }

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ItemVM item }) return;
        if (!Launcher.Open(item.Model)) return;
        item.Model.LastOpened = DateTime.Now;
        item.Model.LaunchCount++;
        _store.Save();
    }

    private void MenuShowMain_Click(object sender, RoutedEventArgs e)
        => (Application.Current.MainWindow as MainWindow)?.ShowFromTray();

    private void MenuCustomize_Click(object sender, RoutedEventArgs e)
        => (Application.Current as App)?.OpenCustomizeFromOutside("desktop");

    private void MenuDisableDesktop_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.ShowDesktopGroups = false;
        _settings.Save();
        (Application.Current as App)?.SyncDesktopGroups();
    }

    public void EnsureIconsLoadedForShot()
    {
        foreach (var item in _entries.Take(16)) item.EnsureIconSync();
    }

    public void SaveShot(string path)
    {
        UpdateLayout();
        Card.Measure(new Size(Width, double.PositiveInfinity));
        Card.Arrange(new Rect(0, 0, Width, Math.Max(Height, Card.DesiredSize.Height)));
        UpdateLayout();

        var width = Math.Max(1, (int)Math.Ceiling(Card.ActualWidth > 0 ? Card.ActualWidth : Width));
        var height = Math.Max(1, (int)Math.Ceiling(Card.ActualHeight));

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Card);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public void SaveLayout()
    {
        if (!_loaded || _previewMode) return;

        var layout = GetLayout();
        layout.X = Left;
        layout.Y = Top;
        layout.Collapsed = _collapsed;
        layout.Locked = _locked;
        layout.Width = _width;

        _settings.Save();
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BigDrawer.Models;
using BigDrawer.Services;

namespace BigDrawer.Views;

/// <summary>
/// 大抽屉自绘的紧凑透明后台应用栏（定位在底部应用栏正上方）。
/// 绝不唤出或触碰已隐藏的 Windows 任务栏。
/// </summary>
public partial class BackgroundTrayWindow : Window
{
    private readonly bool _previewMode;
    private bool _contextMenuOpen;

    public BackgroundTrayWindow(bool previewMode = false)
    {
        InitializeComponent();
        WindowChromeHelper.Attach(this, ShellBorder, cornerRadius: 12, resizable: false);

        _previewMode = previewMode;

        Deactivated += (_, _) =>
        {
            if (!_previewMode && !_contextMenuOpen) Hide();
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !_previewMode) Hide();
        };
    }

    public void RefreshApps()
    {
        var apps = BackgroundAppsService.GetRunningBackgroundApps();
        AppsHost.ItemsSource = apps;
        AppsHost.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayout();
    }

    public void LoadSamplesForShot()
    {
        var apps = BackgroundAppsService.GetRunningBackgroundApps();
        if (apps.Count < 4)
        {
            foreach (var sample in new[]
                     {
                         Environment.ExpandEnvironmentVariables(@"%WINDIR%\explorer.exe"),
                         Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\notepad.exe"),
                         Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\calc.exe"),
                         Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\Taskmgr.exe"),
                         Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\mspaint.exe"),
                     })
            {
                if (!File.Exists(sample)) continue;
                if (apps.Any(a => string.Equals(a.ExePath, sample, StringComparison.OrdinalIgnoreCase))) continue;

                apps.Add(new BackgroundAppEntry
                {
                    ProcessId = 0,
                    ProcessName = Path.GetFileNameWithoutExtension(sample),
                    ExePath = sample,
                    DisplayName = Path.GetFileNameWithoutExtension(sample),
                    Icon = IconService.Get(sample, ItemKind.App, "exe"),
                });
            }
        }

        AppsHost.ItemsSource = apps;
        AppsHost.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayout();
    }

    public void ShowAbove(FrameworkElement anchorButton, FrameworkElement dockBounds)
    {
        RefreshApps();

        // 确保按新内容测量出精确尺寸
        ShellBorder.Measure(new Size(380, double.PositiveInfinity));
        var desired = ShellBorder.DesiredSize;
        var w = Math.Max(48, desired.Width > 0 ? desired.Width : ActualWidth);
        var h = Math.Max(38, desired.Height > 0 ? desired.Height : ActualHeight);

        var fromDevice = PresentationSource.FromVisual(dockBounds)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var anchorCenterDip = fromDevice.Transform(anchorButton.PointToScreen(new Point(anchorButton.ActualWidth / 2.0, 0)));
        var dockTopDip = fromDevice.Transform(dockBounds.PointToScreen(new Point(0, 0))).Y;
        var dockBottomDip = fromDevice.Transform(dockBounds.PointToScreen(new Point(0, dockBounds.ActualHeight))).Y;

        var area = SystemParameters.WorkArea;
        var targetLeft = Math.Clamp(anchorCenterDip.X - w / 2.0, area.Left + 8, Math.Max(area.Left + 8, area.Right - w - 8));
        var targetTop = dockTopDip - h - 8;
        if (targetTop < area.Top + 8)
        {
            targetTop = dockBottomDip + 8;
        }

        Left = targetLeft;
        Top = targetTop;

        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        ShellBorder.BeginAnimation(OpacityProperty, null);
        SlideTransform.Y = 6;
        ShellBorder.Opacity = 0;

        if (!IsVisible) Show();
        Activate();
        Topmost = true;

        var slide = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var fade = new DoubleAnimation(1, TimeSpan.FromMilliseconds(110))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        SlideTransform.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
        ShellBorder.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void AppBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BackgroundAppEntry entry }) return;
        Hide();
        BackgroundAppsService.ActivateApp(entry);
    }

    private void AppBtn_PreviewRightMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { Tag: BackgroundAppEntry entry } btn) return;
        e.Handled = true;

        var menu = new ContextMenu();
        if (entry.IsSelf)
        {
            AddMenuItem(menu, "打开叠页", () =>
            {
                Hide();
                (Application.Current.MainWindow as MainWindow)?.ShowFromTray();
            });
            AddMenuItem(menu, "设置…", () =>
            {
                Hide();
                (Application.Current.MainWindow as MainWindow)?.OpenSettings();
            });
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "退出叠页", () =>
            {
                Hide();
                (Application.Current as App)?.ExitApplication();
            });
        }
        else
        {
            AddMenuItem(menu, "打开主窗口", () =>
            {
                Hide();
                BackgroundAppsService.ActivateApp(entry);
            });
            AddMenuItem(menu, "打开所在文件夹", () =>
            {
                Hide();
                BackgroundAppsService.RevealLocation(entry);
            });
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "关闭程序", async () =>
            {
                BackgroundAppsService.CloseApp(entry, force: false);
                await Task.Delay(350);
                if (IsVisible) RefreshApps();
            });
            AddMenuItem(menu, "强制结束进程", async () =>
            {
                BackgroundAppsService.CloseApp(entry, force: true);
                await Task.Delay(250);
                if (IsVisible) RefreshApps();
            });
        }

        _contextMenuOpen = true;
        menu.Closed += (_, _) =>
        {
            _contextMenuOpen = false;
            if (!_previewMode && !IsActive) Hide();
        };

        menu.PlacementTarget = btn;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private static void AddMenuItem(ContextMenu menu, string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        menu.Items.Add(item);
    }

    public void SaveShot(string path)
    {
        UpdateLayout();
        ShellBorder.Measure(new Size(380, double.PositiveInfinity));
        ShellBorder.Arrange(new Rect(ShellBorder.DesiredSize));
        UpdateLayout();

        var width = Math.Max(1, (int)Math.Ceiling(ShellBorder.ActualWidth > 0 ? ShellBorder.ActualWidth : ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(ShellBorder.ActualHeight > 0 ? ShellBorder.ActualHeight : ActualHeight));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new LinearGradientBrush(
                Color.FromRgb(0x09, 0x1E, 0x5C),
                Color.FromRgb(0x06, 0x10, 0x36),
                new Point(0, 0),
                new Point(1, 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, width + 32, height + 32));
            var vb = new VisualBrush(ShellBorder) { Stretch = Stretch.None };
            dc.DrawRectangle(vb, null, new Rect(16, 16, width, height));
        }

        var bitmap = new RenderTargetBitmap(width + 32, height + 32, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}

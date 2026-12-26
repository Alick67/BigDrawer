using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BigDrawer.Services;

namespace BigDrawer.Views;

/// <summary>
/// 首次使用 4 步精简操作指引（也可在「设置 → 常规与外观」中随时重新打开）。
/// </summary>
public partial class GuideWindow : Window
{
    private sealed record GuideStep(
        string Title,
        string Subtitle,
        string Bullet1,
        string Bullet2,
        string Bullet3);

    private static readonly GuideStep[] Steps =
    [
        new(
            "一体式应用抽屉",
            "主界面固定居中展示，轻巧搜索、即点即开。",
            "点击底部栏菜单按钮或按 Ctrl+Alt+D 居中呼出，再点或点 × 收起",
            "顶栏搜索支持应用名与拼音首字母，向下滚动时图标柔和模糊穿过",
            "左侧切换分类，右键任意应用可快速归类、打开所在目录或移出"),
        new(
            "底部悬浮应用栏",
            "常用软件一键直达，锁定在桌面上不被显示桌面隐藏。",
            "未锁定时按住左侧抓手拖动，按住 Shift 自动在桌面 X 轴居中",
            "支持直接拖入桌面图标，也可在设置里从已有应用快速增删排序",
            "锁定后右键软件图标即弹出原生系统右键菜单，右键栏内空白可设边框"),
        new(
            "轻量后台应用栏",
            "点击底部栏右侧仪表盘小图标，在叠页上方查看运行中的后台软件。",
            "自绘紧凑玻璃小栏，完全不会唤出已隐藏的 Windows 任务栏",
            "图标保持 Windows 默认小尺寸，排布简洁不遮挡桌面视野",
            "左键点击唤醒对应程序主窗口，右键可定位文件位置或安全退出"),
        new(
            "分区域统一设置中心",
            "所有个性化与管理功能集中在一个窗口，切换不跳转、修改即时生效。",
            "右上角 ··· → 设置，按 5 个区域清晰分类管理",
            "可自由调整主题、透明度、主界面尺寸与「抽纸展开 / 直接显示」",
            "可在设置中随时增删一级分类、批量归类应用及开关桌面分组框"),
    ];

    private readonly SettingsService _settings;
    private int _stepIndex;

    public GuideWindow(SettingsService settings, int initialStep = 0)
    {
        InitializeComponent();
        WindowChromeHelper.Attach(this, RootCard, cornerRadius: 22, resizable: false);

        _settings = settings;
        _stepIndex = Math.Clamp(initialStep, 0, Steps.Length - 1);
        ApplyStep(animate: false);
    }

    private void ApplyStep(bool animate)
    {
        var step = Steps[_stepIndex];
        StepBadgeText.Text = $"{_stepIndex + 1} / {Steps.Length}";
        StepTitleText.Text = step.Title;
        StepSubtitleText.Text = step.Subtitle;
        Bullet1Text.Text = step.Bullet1;
        Bullet2Text.Text = step.Bullet2;
        Bullet3Text.Text = step.Bullet3;

        PreviewMain.Visibility = _stepIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewDock.Visibility = _stepIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        PreviewTray.Visibility = _stepIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        PreviewSettings.Visibility = _stepIndex == 3 ? Visibility.Visible : Visibility.Collapsed;

        PrevBtn.Visibility = _stepIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        NextBtn.Content = _stepIndex == Steps.Length - 1 ? "开始使用" : "下一步";
        SkipBtn.Visibility = _stepIndex == Steps.Length - 1 ? Visibility.Collapsed : Visibility.Visible;

        var dots = new[] { Dot0, Dot1, Dot2, Dot3 };
        var activeBrush = (Brush)FindResource("AccentBrush");
        var idleBrush = (Brush)FindResource("HoverBrush");
        for (var i = 0; i < dots.Length; i++)
        {
            dots[i].Width = i == _stepIndex ? 22 : 6;
            dots[i].Background = i == _stepIndex ? activeBrush : idleBrush;
        }

        if (!animate) return;

        StepSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        StepContentHost.BeginAnimation(OpacityProperty, null);
        StepSlideTransform.Y = 6;
        StepContentHost.Opacity = 0.25;

        var slide = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var fade = new DoubleAnimation(1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        StepSlideTransform.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
        StepContentHost.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_stepIndex <= 0) return;
        _stepIndex--;
        ApplyStep(animate: true);
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_stepIndex < Steps.Length - 1)
        {
            _stepIndex++;
            ApplyStep(animate: true);
            return;
        }

        Close();
    }

    private void Dot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var target)) return;
        if (target == _stepIndex || target < 0 || target >= Steps.Length) return;

        _stepIndex = target;
        ApplyStep(animate: true);
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Close();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Right && _stepIndex < Steps.Length - 1)
        {
            _stepIndex++;
            ApplyStep(animate: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Left && _stepIndex > 0)
        {
            _stepIndex--;
            ApplyStep(animate: true);
            e.Handled = true;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* 忽略 */ }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_settings.Current.HasCompletedGuide)
        {
            _settings.Current.HasCompletedGuide = true;
            _settings.Save();
        }

        base.OnClosed(e);
    }
}

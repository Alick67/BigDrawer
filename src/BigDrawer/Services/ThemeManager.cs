using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace BigDrawer.Services;

/// <summary>
/// 主题管理：浅色 / 深色 / 按时间自动切换。
/// 主界面与桌面分组框拥有两套完全独立的透明度，纯透明分层直透下层画面且失焦不变色。
/// </summary>
public static class ThemeManager
{
    private static AppSettings? _settings;
    private static DispatcherTimer? _timer;
    private static double _mainOpacity = 0.52;
    private static double _desktopGroupOpacity = 0.45;

    private static readonly (string Key, double Factor)[] MainBrushes =
    {
        ("SurfaceBrush", 0.92),
        ("SidebarBrush", 1.00),
        ("WindowBrush",  1.02),
        ("HeaderBrush",  1.08),
        ("DialogBrush",  1.20),
    };

    private const string MenuBrushKey = "MenuBrush";
    private const string DesktopGroupBrushKey = "DesktopGroupBrush";

    public static bool IsDark { get; private set; }

    public static event EventHandler? Changed;

    public static void Init(AppSettings settings)
    {
        _settings = settings;
        _mainOpacity = Math.Clamp(settings.Opacity, 0.15, 1.0);
        _desktopGroupOpacity = Math.Clamp(settings.DesktopGroupOpacity, 0.15, 1.0);
        Apply(Resolve(settings), force: true);

        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += (_, _) =>
        {
            if (settings.ThemeMode != ThemeMode.Auto) return;
            Apply(Resolve(settings));
        };
        _timer.Start();
    }

    public static bool Resolve(AppSettings settings) => settings.ThemeMode switch
    {
        ThemeMode.Light => false,
        ThemeMode.Dark => true,
        _ => !settings.IsLightPeriod(DateTime.Now),
    };

    public static void Apply(bool dark, bool force = false)
    {
        if (!force && dark == IsDark) return;
        IsDark = dark;

        var app = Application.Current;
        if (app == null) return;

        var source = dark ? "Themes/Dark.xaml" : "Themes/Light.xaml";
        var dictionary = new ResourceDictionary { Source = new Uri(source, UriKind.Relative) };

        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d =>
            d.Source?.OriginalString.Contains("Themes/", StringComparison.OrdinalIgnoreCase) == true);

        if (existing != null)
        {
            var index = merged.IndexOf(existing);
            merged.RemoveAt(index);
            merged.Insert(index, dictionary);
        }
        else
        {
            merged.Insert(0, dictionary);
        }

        ApplyMainOpacityOverrides();
        ApplyDesktopGroupOpacityOverride();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetMainOpacity(double opacity)
    {
        _mainOpacity = Math.Clamp(opacity, 0.15, 1.0);
        ApplyMainOpacityOverrides();
    }

    public static void SetDesktopGroupOpacity(double opacity)
    {
        _desktopGroupOpacity = Math.Clamp(opacity, 0.15, 1.0);
        ApplyDesktopGroupOpacityOverride();
    }

    private static void ApplyMainOpacityOverrides()
    {
        var app = Application.Current;
        if (app == null) return;

        foreach (var (key, _) in MainBrushes) app.Resources.Remove(key);
        app.Resources.Remove(MenuBrushKey);

        if (_mainOpacity < 0.999)
        {
            foreach (var (key, factor) in MainBrushes)
            {
                OverrideAlpha(app, key, Math.Clamp(_mainOpacity * factor, 0.12, 1.0));
            }
        }

        OverrideAlpha(app, MenuBrushKey, Math.Max(0.88, _mainOpacity));
    }

    private static void ApplyDesktopGroupOpacityOverride()
    {
        var app = Application.Current;
        if (app == null) return;

        app.Resources.Remove(DesktopGroupBrushKey);
        if (_desktopGroupOpacity >= 0.999) return;

        OverrideAlpha(app, DesktopGroupBrushKey, _desktopGroupOpacity);
    }

    private static void OverrideAlpha(Application app, string key, double alpha)
    {
        if (app.TryFindResource(key) is not SolidColorBrush brush) return;

        var color = brush.Color;
        color.A = (byte)Math.Round(255 * Math.Clamp(alpha, 0.0, 1.0));

        var translucent = new SolidColorBrush(color);
        translucent.Freeze();
        app.Resources[key] = translucent;
    }

    public static void Refresh()
    {
        if (_settings == null) return;
        Apply(Resolve(_settings));
        ApplyMainOpacityOverrides();
        ApplyDesktopGroupOpacityOverride();
    }
}

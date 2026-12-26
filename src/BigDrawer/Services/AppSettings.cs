using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BigDrawer.Services;

public enum ThemeMode { Light, Dark, Auto }

public enum SidebarStyle { Classic, Capsule }

/// <summary>用户可调设置，落盘到数据目录的 settings.json。</summary>
public sealed class AppSettings
{
    /// <summary>浅色 / 深色 / 按时间自动切换。</summary>
    public ThemeMode ThemeMode { get; set; } = ThemeMode.Auto;

    /// <summary>自动模式下，从几点开始用浅色（HH:mm）。</summary>
    public string LightStart { get; set; } = "06:30";

    /// <summary>自动模式下，从几点开始用深色（HH:mm）。</summary>
    public string LightEnd { get; set; } = "18:30";

    public const double MinMainWidth = 780;
    public const double MaxMainWidth = 1480;
    public const double DefaultMainWidth = 1040;
    public const double MinMainHeight = 480;
    public const double MaxMainHeight = 920;
    public const double DefaultMainHeight = 660;

    /// <summary>主界面背景不透明度 0.15 - 1.0。</summary>
    public double Opacity { get; set; } = 0.52;

    /// <summary>桌面分组框背景不透明度 0.15 - 1.0（与主界面独立计算）。</summary>
    public double DesktopGroupOpacity { get; set; } = 0.45;

    /// <summary>主界面宽度（像素 DIP）。</summary>
    public double MainWindowWidth { get; set; } = DefaultMainWidth;

    /// <summary>主界面高度（像素 DIP）。</summary>
    public double MainWindowHeight { get; set; } = DefaultMainHeight;

    /// <summary>主界面呼出/关闭是否启用「抽纸式」平滑展开动画。</summary>
    public bool MainPullAnimation { get; set; } = true;

    /// <summary>主界面左侧导航栏样式（标准 / 极简胶囊）。</summary>
    public SidebarStyle SidebarStyle { get; set; } = SidebarStyle.Classic;

    /// <summary>点关闭时隐藏到托盘而不是退出。</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>呼出主窗口的全局快捷键。</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+D";

    /// <summary>是否在桌面上启用可折叠的液态玻璃分组框。</summary>
    public bool ShowDesktopGroups { get; set; }

    /// <summary>是否显示底部悬浮应用栏。</summary>
    public bool ShowBottomDock { get; set; } = true;

    /// <summary>底部应用栏是否显示玻璃边框（默认 false 为无框极简风）。</summary>
    public bool BottomDockShowBorder { get; set; }

    /// <summary>是否锁定底部应用栏位置（未锁定前可自由拖动）。</summary>
    public bool BottomDockLocked { get; set; }

    /// <summary>底部应用栏是否置顶显示。</summary>
    public bool BottomDockTopmost { get; set; }

    /// <summary>底部应用栏屏幕坐标；NaN 表示自动居中于工作区底部。</summary>
    public double BottomDockX { get; set; } = double.NaN;

    public double BottomDockY { get; set; } = double.NaN;

    /// <summary>是否已完成首次操作指引。</summary>
    public bool HasCompletedGuide { get; set; }

    /// <summary>兼容旧版本 UiMode 配置字段，启动时会自动迁移至 ShowDesktopGroups。</summary>
    [JsonPropertyName("UiMode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyUiMode { get; set; }

    /// <summary>桌面分组框的位置与折叠状态。</summary>
    public Dictionary<string, GroupLayout> DesktopGroups { get; set; } = new();

    [JsonIgnore]
    public TimeSpan LightStartTime => ParseTime(LightStart, new TimeSpan(6, 30, 0));

    [JsonIgnore]
    public TimeSpan LightEndTime => ParseTime(LightEnd, new TimeSpan(18, 30, 0));

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.DesktopGroups = DesktopGroups.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Clone(),
            StringComparer.OrdinalIgnoreCase);
        return copy;
    }

    public void CopyFrom(AppSettings other)
    {
        ThemeMode = other.ThemeMode;
        LightStart = other.LightStart;
        LightEnd = other.LightEnd;
        Opacity = other.Opacity;
        DesktopGroupOpacity = other.DesktopGroupOpacity;
        MainWindowWidth = other.MainWindowWidth;
        MainWindowHeight = other.MainWindowHeight;
        MainPullAnimation = other.MainPullAnimation;
        SidebarStyle = other.SidebarStyle;
        CloseToTray = other.CloseToTray;
        Hotkey = other.Hotkey;
        ShowDesktopGroups = other.ShowDesktopGroups;
        ShowBottomDock = other.ShowBottomDock;
        BottomDockShowBorder = other.BottomDockShowBorder;
        BottomDockLocked = other.BottomDockLocked;
        BottomDockTopmost = other.BottomDockTopmost;
        BottomDockX = other.BottomDockX;
        BottomDockY = other.BottomDockY;
        HasCompletedGuide = other.HasCompletedGuide;
        LegacyUiMode = other.LegacyUiMode;
    }

    public static bool TryParseTime(string? text, out TimeSpan value)
        => TimeSpan.TryParse(text, out value) && value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);

    private static TimeSpan ParseTime(string? text, TimeSpan fallback)
        => TryParseTime(text, out var value) ? value : fallback;

    /// <summary>当前时间是否落在「浅色时段」内，支持跨零点。</summary>
    public bool IsLightPeriod(DateTime now)
    {
        var start = LightStartTime;
        var end = LightEndTime;
        var time = now.TimeOfDay;

        return start <= end
            ? time >= start && time < end
            : time >= start || time < end;
    }
}

/// <summary>settings.json 的读写，失败时一律回落到默认值，不影响启动。</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public SettingsService(string rootDir)
    {
        Directory.CreateDirectory(rootDir);
        FilePath = Path.Combine(rootDir, "settings.json");
        Load();
    }

    public string FilePath { get; }

    public AppSettings Current { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();

            // 自动迁移旧版 UiMode = "desktop"
            if (string.Equals(Current.LegacyUiMode, "desktop", StringComparison.OrdinalIgnoreCase))
            {
                Current.ShowDesktopGroups = true;
                Current.LegacyUiMode = null;
                Save();
            }
            else if (Current.LegacyUiMode != null)
            {
                Current.LegacyUiMode = null;
                Save();
            }
        }
        catch
        {
            Current = new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Options));
        }
        catch
        {
            // 设置保存失败不该打断使用
        }
    }
}

/// <summary>桌面模式下单个分组窗口的布局。</summary>
public sealed class GroupLayout
{
    /// <summary>屏幕坐标；NaN 表示还没摆过位置。</summary>
    public double X { get; set; } = double.NaN;

    public double Y { get; set; } = double.NaN;

    /// <summary>是否折叠成只显示组名。</summary>
    public bool Collapsed { get; set; } = true;

    /// <summary>锁定后不能拖动。</summary>
    public bool Locked { get; set; }

    /// <summary>用户拖出来的宽度；0 表示用默认宽度。</summary>
    public double Width { get; set; }

    public GroupLayout Clone() => new()
    {
        X = X,
        Y = Y,
        Collapsed = Collapsed,
        Locked = Locked,
        Width = Width,
    };
}

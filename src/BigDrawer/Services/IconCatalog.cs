namespace BigDrawer.Services;

public sealed record IconOption(string Key, string Label, string PathData);

/// <summary>
/// 全界面共用的 24×24 线条矢量图标库（统一描边风格，取代依赖系统字体的 Segoe MDL2 Assets）。
/// </summary>
public static class IconCatalog
{
    // ───────── 供自定义一级分类选择的图标集 ─────────
    public static readonly IconOption[] GroupIcons =
    {
        new("grid",      "全部/网格", "M4,4 L10,4 L10,10 L4,10 Z M14,4 L20,4 L20,10 L14,10 Z M4,14 L10,14 L10,20 L4,20 Z M14,14 L20,14 L20,20 L14,20 Z"),
        new("gamepad",   "游戏",      "M7,8 L17,8 A4,4 0 0 1 21,12 L21,14 A4,4 0 0 1 17,18 L15,18 L13,16 L11,16 L9,18 L7,18 A4,4 0 0 1 3,14 L3,12 A4,4 0 0 1 7,8 Z M8,11 L8,15 M6,13 L10,13 M16,12.5 L16.6,12.5 M18,14.5 L18.6,14.5"),
        new("chat",      "聊天",      "M5,5 L19,5 A2,2 0 0 1 21,7 L21,15 A2,2 0 0 1 19,17 L10,17 L6,20 L6,17 L5,17 A2,2 0 0 1 3,15 L3,7 A2,2 0 0 1 5,5 Z"),
        new("folder",    "文件夹",    "M3,7 A2,2 0 0 1 5,5 L9,5 L11,7 L19,7 A2,2 0 0 1 21,9 L21,17 A2,2 0 0 1 19,19 L5,19 A2,2 0 0 1 3,17 Z"),
        new("briefcase", "工作",      "M4,9 A2,2 0 0 1 6,7 L18,7 A2,2 0 0 1 20,9 L20,18 A2,2 0 0 1 18,20 L6,20 A2,2 0 0 1 4,18 Z M9,7 L9,5 A1,1 0 0 1 10,4 L14,4 A1,1 0 0 1 15,5 L15,7 M4,13 L20,13"),
        new("code",      "开发",      "M8,7 L3,12 L8,17 M16,7 L21,12 L16,17 M13.5,5 L10.5,19"),
        new("palette",   "设计",      "M12,3 A9,9 0 1 0 21,12 C21,13.7 19.7,15 18,15 L15.5,15 A2,2 0 0 0 14.3,18.6 C14.8,19.1 14.5,20 13.7,20.3 A9,9 0 0 1 12,3 Z M7.5,10 L7.6,10 M11.5,7 L11.6,7 M16,9.5 L16.1,9.5"),
        new("music",     "音乐",      "M9,18 L9,6 L19,4 L19,16 M9,18 A2.5,2.5 0 1 1 6.5,15.5 A2.5,2.5 0 0 1 9,18 Z M19,16 A2.5,2.5 0 1 1 16.5,13.5 A2.5,2.5 0 0 1 19,16 Z"),
        new("video",     "影音",      "M4,6 L14,6 A2,2 0 0 1 16,8 L16,16 A2,2 0 0 1 14,18 L4,18 A2,2 0 0 1 2,16 L2,8 A2,2 0 0 1 4,6 Z M16,10 L22,7 L22,17 L16,14 Z"),
        new("book",      "学习",      "M4,5.5 A2.5,2.5 0 0 1 6.5,3 L20,3 L20,21 L6.5,21 A2.5,2.5 0 0 1 4,18.5 Z M4,18.5 A2.5,2.5 0 0 1 6.5,16 L20,16 M8,7.5 L16,7.5"),
        new("globe",     "网络",      "M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 Z M3,12 L21,12 M12,3 A14,14 0 0 1 16,12 A14,14 0 0 1 12,21 A14,14 0 0 1 8,12 A14,14 0 0 1 12,3 Z"),
        new("tool",      "工具",      "M14.7,6.3 A4,4 0 0 0 19.7,11.3 L21,10 A6,6 0 0 1 12.6,15.6 L6.3,21.9 A1.5,1.5 0 0 1 4.2,19.8 L10.5,13.5 A6,6 0 0 1 16,5 Z"),
        new("terminal",  "终端",      "M4,6 L20,6 A2,2 0 0 1 22,8 L22,16 A2,2 0 0 1 20,18 L4,18 A2,2 0 0 1 2,16 L2,8 A2,2 0 0 1 4,6 Z M6.5,10 L9.5,12.5 L6.5,15 M11.5,15 L16,15"),
        new("bolt",      "效率",      "M13,2 L4,14 L11,14 L10,22 L20,10 L13,10 Z"),
        new("camera",    "图片",      "M4,7 L7,7 L9,4.5 L15,4.5 L17,7 L20,7 A2,2 0 0 1 22,9 L22,17 A2,2 0 0 1 20,19 L4,19 A2,2 0 0 1 2,17 L2,9 A2,2 0 0 1 4,7 Z M12,9.5 A3.5,3.5 0 1 0 12,16.5 A3.5,3.5 0 1 0 12,9.5 Z"),
        new("cloud",     "云盘",      "M7,18 L17.5,18 A4,4 0 0 0 17.5,10 A5.5,5.5 0 0 0 6.8,9.2 A4.5,4.5 0 0 0 7,18 Z"),
        new("heart",     "喜欢",      "M12,20 C12,20 4,14.5 4,9 A4.5,4.5 0 0 1 12,6.5 A4.5,4.5 0 0 1 20,9 C20,14.5 12,20 12,20 Z"),
        new("layers",    "素材",      "M12,3 L21,8 L12,13 L3,8 Z M3,12.5 L12,17.5 L21,12.5 M3,16.8 L12,21.5 L21,16.8"),
    };

    // ───────── 系统固定导航与操作图标 ─────────
    public const string Folder = "M3,7 A2,2 0 0 1 5,5 L9,5 L11,7 L19,7 A2,2 0 0 1 21,9 L21,17 A2,2 0 0 1 19,19 L5,19 A2,2 0 0 1 3,17 Z";
    public const string Search = "M11,4 A7,7 0 1 0 11,18 A7,7 0 1 0 11,4 Z M20,20 L16,16";
    public const string Plus = "M12,5 L12,19 M5,12 L19,12";
    public const string Close = "M6,6 L18,18 M18,6 L6,18";
    public const string Pin = "M14,4 L20,10 L17.5,12.5 L15.5,11.5 L11.5,15.5 L12.5,17.5 L10,20 L7.5,17.5 L4,21 L6.5,16.5 L4,14 L6.5,11.5 L8.5,12.5 L12.5,8.5 L11.5,6.5 Z";
    public const string Settings = "M12,8.5 A3.5,3.5 0 1 0 12,15.5 A3.5,3.5 0 1 0 12,8.5 Z M19.4,15 A1.7,1.7 0 0 0 19.7,16.9 L19.8,17 A2,2 0 0 1 17,19.8 L16.9,19.7 A1.7,1.7 0 0 0 15,19.4 A1.7,1.7 0 0 0 14,20.9 L14,21 A2,2 0 0 1 10,21 L10,20.9 A1.7,1.7 0 0 0 9,19.4 A1.7,1.7 0 0 0 7.1,19.7 L7,19.8 A2,2 0 0 1 4.2,17 L4.3,16.9 A1.7,1.7 0 0 0 4.6,15 A1.7,1.7 0 0 0 3.1,14 L3,14 A2,2 0 0 1 3,10 L3.1,10 A1.7,1.7 0 0 0 4.6,9 A1.7,1.7 0 0 0 4.3,7.1 L4.2,7 A2,2 0 0 1 7,4.2 L7.1,4.3 A1.7,1.7 0 0 0 9,4.6 L9,4.6 A1.7,1.7 0 0 0 10,3.1 L10,3 A2,2 0 0 1 14,3 L14,3.1 A1.7,1.7 0 0 0 15,4.6 A1.7,1.7 0 0 0 16.9,4.3 L17,4.2 A2,2 0 0 1 19.8,7 L19.7,7.1 A1.7,1.7 0 0 0 19.4,9 A1.7,1.7 0 0 0 20.9,10 L21,10 A2,2 0 0 1 21,14 L20.9,14 A1.7,1.7 0 0 0 19.4,15 Z";
    public const string Sliders = "M4,7 L13,7 M17,7 L20,7 M15,5 A2,2 0 1 0 15,9 A2,2 0 1 0 15,5 Z M4,12 L7,12 M11,12 L20,12 M9,10 A2,2 0 1 0 9,14 A2,2 0 1 0 9,10 Z M4,17 L14,17 M18,17 L20,17 M16,15 A2,2 0 1 0 16,19 A2,2 0 1 0 16,15 Z";
    public const string Refresh = "M20,11 A8,8 0 0 0 6.3,5.3 L4,8 M4,3 L4,8 L9,8 M4,13 A8,8 0 0 0 17.7,18.7 L20,16 M20,21 L20,16 L15,16";
    public const string ChevronRight = "M9,6 L15,12 L9,18";
    public const string ChevronDown = "M6,9 L12,15 L18,9";
    public const string ChevronUp = "M6,15 L12,9 L18,15";
    public const string Lock = "M7,11 L17,11 A2,2 0 0 1 19,13 L19,19 A2,2 0 0 1 17,21 L7,21 A2,2 0 0 1 5,19 L5,13 A2,2 0 0 1 7,11 Z M8,11 L8,8 A4,4 0 0 1 16,8 L16,11";
    public const string Unlock = "M7,11 L17,11 A2,2 0 0 1 19,13 L19,19 A2,2 0 0 1 17,21 L7,21 A2,2 0 0 1 5,19 L5,13 A2,2 0 0 1 7,11 Z M8,11 L8,8 A4,4 0 0 1 15.6,6.3";
    public const string Drawer = "M4,6 L20,6 A2,2 0 0 1 22,8 L22,16 A2,2 0 0 1 20,18 L4,18 A2,2 0 0 1 2,16 L2,8 A2,2 0 0 1 4,6 Z M2,12 L8,12 L9.5,14 L14.5,14 L16,12 L22,12";
    public const string ListView = "M8,6 L20,6 M8,12 L20,12 M8,18 L20,18 M4,6 L4.1,6 M4,12 L4.1,12 M4,18 L4.1,18";
    public const string GridView = "M4,4 L10,4 L10,10 L4,10 Z M14,4 L20,4 L20,10 L14,10 Z M4,14 L10,14 L10,20 L4,20 Z M14,14 L20,14 L20,20 L14,20 Z";
    public const string Trash = "M4,7 L20,7 M10,11 L10,17 M14,11 L14,17 M6,7 L7,19 A2,2 0 0 0 9,21 L15,21 A2,2 0 0 0 17,19 L18,7 M9,7 L9,4 L15,4 L15,7";
    public const string ArrowUp = "M12,19 L12,5 M6,11 L12,5 L18,11";
    public const string ArrowDown = "M12,5 L12,19 M6,13 L12,19 L18,13";
    public const string Check = "M5,12.5 L10,17.5 L19,7";
    public const string More = "M6,12 L6.1,12 M12,12 L12.1,12 M18,12 L18.1,12";
    public const string DashboardArc = "M5.68,18.69 A8.5,8.5 0 1 1 18.32,18.69";
    public const string DashboardNeedle = "M12,13.5 L16.5,9.0";

    private static readonly Dictionary<string, string> Map =
        GroupIcons.ToDictionary(i => i.Key, i => i.PathData, StringComparer.OrdinalIgnoreCase);

    public static string GetPath(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key) && Map.TryGetValue(key, out var data)) return data;
        return GroupIcons[0].PathData;
    }

    public static string GetLabel(string? key)
        => GroupIcons.FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase))?.Label ?? "网格";
}

/// <summary>
/// 预解析并冻结的矢量 Geometry 实例，供 XAML 中的 {x:Static svc:IconGeo.xxx} 直接绑定 Path.Data。
/// </summary>
public static class IconGeo
{
    private static System.Windows.Media.Geometry Freeze(string data)
    {
        var g = System.Windows.Media.Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    public static readonly System.Windows.Media.Geometry Folder = Freeze(IconCatalog.Folder);
    public static readonly System.Windows.Media.Geometry Search = Freeze(IconCatalog.Search);
    public static readonly System.Windows.Media.Geometry Plus = Freeze(IconCatalog.Plus);
    public static readonly System.Windows.Media.Geometry Close = Freeze(IconCatalog.Close);
    public static readonly System.Windows.Media.Geometry Pin = Freeze(IconCatalog.Pin);
    public static readonly System.Windows.Media.Geometry Settings = Freeze(IconCatalog.Settings);
    public static readonly System.Windows.Media.Geometry Sliders = Freeze(IconCatalog.Sliders);
    public static readonly System.Windows.Media.Geometry Refresh = Freeze(IconCatalog.Refresh);
    public static readonly System.Windows.Media.Geometry ChevronRight = Freeze(IconCatalog.ChevronRight);
    public static readonly System.Windows.Media.Geometry ChevronDown = Freeze(IconCatalog.ChevronDown);
    public static readonly System.Windows.Media.Geometry ChevronUp = Freeze(IconCatalog.ChevronUp);
    public static readonly System.Windows.Media.Geometry Lock = Freeze(IconCatalog.Lock);
    public static readonly System.Windows.Media.Geometry Unlock = Freeze(IconCatalog.Unlock);
    public static readonly System.Windows.Media.Geometry Drawer = Freeze(IconCatalog.Drawer);
    public static readonly System.Windows.Media.Geometry ListView = Freeze(IconCatalog.ListView);
    public static readonly System.Windows.Media.Geometry GridView = Freeze(IconCatalog.GridView);
    public static readonly System.Windows.Media.Geometry Trash = Freeze(IconCatalog.Trash);
    public static readonly System.Windows.Media.Geometry ArrowUp = Freeze(IconCatalog.ArrowUp);
    public static readonly System.Windows.Media.Geometry ArrowDown = Freeze(IconCatalog.ArrowDown);
    public static readonly System.Windows.Media.Geometry Check = Freeze(IconCatalog.Check);
    public static readonly System.Windows.Media.Geometry More = Freeze(IconCatalog.More);
    public static readonly System.Windows.Media.Geometry DashboardArc = Freeze(IconCatalog.DashboardArc);
    public static readonly System.Windows.Media.Geometry DashboardNeedle = Freeze(IconCatalog.DashboardNeedle);
}

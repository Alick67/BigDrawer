using System.IO;
using System.Text.Json.Serialization;

namespace BigDrawer.Models;

public enum ItemKind { App, File, Folder, Url }

public enum ItemStatus { Ok, Missing, NeedsTarget }

/// <summary>收纳库中的一个条目（软件 / 文件 / 文件夹 / 网址）。</summary>
public sealed class Item
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public ItemKind Kind { get; set; }

    /// <summary>真实路径（网址条目为 URL）。</summary>
    public string Path { get; set; } = "";

    /// <summary>显示名，可手动修改，不改真实文件名。</summary>
    public string DisplayName { get; set; } = "";

    public string Ext { get; set; } = "";

    public long Size { get; set; }

    public DateTime Mtime { get; set; }

    /// <summary>size + mtime + ext，文件被改名/移动后用于重新找回。</summary>
    public string Fingerprint { get; set; } = "";

    public Guid? CategoryId { get; set; }

    /// <summary>所属一级分组：games / chat / files / work。</summary>
    public string? Group { get; set; }

    public List<string> Tags { get; set; } = new();

    public string Note { get; set; } = "";

    public bool Fav { get; set; }

    public bool PinnedDock { get; set; }

    public int DockOrder { get; set; }

    public int LaunchCount { get; set; }

    public DateTime? LastOpened { get; set; }

    /// <summary>软件实际启动的 exe（绿色软件主程序可能不等于 Path）。</summary>
    public string? LaunchTarget { get; set; }

    /// <summary>图标来源（steam:// 这类协议条目，用 .url 里的 IconFile）。</summary>
    [JsonIgnore]
    public string? IconSource { get; set; }

    /// <summary>是否是「全部」里动态列出的已安装应用（不在收纳库中）。</summary>
    [JsonIgnore]
    public bool IsInstalledApp { get; set; }

    public ItemStatus Status { get; set; } = ItemStatus.Ok;

    [JsonIgnore]
    public bool IsMissing => Status == ItemStatus.Missing;

    /// <summary>真正用于启动的路径。</summary>
    [JsonIgnore]
    public string LaunchPath => Kind == ItemKind.App && !string.IsNullOrEmpty(LaunchTarget) ? LaunchTarget! : Path;

    public void RefreshFingerprint()
    {
        Fingerprint = BuildFingerprint(Size, Mtime, Ext);
    }

    public static string BuildFingerprint(long size, DateTime mtime, string ext)
        => $"{size}:{mtime.Ticks}:{ext.ToLowerInvariant()}";
}

/// <summary>分类：由导入的文件夹自动生成，支持层级。</summary>
public sealed class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    /// <summary>对应的真实文件夹路径，作为去重键。</summary>
    public string? RootPath { get; set; }

    public Guid? ParentId { get; set; }

    /// <summary>所属一级分组：games / chat / files / work。</summary>
    public string? Group { get; set; }

    public bool Auto { get; set; } = true;

    public int Order { get; set; }

    public bool Expanded { get; set; } = true;
}

/// <summary>用户可自定义的一级分类配置。</summary>
public sealed class GroupConfig
{
    public string Key { get; set; } = "";

    public string Title { get; set; } = "";

    /// <summary>对应 IconCatalog.GroupIcons 中的图标键名。</summary>
    public string IconKey { get; set; } = "grid";

    /// <summary>是否为带二级文件夹树的文件抽屉视图。</summary>
    public bool IsFilesGroup { get; set; }

    /// <summary>是否在「桌面分组框」中显示此分类。</summary>
    public bool ShowOnDesktop { get; set; } = true;

    public int Order { get; set; }

    public GroupConfig Clone() => new()
    {
        Key = Key,
        Title = Title,
        IconKey = IconKey,
        IsFilesGroup = IsFilesGroup,
        ShowOnDesktop = ShowOnDesktop,
        Order = Order,
    };

    public static List<GroupConfig> CreateDefaults() => new()
    {
        new GroupConfig { Key = "games", Title = "游戏", IconKey = "gamepad", IsFilesGroup = false, ShowOnDesktop = true, Order = 0 },
        new GroupConfig { Key = "chat",  Title = "聊天", IconKey = "chat",      IsFilesGroup = false, ShowOnDesktop = true, Order = 1 },
        new GroupConfig { Key = "files", Title = "文件", IconKey = "folder",    IsFilesGroup = true,  ShowOnDesktop = true, Order = 2 },
        new GroupConfig { Key = "work",  Title = "工作", IconKey = "briefcase", IsFilesGroup = false, ShowOnDesktop = true, Order = 3 },
    };
}

/// <summary>底部悬浮应用栏中的一个条目。</summary>
public sealed class DockItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public ItemKind Kind { get; set; } = ItemKind.App;

    public string Path { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public string Ext { get; set; } = "";

    public string? LaunchTarget { get; set; }

    public string? IconSource { get; set; }

    public Item ToItem() => new()
    {
        Id = Id,
        Kind = Kind,
        Path = Path,
        DisplayName = DisplayName,
        Ext = Ext,
        LaunchTarget = LaunchTarget,
        IconSource = IconSource,
    };
}

/// <summary>落盘的整个收纳库。</summary>
public sealed class LibraryData
{
    public int Version { get; set; } = 2;

    /// <summary>用户自定义的一级分类列表。</summary>
    public List<GroupConfig> Groups { get; set; } = new();

    public List<Category> Categories { get; set; } = new();

    public List<Item> Items { get; set; } = new();

    /// <summary>底部悬浮应用栏中用户手动添加的应用/快捷方式。</summary>
    public List<DockItem> DockItems { get; set; } = new();

    public DateTime? LastScan { get; set; }

    /// <summary>用户手动指定的应用归类：键=启动路径，值=分类 Key（空串表示不归类）。</summary>
    public Dictionary<string, string> AppGroups { get; set; } = new();
}

/// <summary>类型展示与图标归类。</summary>
public static class TypeCatalog
{
    private static readonly HashSet<string> Word = new(StringComparer.OrdinalIgnoreCase) { ".doc", ".docx", ".docm", ".rtf" };
    private static readonly HashSet<string> Excel = new(StringComparer.OrdinalIgnoreCase) { ".xls", ".xlsx", ".xlsm", ".csv" };
    private static readonly HashSet<string> Ppt = new(StringComparer.OrdinalIgnoreCase) { ".ppt", ".pptx", ".pptm" };
    private static readonly HashSet<string> Image = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg" };
    private static readonly HashSet<string> Archive = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".rar", ".7z", ".tar", ".gz", ".iso" };

    public static string Label(ItemKind kind, string ext)
    {
        if (kind == ItemKind.Folder) return "文件夹";
        if (kind == ItemKind.Url) return "网址";
        if (kind == ItemKind.App) return "软件";
        if (Word.Contains(ext)) return "Word 文档";
        if (Excel.Contains(ext)) return "Excel 表格";
        if (Ppt.Contains(ext)) return "PPT 演示";
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return "PDF";
        if (Image.Contains(ext)) return "图片";
        if (Archive.Contains(ext)) return "压缩包";
        if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) || ext.Equals(".md", StringComparison.OrdinalIgnoreCase)) return "文本";
        return string.IsNullOrEmpty(ext) ? "文件" : ext.TrimStart('.').ToUpperInvariant() + " 文件";
    }

    /// <summary>用于界面着色分组。</summary>
    public static string ToneClass(ItemKind kind, string ext)
    {
        if (kind == ItemKind.Folder) return "folder";
        if (kind == ItemKind.Url) return "url";
        if (kind == ItemKind.App) return "app";
        if (Word.Contains(ext)) return "word";
        if (Excel.Contains(ext)) return "excel";
        if (Ppt.Contains(ext)) return "ppt";
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return "pdf";
        if (Image.Contains(ext)) return "image";
        if (Archive.Contains(ext)) return "archive";
        return "file";
    }

    /// <summary>快捷方式和程序按「名字」显示，其它文件保留扩展名。</summary>
    public static string DisplayNameForFile(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return ext is "lnk" or "url" or "exe"
            ? Path.GetFileNameWithoutExtension(path)
            : Path.GetFileName(path);
    }
    public static string HumanSize(long bytes)
    {
        if (bytes <= 0) return "—";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{v:0} {units[i]}" : $"{v:0.#} {units[i]}";
    }
}

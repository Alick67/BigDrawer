using System.IO;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BigDrawer.Services;

public sealed class InstalledApp
{
    public string Name { get; init; } = "";

    public override string ToString() => Name;

    /// <summary>可执行文件路径（Win32 应用通常有）。</summary>
    public string? ExePath { get; init; }

    /// <summary>UWP 应用的 AUMID。</summary>
    public string? AppUserModelId { get; init; }

    /// <summary>原版图标文件（Steam 游戏从 .url 的 IconFile 取）。</summary>
    public string? IconPath { get; init; }

    /// <summary>用于启动的路径：exe &gt; 游戏平台协议 &gt; shell:AppsFolder\AUMID。</summary>
    [JsonIgnore]
    public string LaunchPath
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ExePath)) return ExePath!;
            if (AppUserModelId != null && AppUserModelId.Contains("://", StringComparison.Ordinal))
            {
                return AppUserModelId;
            }

            return "shell:AppsFolder\\" + AppUserModelId;
        }
    }
}

/// <summary>
/// 枚举 Windows 的「所有应用」列表（shell:AppsFolder），涵盖 Win32 和 UWP。
/// 结果缓存 5 分钟。
/// </summary>
public static class InstalledAppsService
{
    private sealed class AppsCacheFile
    {
        public int Version { get; set; } = 1;
        public DateTime UpdatedAtUtc { get; set; }
        public List<InstalledApp> Apps { get; set; } = new();
    }

    private const int CacheSchemaVersion = 1;

    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly object Gate = new();
    private static List<InstalledApp>? _cache;
    private static Task<List<InstalledApp>>? _inFlight;
    private static DateTime _cacheAt = DateTime.MinValue;
    private static string? _cacheFilePath;
    private static bool _hasDiskCache;

    /// <summary>是否已经有缓存（内存缓存或从本地启动缓存文件读入）。</summary>
    public static bool HasCache
    {
        get
        {
            lock (Gate) return _cache != null;
        }
    }

    /// <summary>本次启动是否成功命中了本地启动缓存文件 apps-cache.json。</summary>
    public static bool HasDiskCache
    {
        get
        {
            lock (Gate) return _hasDiskCache;
        }
    }

    /// <summary>启动时调用：毫秒级读取本地 apps-cache.json，避免开机瞬间扫描 shell:AppsFolder。</summary>
    public static void Initialize(string rootDir)
    {
        var path = Path.Combine(rootDir, "apps-cache.json");
        lock (Gate)
        {
            _cacheFilePath = path;
        }

        if (!File.Exists(path)) return;

        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<AppsCacheFile>(json, CacheJsonOptions);
            if (parsed is { Version: CacheSchemaVersion, Apps.Count: > 0 })
            {
                lock (Gate)
                {
                    _cache = parsed.Apps;
                    _cacheAt = DateTime.UtcNow;
                    _hasDiskCache = true;
                }
                DebugLog.Write($"已从启动缓存加载 {parsed.Apps.Count} 个应用");
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("读取 apps-cache.json 失败，将在后台重建: " + ex.Message);
        }
    }

    /// <summary>单飞异步扫描，避免启动时多个窗口/预热任务同时抢占磁盘与 COM。</summary>
    public static Task<List<InstalledApp>> GetAllAsync(bool refresh = false)
    {
        lock (Gate)
        {
            if (!refresh && _cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(5))
            {
                return Task.FromResult(_cache);
            }

            if (!refresh && _inFlight != null && !_inFlight.IsCompleted)
            {
                return _inFlight;
            }

            _inFlight = Task.Run(() =>
            {
                var scanned = Scan();
                string? savePath;
                lock (Gate)
                {
                    _cache = scanned;
                    _cacheAt = DateTime.UtcNow;
                    savePath = _cacheFilePath;
                }

                if (!string.IsNullOrEmpty(savePath))
                {
                    SaveCacheAtomically(savePath, scanned);
                }

                return scanned;
            });

            return _inFlight;
        }
    }

    /// <summary>后台刷新应用列表并对比缓存是否发生变化（仅在变化时通知界面重绘）。</summary>
    public static async Task<bool> RefreshAndDetectChangesAsync()
    {
        List<InstalledApp>? previous;
        lock (Gate)
        {
            previous = _cache;
        }

        var latest = await GetAllAsync(refresh: true).ConfigureAwait(false);
        if (previous == null || previous.Count != latest.Count) return true;

        var prevSet = new HashSet<string>(previous.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var app in previous)
        {
            prevSet.Add($"{app.LaunchPath}\0{app.Name}\0{app.IconPath}");
        }

        foreach (var app in latest)
        {
            if (!prevSet.Contains($"{app.LaunchPath}\0{app.Name}\0{app.IconPath}"))
            {
                return true;
            }
        }

        return false;
    }

    private static void SaveCacheAtomically(string path, List<InstalledApp> apps)
    {
        try
        {
            var payload = new AppsCacheFile
            {
                Version = CacheSchemaVersion,
                UpdatedAtUtc = DateTime.UtcNow,
                Apps = apps,
            };

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, CacheJsonOptions));
            File.Move(tmp, path, overwrite: true);

            lock (Gate)
            {
                _hasDiskCache = true;
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("写入 apps-cache.json 失败: " + ex.Message);
        }
    }

    public static List<InstalledApp> GetAll(bool refresh = false)
        => GetAllAsync(refresh).GetAwaiter().GetResult();

    // 系统管理类工具：普通用户不会当应用启动，直接不收录
    private static readonly string[] JunkNames =
    {
        "设置", "settings", "服务", "services", "控制面板", "control panel",
        "odbc 数据源 (32 位)", "odbc 数据源 (64 位)",
        "odbc data sources (32-bit)", "odbc data sources (64-bit)",
        "windows 备份", "备份和还原 (windows 7)", "backup and restore (windows 7)",
        "磁盘清理", "disk cleanup", "碎片整理和优化驱动器", "defragment and optimize drives",
        "事件查看器", "event viewer", "注册表编辑器", "registry editor",
        "任务计划程序", "task scheduler", "系统配置", "system configuration",
        "资源监视器", "resource monitor", "性能监视器", "performance monitor",
        "命令提示符", "command prompt", "windows powershell", "windows powershell ise",
        "远程桌面连接", "remote desktop connection", "疑难解答", "troubleshoot",
        "获取帮助", "get help", "反馈中心", "feedback hub", "入门", "getting started",
        "windows 工具", "windows tools", "管理工具", "administrative tools",
        "字符映射表", "character map", "系统信息", "system information",
        "windows 安全中心", "windows security", "快速助手", "quick assist",
        "计算机管理", "computer management", "恢复驱动器", "recoverydrive",
        "讲述人", "narrator", "放大镜", "magnifier", "截屏工具", "snipping tool",
        "步骤记录器", "steps recorder", "检查更新", "check for updates",
        "单击以执行", "click to do", "地图", "maps",
        "关于 java", "访问 java.com", "java 设置", "java settings",
        "windows 媒体播放器", "windows media player", "windows 传真和扫描",
    };

    private static readonly string[] JunkKeywords =
    {
        "odbc", "mwindow",
        // 官网 / 文档 / 帮助链接不是应用
        "website", "homepage", "官网", "主页", "documentation", "user manual",
        "release notes", "更新日志", "帮助文档", "support center", "customer care",
    };

    // 游戏平台的启动协议，Steam 游戏的开始菜单项全是这种格式
    private static readonly string[] GameProtocols =
    {
        "steam:", "com.epicgames.launcher:", "uplay:", "origin:", "origin2:",
        "battlenet:", "goggalaxy:", "ubisoftconnect:", "eadesktop:",
    };

    private static bool IsGameProtocol(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && GameProtocols.Any(p => value.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static readonly HashSet<string> KeepSystemApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "notepad", "calc", "mspaint", "explorer",
    };

    /// <summary>
    /// 判断某个程序是不是「系统设置/工具」类，快捷栏最近列表也用它过滤。
    /// </summary>
    public static bool IsSystemApp(string? name, string? exePath)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;

        var trimmed = name.Trim();

        // UWP 系统应用（设置、安全中心等）的标识都以 windows. 开头
        if (trimmed.StartsWith("windows.", StringComparison.OrdinalIgnoreCase)) return true;

        return IsSystemJunk(new InstalledApp { Name = trimmed, ExePath = exePath });
    }

    /// <summary>过滤系统管理工具。注意保留记事本、计算器、画图这类常用项。</summary>
    private static bool IsSystemJunk(InstalledApp app)
    {
        var name = app.Name.Trim();

        // 开始菜单里的卸载快捷方式不是应用
        if (name.StartsWith("卸载", StringComparison.Ordinal)) return true;
        if (name.StartsWith("uninstall", StringComparison.OrdinalIgnoreCase)) return true;

        if (JunkNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;

        foreach (var keyword in JunkKeywords)
        {
            if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        }

        if (app.ExePath is not { } exe) return false;

        var dir = Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(dir)) return false;

        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var syswow64 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);

        var inSystemDir = string.Equals(dir, system32, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(dir, syswow64, StringComparison.OrdinalIgnoreCase);

        // 系统目录里的 exe 基本是管理工具，除了少数常用程序
        return inSystemDir && !KeepSystemApps.Contains(Path.GetFileNameWithoutExtension(exe));
    }
    /// <summary>
    /// 应用的 AUMID 可能是 Microsoft.WindowsNotepad_8wekyb3d8bbwe!App、
    /// abnerworks.Typora、Chrome 或 Microsoft.AutoGenerated.{GUID}，都算合法。
    /// 只有文件路径和网址要排除。
    /// </summary>
    private static bool IsUwpAppId(string? id)
        => !string.IsNullOrWhiteSpace(id)
           && !id.Contains('\\')
           && !id.Contains(':');
    private static string? ResolveShortcut(string lnkPath)
        => ShortcutResolver.ResolveTarget(lnkPath);
    private static Dictionary<string, string>? _startMenuIndex;
    private static Dictionary<string, string>? _shortcutLnkIndex;

    /// <summary>开始菜单里的快捷方式索引（.url，按文件名不含扩展名）。</summary>
    private static Dictionary<string, string> StartMenuIndex
    {
        get
        {
            if (_startMenuIndex != null) return _startMenuIndex;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var root in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                         Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                     })
            {
                if (!string.IsNullOrEmpty(root)) IndexShortcuts(root, map, 0);
            }

            return _startMenuIndex = map;
        }
    }

    /// <summary>桌面与开始菜单中的 .lnk 快捷方式索引（供自定义 AUMID 的 Win32 软件反查真实路径）。</summary>
    private static Dictionary<string, string> ShortcutLnkIndex
    {
        get
        {
            if (_shortcutLnkIndex != null) return _shortcutLnkIndex;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var root in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                         Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                     })
            {
                if (!string.IsNullOrEmpty(root)) IndexLnkFiles(root, map, 0);
            }

            return _shortcutLnkIndex = map;
        }
    }

    /// <summary>按显示名在桌面与开始菜单中查找对应的 .lnk 快捷方式。</summary>
    public static string? FindShortcutByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();

        if (ShortcutLnkIndex.TryGetValue(trimmed, out var lnk) && File.Exists(lnk))
        {
            return lnk;
        }

        // 容错：有些快捷方式名与显示名只有空格/大小写或后缀差异
        var match = ShortcutLnkIndex.FirstOrDefault(kv =>
            File.Exists(kv.Value) && string.Equals(kv.Key.Replace(" ", ""), trimmed.Replace(" ", ""),
                StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrEmpty(match.Value) ? null : match.Value;
    }

    private static void IndexLnkFiles(string directory, Dictionary<string, string> map, int depth)
    {
        if (depth > 8) return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.lnk"))
            {
                map.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            }
        }
        catch
        {
            // 该目录不可读，继续其它目录
        }

        string[] children;
        try { children = Directory.GetDirectories(directory); } catch { return; }
        foreach (var child in children) IndexLnkFiles(child, map, depth + 1);
    }

    /// <summary>
    /// 逐目录递归建索引。开始菜单里有个受保护的「程序」目录，
    /// 整体 AllDirectories 枚举会直接抛异常，所以必须逐个目录容错。
    /// </summary>
    private static void IndexShortcuts(string directory, Dictionary<string, string> map, int depth)
    {
        if (depth > 8) return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.url"))
            {
                map.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            }
        }
        catch
        {
            // 该目录不可读，继续其它目录
        }

        string[] children;

        try
        {
            children = Directory.GetDirectories(directory);
        }
        catch
        {
            return;
        }

        foreach (var child in children)
        {
            IndexShortcuts(child, map, depth + 1);
        }
    }
    /// <summary>Steam/Epic 等游戏的图标在 .url 的 IconFile 里。</summary>
    private static string? ResolveGameIcon(string appName, string launchPath)
    {
        try
        {
            if (!StartMenuIndex.TryGetValue(appName, out var urlFile)) return null;

            foreach (var line in File.ReadLines(urlFile))
            {
                if (!line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)) continue;

                var icon = line["IconFile=".Length..].Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(icon) && File.Exists(icon)) return icon;
            }
        }
        catch
        {
            // 解析失败就用默认图标
        }

        return null;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    /// <summary>
    /// 展开 shell:AppsFolder 返回的 {KnownFolderGUID}\相对路径 为真实磁盘路径，
    /// 如 {6D809377-...}\Tencent\Weixin\Weixin.exe → C:\Program Files\Tencent\Weixin\Weixin.exe。
    /// </summary>
    internal static string? ExpandKnownFolderPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith('{')) return null;

        var close = raw.IndexOf('}');
        if (close <= 1) return null;
        if (!Guid.TryParse(raw[1..close], out var folderId)) return null;

        IntPtr buffer = IntPtr.Zero;
        try
        {
            var id = folderId;
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out buffer) != 0 || buffer == IntPtr.Zero)
            {
                return null;
            }

            var root = Marshal.PtrToStringUni(buffer);
            if (string.IsNullOrWhiteSpace(root)) return null;

            var relative = raw[(close + 1)..].TrimStart('\\', '/');
            return string.IsNullOrWhiteSpace(relative) ? root : Path.Combine(root, relative);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeCoTaskMem(buffer);
        }
    }

    private static List<InstalledApp> Scan()
    {
        var result = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return result;

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic? folder = shell.NameSpace("shell:AppsFolder");
            if (folder == null) return result;

            foreach (dynamic item in folder.Items())
            {
                string name;
                try { name = item.Name as string ?? ""; } catch { continue; }
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!seen.Add(name)) continue;

                string path = "";
                try { path = item.Path as string ?? ""; } catch { /* 部分项没有路径 */ }

                string rawAumid = "";
                try { rawAumid = item.ExtendedProperty("System.AppUserModel.ID") as string ?? ""; } catch { /* 忽略 */ }

                // 先展开 {KnownFolderGUID}\... 形式的 Win32 应用路径（微信、Steam 等均属此类）
                var candidatePath = ExpandKnownFolderPath(path) ?? path;
                string? exe = null;

                if (!string.IsNullOrWhiteSpace(candidatePath) && File.Exists(candidatePath))
                {
                    if (candidatePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exe = candidatePath;
                    }
                    else if (candidatePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        var target = ResolveShortcut(candidatePath);
                        if (target != null
                            && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            && File.Exists(target))
                        {
                            exe = target;
                        }
                    }
                }

                // 兜底：部分条目的真实路径在 AUMID 字段里
                if (exe == null)
                {
                    var expandedAumid = ExpandKnownFolderPath(rawAumid);
                    if (!string.IsNullOrWhiteSpace(expandedAumid)
                        && expandedAumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(expandedAumid))
                    {
                        exe = expandedAumid;
                    }
                }

                // 兜底：如 DeepSeek Harness 这类自定义 AUMID（com.deepseek.dsh）的应用，
                // 尝试从桌面或开始菜单匹配同名 .lnk 反查真实 exe
                if (exe == null)
                {
                    var lnk = FindShortcutByName(name);
                    if (lnk != null)
                    {
                        var target = ResolveShortcut(lnk);
                        if (target != null
                            && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            && File.Exists(target))
                        {
                            exe = target;
                        }
                    }
                }

                // 有些条目的 AUMID 字段塞的是文件路径或网址，不是真正的 UWP 标识
                var aumid = IsUwpAppId(rawAumid) ? rawAumid : "";

                // 游戏平台的协议链接（如 Apex 的 steam://rungameid/1172470）也是合法启动项
                string? iconPath = null;
                if (IsGameProtocol(path))
                {
                    if (string.IsNullOrWhiteSpace(aumid)) aumid = path;
                    iconPath = ResolveGameIcon(name, path);
                }

                // 既不是可执行程序、也不是应用标识、也不是游戏协议：多半是文档或网址，跳过
                if (exe == null && string.IsNullOrWhiteSpace(aumid)) continue;

                var app = new InstalledApp
                {
                    Name = name,
                    ExePath = exe,
                    AppUserModelId = string.IsNullOrWhiteSpace(aumid) ? null : aumid,
                    IconPath = iconPath,
                };

                if (IsSystemJunk(app)) continue;

                result.Add(app);
            }
        }
        catch
        {
            // 枚举失败就返回空，不影响其它分类
        }

        return result
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}

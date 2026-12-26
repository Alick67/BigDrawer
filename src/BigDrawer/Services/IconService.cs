using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BigDrawer.Models;

namespace BigDrawer.Services;

/// <summary>
/// 图标来源：优先用 Windows Shell 从真实文件上取（和资源管理器一致）；
/// 支持异步懒加载、有上限 LRU 内存缓存和隐藏到托盘时释放内存，显著降低常驻占用。
/// </summary>
public static class IconService
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const int MaxMemoryCacheItems = 220;
    private const int IconCacheMaxAgeDays = 7;
    private const int IconCacheVersion = 6;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (ImageSource Icon, LinkedListNode<string> Node)> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<string> Lru = new();
    private static readonly Dictionary<string, ImageSource> FallbackCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim LoadSemaphore = new(4, 4);

    private static string? _diskCacheDir;
    private static int _iconSize = 64;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [Flags]
    private enum SIIGBF
    {
        ResizeToFit = 0x00,
        BiggerSizeOk = 0x01,
        IconOnly = 0x04,
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>启动时调用：设置图标磁盘缓存目录，并按屏幕 DPI 决定提取尺寸。</summary>
    public static void Initialize(string diskCacheDir)
    {
        try
        {
            Directory.CreateDirectory(diskCacheDir);
            _diskCacheDir = diskCacheDir;
        }
        catch
        {
            _diskCacheDir = null;
        }

        _iconSize = ResolveIconSize();
    }

    /// <summary>由启动延迟维护任务在开机 2 分钟后调用，避免登录时遍历缓存目录。</summary>
    public static void RunDiskCacheCleanup()
    {
        var dir = _diskCacheDir;
        if (!string.IsNullOrEmpty(dir)) CleanupDiskCache(dir);
    }

    private static int ResolveIconSize()
    {
        try
        {
            var dpi = GetDpiForSystem();
            if (dpi == 0) return 64;
            return Math.Clamp((int)Math.Ceiling(64 * dpi / 96.0), 64, 128);
        }
        catch
        {
            return 64;
        }
    }

    /// <summary>释放内存中的位图引用（磁盘 PNG 缓存保留，下次显示秒加载）。</summary>
    public static void TrimMemory()
    {
        lock (Gate)
        {
            Cache.Clear();
            Lru.Clear();
        }
    }

    /// <summary>仅查内存 LRU 缓存，零 IO、零阻塞。</summary>
    public static bool TryGetCached(string? path, ItemKind kind, string ext, out ImageSource icon)
    {
        var key = BuildKey(path, kind, ext);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry))
            {
                Lru.Remove(entry.Node);
                Lru.AddFirst(entry.Node);
                icon = entry.Icon;
                return true;
            }
        }

        icon = null!;
        return false;
    }

    /// <summary>同步获取图标（供截图或非列表场景使用）。</summary>
    public static ImageSource Get(string? path, ItemKind kind, string ext)
    {
        if (TryGetCached(path, kind, ext, out var cached)) return cached;
        return LoadUncached(path, kind, ext) ?? GetFallback(kind, ext);
    }

    /// <summary>异步获取真实图标（限流并发），返回已 Freeze 的 ImageSource。</summary>
    public static async Task<ImageSource> GetAsync(string? path, ItemKind kind, string ext)
    {
        if (TryGetCached(path, kind, ext, out var cached)) return cached;

        await LoadSemaphore.WaitAsync().ConfigureAwait(false);
        try
        {
            if (TryGetCached(path, kind, ext, out cached)) return cached;
            return await Task.Run(() => LoadUncached(path, kind, ext) ?? GetFallback(kind, ext)).ConfigureAwait(false);
        }
        finally
        {
            LoadSemaphore.Release();
        }
    }

    private static ImageSource? LoadUncached(string? path, ItemKind kind, string ext)
    {
        var key = BuildKey(path, kind, ext);

        if (TryLoadFromDisk(key, path, out var diskIcon))
        {
            PutCache(key, diskIcon);
            return diskIcon;
        }

        var icon = path != null && path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            ? LoadIcoBest(path)
            : LoadFromShell(path, kind);

        if (icon == null) return null;

        icon = TrimPadding(icon);
        SaveToDisk(key, path, icon);
        PutCache(key, icon);
        return icon;
    }

    private static void PutCache(string key, ImageSource icon)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var existing))
            {
                Lru.Remove(existing.Node);
                Lru.AddFirst(existing.Node);
                Cache[key] = (icon, existing.Node);
                return;
            }

            var node = Lru.AddFirst(key);
            Cache[key] = (icon, node);

            while (Cache.Count > MaxMemoryCacheItems && Lru.Last is { } oldest)
            {
                var oldKey = oldest.Value;
                Lru.RemoveLast();
                Cache.Remove(oldKey);
            }
        }
    }

    /// <summary>轻量矢量占位图标（按类型缓存并冻结）。</summary>
    public static ImageSource GetFallback(ItemKind kind, string ext)
    {
        var normExt = ext.ToLowerInvariant();
        var fallbackKey = kind == ItemKind.File ? $"f:{normExt}" : kind.ToString();

        lock (Gate)
        {
            if (FallbackCache.TryGetValue(fallbackKey, out var cached)) return cached;
        }

        var color = kind switch
        {
            ItemKind.Folder => Color.FromRgb(0xE8, 0xA3, 0x3D),
            ItemKind.Url => Color.FromRgb(0x3B, 0x82, 0xF6),
            ItemKind.App => Color.FromRgb(0x64, 0x74, 0x8B),
            _ => normExt switch
            {
                "doc" or "docx" or "docm" or "rtf" => Color.FromRgb(0x2B, 0x57, 0x9A),
                "xls" or "xlsx" or "xlsm" or "csv" => Color.FromRgb(0x21, 0x73, 0x46),
                "ppt" or "pptx" or "pptm" => Color.FromRgb(0xD2, 0x47, 0x26),
                "pdf" => Color.FromRgb(0xC0, 0x39, 0x2B),
                "zip" or "rar" or "7z" or "tar" or "gz" or "iso" => Color.FromRgb(0x8A, 0x6D, 0x3B),
                "png" or "jpg" or "jpeg" or "gif" or "bmp" or "webp" or "svg" => Color.FromRgb(0x7B, 0x68, 0xEE),
                _ => Color.FromRgb(0x8A, 0x94, 0xA6),
            },
        };

        var group = new DrawingGroup();
        var bgBrush = new SolidColorBrush(color);
        bgBrush.Freeze();

        group.Children.Add(new GeometryDrawing(bgBrush, null, new RectangleGeometry(new Rect(0, 0, 32, 32), 8, 8)));
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(9, 7, 14, 18), 2, 2)));
        group.Children.Add(new GeometryDrawing(bgBrush, null, new RectangleGeometry(new Rect(12, 16.5, 8, 1.6), 0.8, 0.8)));
        group.Children.Add(new GeometryDrawing(bgBrush, null, new RectangleGeometry(new Rect(12, 20, 8, 1.6), 0.8, 0.8)));
        group.Freeze();

        var image = new DrawingImage(group);
        image.Freeze();

        lock (Gate)
        {
            FallbackCache[fallbackKey] = image;
        }

        return image;
    }

    private static void CleanupDiskCache(string directory)
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-IconCacheMaxAgeDays);
            var removed = 0;

            foreach (var file in Directory.EnumerateFiles(directory, "*.png"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= cutoff) continue;
                    File.Delete(file);
                    removed++;
                }
                catch { /* 跳过 */ }
            }

            if (removed > 0) DebugLog.Write($"图标缓存清理：删除 {removed} 个过期文件");
        }
        catch { /* 忽略 */ }
    }

    private static void TouchIfStale(string file)
    {
        try
        {
            var last = File.GetLastWriteTimeUtc(file);
            if (DateTime.UtcNow - last < TimeSpan.FromHours(12)) return;
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
        }
        catch { /* 忽略 */ }
    }

    private static string DiskFile(string key, string? path)
    {
        var stamp = 0L;
        try
        {
            if (path != null && File.Exists(path)) stamp = File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch { /* 忽略 */ }

        var raw = $"{key}|{stamp}|{_iconSize}|v{IconCacheVersion}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Path.Combine(_diskCacheDir!, Convert.ToHexString(hash)[..24] + ".png");
    }

    private static bool TryLoadFromDisk(string key, string? path, out ImageSource icon)
    {
        icon = null!;
        if (_diskCacheDir == null) return false;

        try
        {
            var file = DiskFile(key, path);
            if (!File.Exists(file)) return false;

            TouchIfStale(file);

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();

            icon = image;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void SaveToDisk(string key, string? path, ImageSource icon)
    {
        if (_diskCacheDir == null || icon is not BitmapSource bitmap) return;

        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using var stream = File.Create(DiskFile(key, path));
            encoder.Save(stream);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>统一的裁剪并缩放渲染到正方形画布（保留约 6% 呼吸边距）。</summary>
    private static ImageSource RenderToCanvas(BitmapSource source, Int32Rect rect, int target)
    {
        var cropped = new CroppedBitmap(source, rect);
        var usable = target * 0.88;
        var scale = usable / Math.Max(rect.Width, rect.Height);
        var drawWidth = rect.Width * scale;
        var drawHeight = rect.Height * scale;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(cropped, new Rect((target - drawWidth) / 2, (target - drawHeight) / 2, drawWidth, drawHeight));
        }

        var result = new RenderTargetBitmap(target, target, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// 仅裁掉四周过大的纯透明留白（绝不做连通域切割或去白底，完整保留多部件/浅色图标原貌）。
    /// </summary>
    private static ImageSource TrimPadding(ImageSource icon)
    {
        if (icon is not BitmapSource bitmap) return icon;

        try
        {
            var converted = new FormatConvertedBitmap();
            converted.BeginInit();
            converted.Source = bitmap;
            converted.DestinationFormat = PixelFormats.Bgra32;
            converted.EndInit();
            converted.Freeze();

            var width = converted.PixelWidth;
            var height = converted.PixelHeight;
            if (width <= 0 || height <= 0) return icon;

            var stride = width * 4;
            var pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            int minX = width, minY = height, maxX = -1, maxY = -1;
            for (var y = 0; y < height; y++)
            {
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    if (pixels[row + x * 4 + 3] <= 8) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < 0) return icon;

            var cropWidth = maxX - minX + 1;
            var cropHeight = maxY - minY + 1;
            var ratio = Math.Max(cropWidth, cropHeight) / (double)Math.Max(width, height);

            // 内容本身已足够饱满，原样返回，不做任何修改
            if (ratio >= 0.72) return icon;

            return RenderToCanvas(converted, new Int32Rect(minX, minY, cropWidth, cropHeight), _iconSize);
        }
        catch
        {
            return icon;
        }
    }

    private static ImageSource? LoadIcoBest(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            var decoder = BitmapDecoder.Create(
                new Uri(path, UriKind.Absolute),
                BitmapCreateOptions.IgnoreImageCache,
                BitmapCacheOption.OnLoad);

            var frame = decoder.Frames
                .OrderByDescending(f => f.PixelWidth * f.PixelHeight)
                .FirstOrDefault();

            if (frame == null) return null;
            var longest = Math.Max(frame.PixelWidth, frame.PixelHeight);
            if (longest <= 0) return frame;

            var scale = (double)_iconSize / longest;
            var scaled = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            scaled.Freeze();
            return scaled;
        }
        catch
        {
            return null;
        }
    }

    private static string BuildKey(string? path, ItemKind kind, string ext)
    {
        if (kind == ItemKind.App) return "app|" + (path ?? "").ToLowerInvariant();
        if (kind == ItemKind.Folder) return "dir|" + (path ?? "").ToLowerInvariant();
        if (kind == ItemKind.Url) return "url|" + (path ?? "").ToLowerInvariant();

        var normalized = ext.ToLowerInvariant();
        return normalized is "lnk" or "url" or "exe"
            ? "file|" + (path ?? "").ToLowerInvariant()
            : "ext|" + normalized;
    }

    private static ImageSource? LoadFromShell(string? path, ItemKind kind)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var filePath = path!;

        if (filePath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return QueryHighResIcon(filePath);
        }

        var exists = kind == ItemKind.Folder ? Directory.Exists(filePath) : File.Exists(filePath);
        if (!exists) return null;

        if (kind == ItemKind.File && filePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            // 优先使用快捷方式显式指定的自定义 .ico
            var iconFile = ShortcutResolver.ResolveIconFile(filePath);
            if (!string.IsNullOrWhiteSpace(iconFile))
            {
                var ico = LoadIcoBest(iconFile);
                if (ico != null) return ico;
            }

            // 其次直接取快捷方式本身图标（与桌面显示保持一致）
            var lnkIcon = QueryShellIcon(filePath);
            if (lnkIcon != null) return lnkIcon;

            // 取不到再回退目标程序图标
            var targetPath = ShortcutResolver.ResolveTarget(filePath);
            if (!string.IsNullOrWhiteSpace(targetPath) && File.Exists(targetPath))
            {
                var targetIcon = QueryShellIcon(targetPath!);
                if (targetIcon != null) return targetIcon;
            }
        }

        return QueryShellIcon(filePath);
    }

    private static ImageSource? QueryShellIcon(string path)
    {
        var highRes = QueryHighResIcon(path);
        if (highRes != null) return highRes;

        try
        {
            var info = new SHFILEINFO();
            var result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? QueryHighResIcon(string path)
    {
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
            if (factory == null) return null;

            try
            {
                var size = new SIZE { cx = _iconSize, cy = _iconSize };
                var flags = SIIGBF.IconOnly | SIIGBF.BiggerSizeOk | SIIGBF.ResizeToFit;

                if (factory.GetImage(size, flags, out var hBitmap) != 0 || hBitmap == IntPtr.Zero) return null;

                try
                {
                    var source = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap, IntPtr.Zero, Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally
                {
                    DeleteObject(hBitmap);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch
        {
            return null;
        }
    }
}

using System.IO;
using BigDrawer.Models;

namespace BigDrawer.Services;

public sealed class ScannedCategory
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public string? ParentPath { get; init; }
    public int Order { get; init; }
}

public sealed class ScannedItem
{
    public string Path { get; init; } = "";
    public ItemKind Kind { get; init; }
    public long Size { get; init; }
    public DateTime Mtime { get; init; }
    public string? LaunchTarget { get; init; }
    public string? CategoryPath { get; init; }
}

public sealed class ScanResult
{
    public List<ScannedCategory> Categories { get; } = new();
    public List<ScannedItem> Items { get; } = new();
    public bool Truncated { get; set; }
}

public sealed record ScanProgress(int Count, string Current);

/// <summary>把一个文件夹递归读成「分类 + 条目」，不做任何文件移动或复制。</summary>
public static class FolderScanner
{
    private const int MaxDepth = 8;
    private const int MaxItems = 20000;
    private const int MaxExeForAppFolder = 8;

    private static readonly HashSet<string> SkipFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "thumbs.db", ".ds_store", "iconcache.db",
    };

    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".svn", ".hg", "__pycache__", "obj", "bin", "$recycle.bin", "system volume information",
    };

    private static readonly EnumerationOptions EnumOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    public static ScanResult ScanFolder(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var result = new ScanResult();
        var root = new DirectoryInfo(rootPath);
        if (!root.Exists) return result;

        var rootName = string.IsNullOrWhiteSpace(root.Name) ? root.FullName : root.Name;
        result.Categories.Add(new ScannedCategory { Path = root.FullName, Name = rootName, ParentPath = null, Order = 0 });

        var stack = new Stack<(DirectoryInfo Dir, string CategoryPath, int Depth)>();
        stack.Push((root, root.FullName, 0));

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (result.Items.Count >= MaxItems)
            {
                result.Truncated = true;
                break;
            }

            var (dir, categoryPath, depth) = stack.Pop();
            var files = SafeFiles(dir);
            var exes = files.Where(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)).ToArray();

            // 绿色软件文件夹：整包当成一个「软件」条目，不把里面的 dll / 数据文件铺出来。
            if (depth > 0 && exes.Length is > 0 and <= MaxExeForAppFolder)
            {
                var mainExe = PickMainExecutable(dir, exes);
                result.Items.Add(new ScannedItem
                {
                    Path = dir.FullName,
                    Kind = ItemKind.App,
                    Size = 0,
                    Mtime = dir.LastWriteTime,
                    LaunchTarget = mainExe?.FullName,
                    CategoryPath = categoryPath,
                });
                progress?.Report(new ScanProgress(result.Items.Count, dir.FullName));
                continue;
            }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (result.Items.Count >= MaxItems) { result.Truncated = true; break; }

                if (SkipFiles.Contains(file.Name)) continue;
                if (file.Name.StartsWith("~$", StringComparison.Ordinal)) continue; // Office 临时锁文件

                var ext = file.Extension.TrimStart('.').ToLowerInvariant();
                var isExe = ext.Equals("exe", StringComparison.OrdinalIgnoreCase);

                result.Items.Add(new ScannedItem
                {
                    Path = file.FullName,
                    Kind = isExe ? ItemKind.App : ItemKind.File,
                    Size = file.Length,
                    Mtime = file.LastWriteTime,
                    LaunchTarget = isExe ? file.FullName : null,
                    CategoryPath = categoryPath,
                });

                if (result.Items.Count % 200 == 0)
                {
                    progress?.Report(new ScanProgress(result.Items.Count, file.FullName));
                }
            }

            if (depth >= MaxDepth) continue;

            var order = 0;
            foreach (var sub in SafeDirs(dir))
            {
                if (SkipDirs.Contains(sub.Name)) continue;
                if (sub.Name.StartsWith(".", StringComparison.Ordinal)) continue;

                result.Categories.Add(new ScannedCategory
                {
                    Path = sub.FullName,
                    Name = sub.Name,
                    ParentPath = dir.FullName,
                    Order = order++,
                });
                stack.Push((sub, sub.FullName, depth + 1));
            }

            progress?.Report(new ScanProgress(result.Items.Count, dir.FullName));
        }

        return result;
    }

    private static FileInfo? PickMainExecutable(DirectoryInfo dir, FileInfo[] exes)
    {
        var sameName = exes.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e.Name).Equals(dir.Name, StringComparison.OrdinalIgnoreCase));
        if (sameName != null) return sameName;

        return exes.OrderByDescending(e => e.Length).FirstOrDefault();
    }

    private static FileInfo[] SafeFiles(DirectoryInfo dir)
    {
        try
        {
            return dir.GetFiles("*", EnumOptions);
        }
        catch
        {
            return Array.Empty<FileInfo>();
        }
    }

    private static DirectoryInfo[] SafeDirs(DirectoryInfo dir)
    {
        try
        {
            return dir.GetDirectories("*", EnumOptions);
        }
        catch
        {
            return Array.Empty<DirectoryInfo>();
        }
    }
}

using System.IO;
using BigDrawer.Models;

namespace BigDrawer.Services;

public sealed record ImportSummary(int NewItems, int UpdatedItems, int NewCategories);

/// <summary>
/// 把磁盘扫描结果并进收纳库。纯数据操作，不依赖界面，便于单独验证。
/// 核心约束：不复制、不移动任何文件；同一路径永远只有一条条目。
/// </summary>
public static class LibraryImporter
{
    public static ImportSummary ImportPaths(
        LibraryData data,
        IReadOnlyList<string> paths,
        IProgress<ScanProgress>? progress,
        CancellationToken ct)
    {
        var itemsBefore = data.Items.Count;
        var categoriesBefore = data.Categories.Count;
        var updated = 0;

        var folders = paths.Where(Directory.Exists).ToArray();
        var files = paths.Where(File.Exists).ToArray();

        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            var scan = FolderScanner.ScanFolder(folder, progress, ct);
            updated += MergeScan(data, scan).Updated;
        }

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var existed = FindItemByPath(data, file) != null;
            if (AddSingleEntry(data, file) != null && existed) updated++;
        }

        return new ImportSummary(
            data.Items.Count - itemsBefore,
            updated,
            data.Categories.Count - categoriesBefore);
    }

    public static (int New, int Updated) MergeScan(LibraryData data, ScanResult scan)
    {
        var newItems = 0;
        var updatedItems = 0;
        // 1) 分类：按真实路径去重，重复导入 = 增量更新
        foreach (var scanned in scan.Categories)
        {
            if (FindCategoryByPath(data, scanned.Path) != null) continue;

            var category = new Category
            {
                Name = scanned.Name,
                RootPath = scanned.Path,
                Auto = true,
                Order = scanned.Order,
            };

            if (scanned.ParentPath != null)
            {
                category.ParentId = FindCategoryByPath(data, scanned.ParentPath)?.Id;
            }

            data.Categories.Add(category);
        }

        // 2) 补齐父子关系
        foreach (var scanned in scan.Categories)
        {
            if (scanned.ParentPath is null) continue;

            var child = FindCategoryByPath(data, scanned.Path);
            var parent = FindCategoryByPath(data, scanned.ParentPath);
            if (child != null && parent != null && child.ParentId == null)
            {
                child.ParentId = parent.Id;
            }
        }

        // 3) 条目：按路径去重
        foreach (var scanned in scan.Items)
        {
            var category = scanned.CategoryPath != null ? FindCategoryByPath(data, scanned.CategoryPath) : null;
            var existing = FindItemByPath(data, scanned.Path);

            if (existing != null)
            {
                existing.Size = scanned.Size;
                existing.Mtime = scanned.Mtime;
                existing.Status = ItemStatus.Ok;
                if (!string.IsNullOrEmpty(scanned.LaunchTarget)) existing.LaunchTarget = scanned.LaunchTarget;
                if (existing.CategoryId == null && category != null) existing.CategoryId = category.Id;
                existing.RefreshFingerprint();
                updatedItems++;
                continue;
            }

            var item = new Item
            {
                Kind = scanned.Kind,
                Path = scanned.Path,
                DisplayName = DefaultDisplayName(scanned.Path, scanned.Kind),
                Ext = Path.GetExtension(scanned.Path).TrimStart('.').ToLowerInvariant(),
                Size = scanned.Size,
                Mtime = scanned.Mtime,
                LaunchTarget = scanned.LaunchTarget,
                CategoryId = category?.Id,
            };
            item.RefreshFingerprint();
            data.Items.Add(item);
            newItems++;
        }

        return (newItems, updatedItems);
    }

    public static Item? AddSingleEntry(LibraryData data, string path)
    {
        var existing = FindItemByPath(data, path);
        if (existing != null)
        {
            existing.Status = ItemStatus.Ok;
            return existing;
        }

        // 文件夹也可以作为「快捷方式」收进库（不绑定、不扫描，删了不会回来）
        if (Directory.Exists(path))
        {
            var dirInfo = new DirectoryInfo(path);
            var dirItem = new Item
            {
                Kind = ItemKind.Folder,
                Path = dirInfo.FullName,
                DisplayName = dirInfo.Name,
                Ext = "",
                Size = 0,
                Mtime = dirInfo.LastWriteTime,
            };
            dirItem.RefreshFingerprint();
            data.Items.Add(dirItem);
            return dirItem;
        }

        var info = new FileInfo(path);
        if (!info.Exists) return null;

        var isExe = info.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase);

        var item = new Item
        {
            Kind = isExe ? ItemKind.App : ItemKind.File,
            Path = info.FullName,
            DisplayName = TypeCatalog.DisplayNameForFile(info.FullName),
            Ext = info.Extension.TrimStart('.').ToLowerInvariant(),
            Size = info.Length,
            Mtime = info.LastWriteTime,
            LaunchTarget = isExe ? info.FullName : null,
        };
        item.RefreshFingerprint();
        data.Items.Add(item);
        return item;
    }

    /// <summary>刷新时检查条目是否还在原位，不在则标记失效（不自动删除）。</summary>
    public static bool RefreshMissingState(LibraryData data)
    {
        var changed = false;
        foreach (var item in data.Items)
        {
            if (item.Kind == ItemKind.Url) continue;

            var exists = (item.Kind == ItemKind.App && item.LaunchTarget != null && File.Exists(item.LaunchTarget))
                         || File.Exists(item.Path)
                         || Directory.Exists(item.Path);

            var status = exists ? ItemStatus.Ok : ItemStatus.Missing;
            if (item.Status != status)
            {
                item.Status = status;
                changed = true;
            }
        }
        return changed;
    }

    public static Category? FindCategoryByPath(LibraryData data, string path)
        => data.Categories.FirstOrDefault(c => string.Equals(c.RootPath, path, StringComparison.OrdinalIgnoreCase));

    public static Item? FindItemByPath(LibraryData data, string path)
        => data.Items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));

    private static string DefaultDisplayName(string path, ItemKind kind)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Directory.Exists(trimmed)
            ? Path.GetFileName(trimmed)
            : TypeCatalog.DisplayNameForFile(trimmed);
    }
}

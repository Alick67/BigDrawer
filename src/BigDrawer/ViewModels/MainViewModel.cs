using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using BigDrawer.Models;
using BigDrawer.Services;
using BigDrawer.Views;

namespace BigDrawer.ViewModels;

public enum SortMode { Name, Mtime, Size, Usage }

/// <summary>主窗口的全部状态与动作。文件一律不复制、不移动。</summary>
public sealed class MainViewModel : ObservableObject
{
    private const int MaxVisible = 600;

    private readonly LibraryStore _store;
    private readonly List<ItemVM> _items = new();
    private readonly List<SideNode> _sideRoots = new();
    private CancellationTokenSource? _cts;

    private string _searchText = "";
    private TopGroup? _selectedGroup;
    private SideNode? _selectedSide;
    private SortMode _sortMode = SortMode.Name;
    private bool _isImporting;
    private string _importStatus = "";
    private double _importProgress;
    private string _emptyText = "";
    private bool _allLoading;
    private bool _deferredLoad;
    private string? _browsePath;
    private List<ItemVM> _browseItems = new();

    public MainViewModel(LibraryStore store, SettingsService settingsService, bool deferInitialLoad = false)
    {
        _store = store;
        SettingsService = settingsService;

        MigrateGroups();
        BuildItems();
        BuildGroups();
        var defaultGroup = Groups.FirstOrDefault(g => g.Key == "all") ?? Groups.FirstOrDefault();

        if (deferInitialLoad)
        {
            _deferredLoad = true;
            _selectedGroup = defaultGroup;
            if (_selectedGroup != null) _selectedGroup.IsSelected = true;
            return;
        }

        SelectedGroup = defaultGroup;
        Rebuild();
    }

    public void EnsureInitialLoaded()
    {
        if (!_deferredLoad) return;
        _deferredLoad = false;
        Rebuild();
    }

    public void OnAppsCacheRefreshed()
    {
        if (_deferredLoad) return;
        Rebuild();
    }

    public LibraryStore Store => _store;

    public SettingsService SettingsService { get; }

    public AppSettings Settings => SettingsService.Current;

    public ObservableCollection<TopGroup> Groups { get; } = new();

    public ObservableCollection<SideNode> SideNodes { get; } = new();

    public ObservableCollection<ItemVM> VisibleItems { get; } = new();

    /// <summary>供「归到分类」右键菜单使用的自定义一级分类。</summary>
    public IReadOnlyList<GroupConfig> CustomGroups => GroupContent.GetOrderedGroups(_store.Data);

    public List<int> SkeletonBlocks { get; } = Enumerable.Range(0, 12).ToList();

    public bool IsLoading
    {
        get => _allLoading;
        set
        {
            if (!Set(ref _allLoading, value)) return;
            OnPropertyChanged(nameof(HasNoItems));
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value)) return;
            OnPropertyChanged(nameof(HasSearchText));
            Rebuild();
        }
    }

    public bool HasSearchText => !string.IsNullOrEmpty(_searchText);

    public TopGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (!Set(ref _selectedGroup, value) || value == null) return;
            _deferredLoad = false;

            foreach (var group in Groups) group.IsSelected = ReferenceEquals(group, value);
            OnPropertyChanged(nameof(IsFilesGroup));
            OnPropertyChanged(nameof(IsNotFilesGroup));
            OnPropertyChanged(nameof(IsAllGroup));

            _browsePath = null;
            _browseItems = new List<ItemVM>();
            SelectedSide = null;

            if (value.IsFilesGroup)
            {
                BuildSideNodes();
                SelectSide(SideNodes.FirstOrDefault());
                return;
            }

            _sideRoots.Clear();
            SideNodes.Clear();
            Rebuild();
        }
    }

    public bool IsFilesGroup => SelectedGroup?.IsFilesGroup == true;

    public bool IsNotFilesGroup => !IsFilesGroup;

    public bool IsAllGroup => SelectedGroup?.Key == "all";

    public SideNode? SelectedSide
    {
        get => _selectedSide;
        private set => Set(ref _selectedSide, value);
    }

    public SortMode SortMode
    {
        get => _sortMode;
        set
        {
            if (!Set(ref _sortMode, value)) return;
            Rebuild();
        }
    }

    public bool IsImporting
    {
        get => _isImporting;
        private set => Set(ref _isImporting, value);
    }

    public string ImportStatus
    {
        get => _importStatus;
        private set => Set(ref _importStatus, value);
    }

    public double ImportProgress
    {
        get => _importProgress;
        private set => Set(ref _importProgress, value);
    }

    public string EmptyText
    {
        get => _emptyText;
        private set => Set(ref _emptyText, value);
    }

    public bool HasNoItems => VisibleItems.Count == 0 && !IsLoading;

    public int TotalCount => _items.Count;

    // ───────────────────────────── 一级 / 二级菜单 ─────────────────────────────

    private void MigrateGroups()
    {
        var changed = GroupContent.EnsureDefaultGroups(_store.Data);

        var fileKeys = _store.Data.Groups
            .Where(g => g.IsFilesGroup)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var category in _store.Data.Categories)
        {
            if (category.Group != null) continue;
            category.Group = "files";
            changed = true;
        }

        foreach (var item in _store.Data.Items)
        {
            if (item.Group != null) continue;
            item.Group = item.CategoryId is Guid id
                ? _store.Data.Categories.FirstOrDefault(c => c.Id == id)?.Group ?? "files"
                : "files";
            changed = true;
        }

        foreach (var item in _store.Data.Items)
        {
            if (item.Kind != ItemKind.File || item.Ext is not ("lnk" or "url" or "exe")) continue;
            var suffix = "." + item.Ext;
            if (!item.DisplayName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            item.DisplayName = item.DisplayName[..^suffix.Length];
            changed = true;
        }

        foreach (var category in _store.Data.Categories
                     .Where(c => c.RootPath != null && !fileKeys.Contains(c.Group ?? "files"))
                     .ToList())
        {
            foreach (var item in _store.Data.Items.Where(i => i.CategoryId == category.Id))
            {
                item.CategoryId = null;
            }

            _store.Data.Categories.Remove(category);
            changed = true;
        }

        if (changed) _store.Save();
    }

    private void BuildGroups()
    {
        Groups.Clear();
        Groups.Add(new TopGroup
        {
            Key = "all",
            Title = "全部",
            IconKey = "grid",
            IconPath = IconCatalog.GetPath("grid"),
        });

        foreach (var cfg in GroupContent.GetOrderedGroups(_store.Data))
        {
            Groups.Add(new TopGroup
            {
                Key = cfg.Key,
                Title = cfg.Title,
                IconKey = cfg.IconKey,
                IconPath = IconCatalog.GetPath(cfg.IconKey),
                IsCustom = true,
                IsFilesGroup = cfg.IsFilesGroup,
            });
        }
    }

    /// <summary>自定义窗口修改分类或应用归类后调用，实时刷新主界面。</summary>
    public void ReloadGroups()
    {
        var previousKey = SelectedGroup?.Key;
        BuildItems();
        BuildGroups();
        OnPropertyChanged(nameof(CustomGroups));

        var next = Groups.FirstOrDefault(g => string.Equals(g.Key, previousKey, StringComparison.OrdinalIgnoreCase))
                   ?? Groups.FirstOrDefault();

        _selectedGroup = null;
        SelectedGroup = next;
    }

    private void BuildSideNodes()
    {
        _sideRoots.Clear();
        SideNodes.Clear();
        if (SelectedGroup == null || !SelectedGroup.IsFilesGroup) return;

        var key = SelectedGroup.Key;
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

        _sideRoots.Add(new SideNode
        {
            Kind = SideKind.Desktop,
            Title = "桌面",
            Path = desktopPath,
            CanExpand = false,
        });

        foreach (var dir in GetSubDirectories(desktopPath))
        {
            _sideRoots.Add(CreateFolderNode(dir, 0));
        }

        foreach (var category in _store.Data.Categories
                     .Where(c => string.Equals(c.Group, key, StringComparison.OrdinalIgnoreCase) && c.ParentId == null)
                     .OrderBy(c => c.Order).ThenBy(c => c.Name, StringComparer.CurrentCulture))
        {
            _sideRoots.Add(new SideNode
            {
                Kind = SideKind.Category,
                Title = category.Name,
                CategoryId = category.Id,
                Path = category.RootPath,
                CanExpand = false,
            });
        }

        FlattenSideNodes();
    }

    private void FlattenSideNodes()
    {
        SideNodes.Clear();

        void Visit(SideNode node)
        {
            SideNodes.Add(node);
            if (!node.IsExpanded) return;
            foreach (var child in node.Children) Visit(child);
        }

        foreach (var root in _sideRoots) Visit(root);
    }

    private static readonly EnumerationOptions DirOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    private static IEnumerable<DirectoryInfo> GetSubDirectories(string path)
    {
        try
        {
            return new DirectoryInfo(path)
                .GetDirectories("*", DirOptions)
                .OrderBy(d => d.Name, StringComparer.CurrentCulture)
                .ToArray();
        }
        catch
        {
            return Array.Empty<DirectoryInfo>();
        }
    }

    private static SideNode CreateFolderNode(DirectoryInfo dir, int depth)
    {
        var node = new SideNode
        {
            Kind = SideKind.Folder,
            Title = dir.Name,
            Path = dir.FullName,
            Depth = depth,
            CanExpand = true,
        };

        try
        {
            if (dir.EnumerateDirectories("*", DirOptions).Any())
            {
                node.Children.Add(new SideNode { Title = "…", Kind = SideKind.Folder });
            }
        }
        catch { /* 忽略 */ }

        return node;
    }

    public void LoadFolderChildren(SideNode node)
    {
        if (node.Path is not { Length: > 0 } path || !Directory.Exists(path)) return;

        node.Children.Clear();
        foreach (var dir in GetSubDirectories(path))
        {
            node.Children.Add(CreateFolderNode(dir, node.Depth + 1));
        }

        node.OnChildrenChanged();
    }

    public void ToggleExpand(SideNode node)
    {
        if (!node.CanExpand) return;

        node.IsExpanded = !node.IsExpanded;
        if (node.IsExpanded)
        {
            if (node.Children.Count == 1 && node.Children[0].Title == "…") LoadFolderChildren(node);
            else if (node.Children.Count == 0) LoadFolderChildren(node);
        }

        FlattenSideNodes();
    }

    public void SelectSide(SideNode? node)
    {
        if (node == null) return;

        SelectedSide = node;
        foreach (var item in SideNodes) item.IsSelected = ReferenceEquals(item, node);

        _browsePath = null;
        _browseItems = new List<ItemVM>();

        switch (node.Kind)
        {
            case SideKind.Desktop:
                _browsePath = node.Path;
                _browseItems = BuildBrowseItems(node.Path, plainFilesOnly: true);
                break;
            case SideKind.Folder:
                _browsePath = node.Path;
                _browseItems = BuildBrowseItems(node.Path);
                break;
        }

        Rebuild();
    }

    private static List<ItemVM> BuildBrowseItems(string? path, bool plainFilesOnly = false)
    {
        var list = new List<ItemVM>();
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return list;

        try
        {
            foreach (var info in new DirectoryInfo(path).GetFiles("*", DirOptions))
            {
                if (info.Name.StartsWith("~$", StringComparison.Ordinal)) continue;
                var ext = info.Extension.TrimStart('.').ToLowerInvariant();
                if (plainFilesOnly && ext is "exe" or "lnk" or "url") continue;

                var isExe = ext == "exe";
                var item = new Item
                {
                    Kind = isExe ? ItemKind.App : ItemKind.File,
                    Path = info.FullName,
                    DisplayName = TypeCatalog.DisplayNameForFile(info.FullName),
                    Ext = ext,
                    Size = info.Length,
                    Mtime = info.LastWriteTime,
                    LaunchTarget = isExe ? info.FullName : null,
                };
                item.RefreshFingerprint();
                list.Add(new ItemVM(item));
            }
        }
        catch { /* 忽略 */ }

        return list;
    }

    // ───────────────────────────── 列表构建 ─────────────────────────────

    private void BuildItems()
    {
        _items.Clear();
        foreach (var model in _store.Data.Items) _items.Add(new ItemVM(model));
    }

    private HashSet<Guid> CollectCategoryTree(Guid rootId)
    {
        var ids = new HashSet<Guid> { rootId };
        var added = true;
        while (added)
        {
            added = false;
            foreach (var category in _store.Data.Categories)
            {
                if (category.ParentId is Guid parent && ids.Contains(parent) && ids.Add(category.Id)) added = true;
            }
        }
        return ids;
    }

    private List<ItemVM> BuildAllItems(int limit)
    {
        if (InstalledAppsService.HasCache) return GroupContent.Build(_store, "all", limit);

        if (!_allLoading)
        {
            IsLoading = true;
            _ = WarmUpInstalledAppsAsync();
        }

        return new List<ItemVM>();
    }

    private async Task WarmUpInstalledAppsAsync()
    {
        if (App.SlowLoad) await Task.Delay(4000);
        await InstalledAppsService.GetAllAsync();
        IsLoading = false;
        Rebuild();
    }

    /// <summary>搜索同时覆盖收纳库和（已缓存的）已安装应用。</summary>
    private IEnumerable<ItemVM> BuildSearchCorpus()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _items)
        {
            if (seen.Add(item.Model.Path)) yield return item;
        }

        if (!InstalledAppsService.HasCache)
        {
            _ = WarmUpInstalledAppsAsync();
            yield break;
        }

        foreach (var app in InstalledAppsService.GetAll())
        {
            if (seen.Add(app.LaunchPath)) yield return GroupContent.CreateAppItem(app);
        }
    }

    public void SetAppGroup(ItemVM item, string? group)
    {
        var path = item.Model.Path;
        if (string.IsNullOrWhiteSpace(path)) return;

        if (string.IsNullOrWhiteSpace(group)) _store.Data.AppGroups.Remove(path);
        else _store.Data.AppGroups[path] = group!;

        _store.Save();
        Rebuild();
        (Application.Current as App)?.RefreshDesktopGroupsContent();
    }

    public void Rebuild()
    {
        var term = SearchText.Trim();

        IEnumerable<ItemVM> query;

        if (term.Length > 0)
        {
            query = BuildSearchCorpus();
        }
        else if (_browsePath != null)
        {
            query = _browseItems;
        }
        else if (SelectedSide is { Kind: SideKind.Category, CategoryId: Guid categoryId })
        {
            var ids = CollectCategoryTree(categoryId);
            query = _items.Where(i => i.Model.CategoryId is Guid cid && ids.Contains(cid));
        }
        else
        {
            var key = SelectedGroup?.Key ?? "all";
            query = key == "all"
                ? BuildAllItems(400)
                : GroupContent.Build(_store, key, MaxVisible);
        }

        if (term.Length > 0)
        {
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(i => tokens.All(t => Matches(i, t)));
        }

        query = SortMode switch
        {
            SortMode.Mtime => query.OrderByDescending(i => i.Model.Mtime),
            SortMode.Size => query.OrderByDescending(i => i.Model.Size),
            SortMode.Usage => query.OrderByDescending(i => i.Model.LaunchCount).ThenByDescending(i => i.Model.LastOpened),
            _ => query.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        var ordered = query.ToList();
        VisibleItems.Clear();
        foreach (var item in ordered.Take(MaxVisible)) VisibleItems.Add(item);

        EmptyText = term.Length > 0
            ? $"没有找到「{term}」"
            : _browsePath != null ? "这个文件夹里没有文件" : "这个抽屉还是空的，拖入文件或点击上方新增";

        OnPropertyChanged(nameof(HasNoItems));
    }

    private static bool Matches(ItemVM item, string token)
        => item.Name.Contains(token, StringComparison.OrdinalIgnoreCase)
           || item.Initials.Contains(token, StringComparison.OrdinalIgnoreCase);

    // ───────────────────────────── 导入 ─────────────────────────────

    public async Task ImportPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;

        var folders = paths.Where(Directory.Exists).ToArray();
        var files = paths.Where(File.Exists).ToArray();
        if (folders.Length == 0 && files.Length == 0) return;

        var groupKey = SelectedGroup?.IsCustom == true ? SelectedGroup.Key : "files";

        _cts = new CancellationTokenSource();
        IsImporting = true;
        ImportProgress = 0;
        ImportStatus = "正在准备…";

        var token = _cts.Token;
        var progress = new Progress<ScanProgress>(p =>
        {
            ImportStatus = $"已读 {p.Count} 项 · 当前 {Shorten(p.Current)}";
        });

        try
        {
            await Task.Run(() => LibraryImporter.ImportPaths(_store.Data, paths, progress, token), token);

            foreach (var category in _store.Data.Categories.Where(c => c.Group == null))
            {
                category.Group = groupKey;
            }

            foreach (var item in _store.Data.Items.Where(i => i.Group == null))
            {
                item.Group = item.CategoryId is Guid id
                    ? _store.Data.Categories.FirstOrDefault(c => c.Id == id)?.Group ?? groupKey
                    : groupKey;
            }

            _store.Data.LastScan = DateTime.Now;
            _store.Save();
            BuildItems();
            BuildSideNodes();
            Rebuild();
            (Application.Current as App)?.RefreshDesktopGroupsContent();
        }
        catch (OperationCanceledException)
        {
            ImportStatus = "已取消";
        }
        finally
        {
            IsImporting = false;
            ImportProgress = 100;
        }
    }

    public void AddShortcut(string path, string? targetGroupKey = null)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;

        var groupKey = targetGroupKey ?? (SelectedGroup?.IsCustom == true ? SelectedGroup.Key : "files");
        var item = LibraryImporter.AddSingleEntry(_store.Data, path);
        if (item == null) return;

        item.Group = groupKey;
        item.CategoryId = null;
        _store.Save();
        BuildItems();
        BuildSideNodes();
        Rebuild();
        (Application.Current as App)?.RefreshDesktopGroupsContent();
    }

    public void AddUrl(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        if (LibraryImporter.FindItemByPath(_store.Data, url) != null) return;

        var groupKey = SelectedGroup?.IsCustom == true ? SelectedGroup.Key : "files";
        _store.Data.Items.Add(new Item
        {
            Kind = ItemKind.Url,
            Path = url,
            DisplayName = url,
            Group = groupKey,
        });
        _store.Save();
        BuildItems();
        BuildSideNodes();
        Rebuild();
        (Application.Current as App)?.RefreshDesktopGroupsContent();
    }

    private static string Shorten(string path)
        => path.Length <= 48 ? path : "…" + path[^46..];

    public void CancelImport() => _cts?.Cancel();

    // ───────────────────────────── 分类管理 ─────────────────────────────

    public string? GetCategoryRootPath(Guid id)
        => _store.Data.Categories.FirstOrDefault(c => c.Id == id)?.RootPath;

    public void RenameCategory(SideNode node, string name)
    {
        if (node.CategoryId is not Guid id || string.IsNullOrWhiteSpace(name)) return;
        var category = _store.Data.Categories.FirstOrDefault(c => c.Id == id);
        if (category == null) return;

        category.Name = name.Trim();
        _store.Save();
        BuildSideNodes();
    }

    public void DeleteCategory(SideNode node)
    {
        if (node.CategoryId is not Guid id) return;
        var category = _store.Data.Categories.FirstOrDefault(c => c.Id == id);
        if (category == null) return;

        var confirmed = MessageDialog.Confirm(Application.Current.MainWindow, "删除分类",
            $"删除分类「{category.Name}」？\n\n只移除记录，磁盘上的文件不会有任何改动。",
            "删除", "取消", danger: true);
        if (!confirmed) return;

        var ids = CollectCategoryTree(id);
        foreach (var item in _store.Data.Items.Where(i => i.CategoryId is Guid cid && ids.Contains(cid)))
        {
            item.CategoryId = null;
        }

        _store.Data.Categories.RemoveAll(c => ids.Contains(c.Id));
        _store.Save();
        BuildItems();
        BuildSideNodes();
        Rebuild();
    }

    // ───────────────────────────── 刷新 ─────────────────────────────

    public async Task RefreshAsync()
    {
        await InstalledAppsService.GetAllAsync(refresh: true);

        var fileGroupKeys = _store.Data.Groups
            .Where(g => g.IsFilesGroup)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var roots = _store.Data.Categories
            .Where(c => c.ParentId == null
                        && !string.IsNullOrWhiteSpace(c.RootPath)
                        && fileGroupKeys.Contains(c.Group ?? "files"))
            .Select(c => c.RootPath!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (roots.Length > 0) await ImportPathsAsync(roots);

        if (LibraryImporter.RefreshMissingState(_store.Data))
        {
            _store.Save();
            BuildItems();
            BuildSideNodes();
        }

        if (_browsePath != null)
        {
            _browseItems = BuildBrowseItems(_browsePath, plainFilesOnly: SelectedSide is { Kind: SideKind.Desktop });
        }

        Rebuild();
        (Application.Current as App)?.RefreshDesktopGroupsContent();
    }

    // ───────────────────────────── 动作 ─────────────────────────────

    public void Open(ItemVM item)
    {
        if (Launcher.Open(item.Model))
        {
            item.Model.LaunchCount++;
            item.Model.LastOpened = DateTime.Now;
            _store.Save();
            item.NotifyVisualsChanged();
        }
        else
        {
            MessageDialog.Info(Application.Current.MainWindow, "打不开",
                $"「{item.Name}」打不开。\n\n原文件可能已被移动或删除：\n{item.PathText}");
        }
    }

    public void Reveal(ItemVM item) => Launcher.RevealInExplorer(item.Model);

    public void OpenWith(ItemVM item) => Launcher.OpenWith(item.Model);

    public void Remove(ItemVM item, bool confirm = true)
    {
        if (confirm)
        {
            var confirmed = MessageDialog.Confirm(Application.Current.MainWindow, "移出收纳库",
                $"把「{item.Name}」移出收纳库？\n\n只会删掉这条记录，磁盘上的文件不会有任何改动。",
                "移出", "取消", danger: true);
            if (!confirmed) return;
        }

        _store.Data.Items.Remove(item.Model);
        _store.Save();
        BuildItems();
        BuildSideNodes();
        Rebuild();
        (Application.Current as App)?.RefreshDesktopGroupsContent();
    }

    public void RemoveMany(IEnumerable<ItemVM> items)
    {
        var list = items.ToList();
        if (list.Count == 0) return;

        var confirmed = MessageDialog.Confirm(Application.Current.MainWindow, "移出收纳库",
            $"把选中的 {list.Count} 项移出收纳库？\n\n只会删掉记录，磁盘上的文件不会有任何改动。",
            "移出", "取消", danger: true);
        if (!confirmed) return;

        foreach (var item in list) _store.Data.Items.Remove(item.Model);

        _store.Save();
        BuildItems();
        BuildSideNodes();
        Rebuild();
        (Application.Current as App)?.RefreshDesktopGroupsContent();
    }
}

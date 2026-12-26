using BigDrawer.Models;
using BigDrawer.ViewModels;

namespace BigDrawer.Services;

/// <summary>
/// 按一级分类构建条目列表。主窗口、桌面分组框和自定义窗口共用同一套逻辑。
/// </summary>
public static class GroupContent
{
    /// <summary>确保收纳库存在至少一份一级分类配置（老数据自动初始化默认 4 组）。</summary>
    public static bool EnsureDefaultGroups(LibraryData data)
    {
        if (data.Groups.Count > 0) return false;
        data.Groups.AddRange(GroupConfig.CreateDefaults());
        return true;
    }

    /// <summary>按 Order 返回所有一级分类配置。</summary>
    public static List<GroupConfig> GetOrderedGroups(LibraryData data)
    {
        EnsureDefaultGroups(data);
        return data.Groups
            .OrderBy(g => g.Order)
            .ThenBy(g => g.Title, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>生成新的唯一分类 Key。</summary>
    public static string CreateGroupKey() => "grp_" + Guid.NewGuid().ToString("N")[..8];

    public static List<ItemVM> Build(LibraryStore store, string groupKey, int limit = 400)
    {
        var result = new List<ItemVM>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var overrides = store.Data.AppGroups;

        switch (groupKey)
        {
            case "all":
                foreach (var app in InstalledAppsService.GetAll())
                {
                    if (result.Count >= limit) break;
                    if (!seen.Add(app.LaunchPath)) continue;
                    result.Add(CreateAppItem(app));
                }
                break;

            default:
                // 任意自定义分类 / 内置分类（games / chat / files / work / grp_xxx）
                var cfg = store.Data.Groups.FirstOrDefault(g =>
                    string.Equals(g.Key, groupKey, StringComparison.OrdinalIgnoreCase));

                foreach (var item in store.Data.Items)
                {
                    if (result.Count >= limit) break;
                    if (!string.Equals(item.Group, groupKey, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(item.Path)) continue;
                    result.Add(new ItemVM(item));
                }

                // 「文件」抽屉一般不自动混入已安装应用，除非用户手动指派
                var allowAutoClassify = cfg?.IsFilesGroup != true && groupKey is "games" or "chat" or "work";

                foreach (var app in InstalledAppsService.GetAll())
                {
                    if (result.Count >= limit) break;

                    var path = app.LaunchPath;

                    if (overrides.TryGetValue(path, out var assigned))
                    {
                        if (!string.Equals(assigned, groupKey, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    else if (!allowAutoClassify || AppClassifier.Classify(app) != groupKey)
                    {
                        continue;
                    }

                    if (!seen.Add(path)) continue;
                    result.Add(CreateAppItem(app));
                }
                break;
        }

        return result;
    }

    public static ItemVM CreateAppItem(InstalledApp app) => new(new Item
    {
        Kind = ItemKind.App,
        Path = app.LaunchPath,
        DisplayName = app.Name,
        Ext = app.ExePath != null ? "exe" : "",
        LaunchTarget = app.ExePath,
        IconSource = app.IconPath,
        IsInstalledApp = true,
    });
}

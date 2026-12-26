using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BigDrawer.Models;
using BigDrawer.Services;

namespace BigDrawer.ViewModels;

public sealed class ItemVM : ObservableObject
{
    private ImageSource? _icon;
    private bool _iconLoading;
    private string? _initials;

    public ItemVM(Item model) => Model = model;

    public Item Model { get; }

    public string Name => Model.DisplayName;

    public string Ext => Model.Ext;

    public string TypeLabel => TypeCatalog.Label(Model.Kind, Model.Ext);

    public string ToneClass => TypeCatalog.ToneClass(Model.Kind, Model.Ext);

    private string IconPath => Model.IconSource ?? (Model.Kind == ItemKind.App ? Model.LaunchPath : Model.Path);

    /// <summary>
    /// 异步懒加载图标：命中内存缓存直接返回；否则先返回轻量占位图标，后台加载完成后再刷新。
    /// </summary>
    public ImageSource Icon
    {
        get
        {
            if (_icon != null) return _icon;

            if (IconService.TryGetCached(IconPath, Model.Kind, Model.Ext, out var cached))
            {
                _icon = cached;
                return cached;
            }

            if (!_iconLoading)
            {
                _iconLoading = true;
                _ = LoadIconAsync();
            }

            return IconService.GetFallback(Model.Kind, Model.Ext);
        }
    }

    /// <summary>强制同步加载真实图标（仅用于开发截图模式）。</summary>
    public void EnsureIconSync()
    {
        _icon = IconService.Get(IconPath, Model.Kind, Model.Ext);
        OnPropertyChanged(nameof(Icon));
    }

    private async Task LoadIconAsync()
    {
        try
        {
            var loaded = await IconService.GetAsync(IconPath, Model.Kind, Model.Ext).ConfigureAwait(false);
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null) return;

            await dispatcher.InvokeAsync(() =>
            {
                _icon = loaded;
                _iconLoading = false;
                OnPropertyChanged(nameof(Icon));
            }, DispatcherPriority.Background);
        }
        catch
        {
            _iconLoading = false;
        }
    }

    public string Initials => _initials ??= PinyinHelper.GetInitials(Model.DisplayName);

    public string MetaText => Model.Kind == ItemKind.Url
        ? Model.Path
        : $"{TypeCatalog.HumanSize(Model.Size)} · {Model.Mtime:yyyy-MM-dd}";

    public string SubText => Model.Kind == ItemKind.Url
        ? "网址"
        : $"{TypeCatalog.HumanSize(Model.Size)} · {Model.Mtime:MM-dd}";

    public string PathText => Model.Path;

    public bool IsMissing => Model.IsMissing;

    public string TagsText => string.Join(" ", Model.Tags);

    public string Tooltip =>
        $"{Name}\n{TypeLabel}\n{Model.Path}\n大小 {TypeCatalog.HumanSize(Model.Size)} · 修改 {Model.Mtime:yyyy-MM-dd HH:mm}" +
        (Model.LastOpened.HasValue ? $"\n最近打开 {Model.LastOpened:yyyy-MM-dd HH:mm}" : "") +
        (IsMissing ? "\n\n原文件已不在原位置" : "");

    public void NotifyVisualsChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(SubText));
        OnPropertyChanged(nameof(Tooltip));
        OnPropertyChanged(nameof(Icon));
    }
}

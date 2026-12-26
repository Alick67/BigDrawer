using System.Collections.ObjectModel;
using System.Windows;

namespace BigDrawer.ViewModels;

/// <summary>一级菜单项（顶部固定「全部」，中间为用户自定义分类，底部固定「收藏」「最近」）。</summary>
public sealed class TopGroup : ObservableObject
{
    public string Key { get; init; } = "";

    public string Title { get; init; } = "";

    public string IconKey { get; init; } = "grid";

    public bool IsPinned { get; init; }

    public bool IsCustom { get; init; }

    public bool IsFilesGroup { get; init; }

    /// <summary>是否需要在它前面画一条细分隔线。</summary>
    public bool HasSeparatorBefore { get; init; }

    /// <summary>线条图标的 Path Data（24×24 视口）。</summary>
    public string IconPath { get; init; } = "";

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }
}

public enum SideKind
{
    /// <summary>桌面（动态扫描，不落库）。</summary>
    Desktop,
    /// <summary>导入的文件夹分类（落库）。</summary>
    Category,
    /// <summary>桌面/子目录里的文件夹（动态）。</summary>
    Folder,
}

/// <summary>二级 / 三级菜单节点。</summary>
public sealed class SideNode : ObservableObject
{
    public SideKind Kind { get; init; }

    public string Title { get; init; } = "";

    public string? Path { get; init; }

    public Guid? CategoryId { get; init; }

    public int Depth { get; init; }

    public bool CanExpand { get; init; }

    public ObservableCollection<SideNode> Children { get; } = new();

    public Thickness Indent => new(8 + Depth * 14, 0, 0, 0);

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!Set(ref _isExpanded, value)) return;
            OnPropertyChanged(nameof(ChevronPath));
        }
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public string ChevronPath => CanExpand
        ? (IsExpanded ? Services.IconCatalog.ChevronDown : Services.IconCatalog.ChevronRight)
        : "";

    public bool HasChildren => Children.Count > 0;

    public void OnChildrenChanged()
    {
        OnPropertyChanged(nameof(HasChildren));
        OnPropertyChanged(nameof(ChevronPath));
    }
}

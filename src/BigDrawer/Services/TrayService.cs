using System.Drawing;
using System.Windows.Forms;

namespace BigDrawer.Services;

/// <summary>托盘常驻：关闭窗口后仍可从托盘唤回，并直接管理底部应用栏、桌面分组框、自定义和设置。</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly ToolStripMenuItem _desktopEnabledItem;
    private readonly ToolStripMenuItem _lockAllItem;
    private readonly ToolStripMenuItem _dockEnabledItem;
    private readonly ToolStripMenuItem _dockBorderItem;
    private readonly ToolStripMenuItem _dockLockedItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private bool _disposed;

    public TrayService(
        Func<bool> isDesktopEnabled,
        Func<bool> areAllDesktopLocked,
        Func<bool> isBottomDockEnabled,
        Func<bool> isBottomDockBordered,
        Func<bool> isBottomDockLocked,
        Func<bool> isAutoStartEnabled)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("显示叠页", null, (_, _) => ShowRequested?.Invoke());
        menu.Items.Add("导入文件夹…", null, (_, _) => ImportRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());

        // 底部应用栏子菜单
        var dockMenu = new ToolStripMenuItem("底部应用栏");
        _dockEnabledItem = new ToolStripMenuItem("启用底部应用栏") { CheckOnClick = false };
        _dockEnabledItem.Click += (_, _) => ToggleBottomDockRequested?.Invoke();
        _dockBorderItem = new ToolStripMenuItem("显示边框") { CheckOnClick = false };
        _dockBorderItem.Click += (_, _) => ToggleBottomDockBorderRequested?.Invoke();
        _dockLockedItem = new ToolStripMenuItem("锁定") { CheckOnClick = false };
        _dockLockedItem.Click += (_, _) => ToggleBottomDockLockRequested?.Invoke();
        var dockResetItem = new ToolStripMenuItem("重置到底部居中", null, (_, _) => ResetBottomDockRequested?.Invoke());
        var dockCustomizeItem = new ToolStripMenuItem("自定义底部应用栏…", null, (_, _) => CustomizeBottomDockRequested?.Invoke());

        dockMenu.DropDownItems.Add(_dockEnabledItem);
        dockMenu.DropDownItems.Add(_dockBorderItem);
        dockMenu.DropDownItems.Add(_dockLockedItem);
        dockMenu.DropDownItems.Add(dockResetItem);
        dockMenu.DropDownItems.Add(new ToolStripSeparator());
        dockMenu.DropDownItems.Add(dockCustomizeItem);

        // 桌面分组框子菜单
        var desktopMenu = new ToolStripMenuItem("桌面分组框");
        _desktopEnabledItem = new ToolStripMenuItem("启用桌面分组框") { CheckOnClick = false };
        _desktopEnabledItem.Click += (_, _) => ToggleDesktopGroupsRequested?.Invoke();

        var expandAllItem = new ToolStripMenuItem("全部展开", null, (_, _) => ExpandAllDesktopRequested?.Invoke());
        var collapseAllItem = new ToolStripMenuItem("全部折叠", null, (_, _) => CollapseAllDesktopRequested?.Invoke());
        _lockAllItem = new ToolStripMenuItem("锁定", null, (_, _) => ToggleLockAllDesktopRequested?.Invoke());
        var resetLayoutItem = new ToolStripMenuItem("重置分组框位置", null, (_, _) => ResetDesktopLayoutRequested?.Invoke());

        desktopMenu.DropDownItems.Add(_desktopEnabledItem);
        desktopMenu.DropDownItems.Add(new ToolStripSeparator());
        desktopMenu.DropDownItems.Add(expandAllItem);
        desktopMenu.DropDownItems.Add(collapseAllItem);
        desktopMenu.DropDownItems.Add(_lockAllItem);
        desktopMenu.DropDownItems.Add(resetLayoutItem);

        _autoStartItem = new ToolStripMenuItem("开机自动启动") { CheckOnClick = false };
        _autoStartItem.Click += (_, _) => ToggleAutoStartRequested?.Invoke();

        menu.Items.Add(dockMenu);
        menu.Items.Add(desktopMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autoStartItem);
        menu.Items.Add("设置…", null, (_, _) => SettingsRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitRequested?.Invoke());

        menu.Opening += (_, _) =>
        {
            var dockOn = isBottomDockEnabled();
            _dockEnabledItem.Checked = dockOn;
            _dockBorderItem.Enabled = dockOn;
            _dockBorderItem.Checked = isBottomDockBordered();
            _dockLockedItem.Enabled = dockOn;
            _dockLockedItem.Checked = isBottomDockLocked();
            dockResetItem.Enabled = dockOn;

            var enabled = isDesktopEnabled();
            _desktopEnabledItem.Checked = enabled;
            expandAllItem.Enabled = enabled;
            collapseAllItem.Enabled = enabled;
            _lockAllItem.Enabled = enabled;
            _lockAllItem.Checked = areAllDesktopLocked();
            resetLayoutItem.Enabled = enabled;
            _autoStartItem.Checked = isAutoStartEnabled();
        };

        _notify = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "叠页 · 桌面美化与应用收纳",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _notify.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public event Action? ShowRequested;
    public event Action? ImportRequested;
    public event Action? ToggleBottomDockRequested;
    public event Action? ToggleBottomDockBorderRequested;
    public event Action? ToggleBottomDockLockRequested;
    public event Action? ResetBottomDockRequested;
    public event Action? CustomizeBottomDockRequested;
    public event Action? ToggleDesktopGroupsRequested;
    public event Action? ExpandAllDesktopRequested;
    public event Action? CollapseAllDesktopRequested;
    public event Action? ToggleLockAllDesktopRequested;
    public event Action? ResetDesktopLayoutRequested;
    public event Action? ToggleAutoStartRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notify.Visible = false;
        _notify.Dispose();
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon != null) return icon;
            }
        }
        catch { /* 默认图标兜底 */ }

        return SystemIcons.Application;
    }
}

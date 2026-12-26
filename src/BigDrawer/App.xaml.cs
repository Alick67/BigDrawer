using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using BigDrawer.Services;
using BigDrawer.Views;

namespace BigDrawer;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\BigDrawer_SingleInstance_Mutex";
    private const string WakeUpEventName = "Local\\BigDrawer_WakeUp_Event";

    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _wakeRegistration;

    private TrayService? _tray;
    private MainWindow? _window;
    private BottomDockWindow? _bottomDock;
    private readonly List<DesktopGroupWindow> _desktopGroups = new();
    private readonly CancellationTokenSource _shutdownCts = new();

    public static bool SlowLoad { get; private set; }

    private bool _silentMode;
    private bool _exitingApp;

    public LibraryStore Store { get; private set; } = null!;

    public SettingsService SettingsService { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        var allArgs = Environment.GetCommandLineArgs();
        _silentMode = e.Args.Contains("--screenshot")
                      || allArgs.Contains("--screenshot")
                      || e.Args.Contains("--desktop-shot")
                      || allArgs.Contains("--desktop-shot")
                      || e.Args.Contains("--bottom-dock-shot")
                      || allArgs.Contains("--bottom-dock-shot")
                      || e.Args.Contains("--tray-bar-shot")
                      || allArgs.Contains("--tray-bar-shot");
        DebugLog.Write($"App.OnStartup silent={_silentMode}");

        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            DebugLog.Write("AppDomain 未处理异常: " + (args.ExceptionObject as Exception));

        base.OnStartup(e);

        // 单实例防重开：若已有实例在运行，发送唤醒信号把已有窗口叫到前台后退出
        if (!_silentMode)
        {
            _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(WakeUpEventName, out var existingEvent))
                    {
                        using (existingEvent) existingEvent.Set();
                    }
                }
                catch
                {
                    // 唤醒失败时直接安静退出
                }

                _instanceMutex.Dispose();
                _instanceMutex = null;
                Shutdown(0);
                return;
            }

            _ownsMutex = true;
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeUpEventName);
            _wakeRegistration = ThreadPool.RegisterWaitForSingleObject(
                _wakeEvent,
                (_, timedOut) =>
                {
                    if (timedOut) return;
                    Dispatcher.BeginInvoke(() => _window?.ShowFromTray());
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }

        // 统一只加载一次收纳库
        Store = new LibraryStore();
        Store.Load();
        if (GroupContent.EnsureDefaultGroups(Store.Data)) Store.Save();

        IconService.Initialize(Store.IconCacheDir);
        InstalledAppsService.Initialize(Store.RootDir);
        SettingsService = new SettingsService(Store.RootDir);
        ThemeManager.Init(SettingsService.Current);

        var isAutoStart = e.Args.Contains("--autostart") || allArgs.Contains("--autostart");

        // 优先使用本地启动缓存秒开；所有非紧急后台维护统一延后至启动 2 分钟后执行
        SlowLoad = e.Args.Contains("--slow-load");
        if (!_silentMode)
        {
            var hasDiskCache = InstalledAppsService.HasDiskCache;
            if (!hasDiskCache)
            {
                // 首次运行尚无 apps-cache.json：后台生成首份启动缓存
                _ = Task.Run(async () =>
                {
                    if (SlowLoad) await Task.Delay(4000, _shutdownCts.Token).ConfigureAwait(false);
                    else if (isAutoStart) await Task.Delay(3500, _shutdownCts.Token).ConfigureAwait(false);
                    if (_shutdownCts.IsCancellationRequested) return;
                    await InstalledAppsService.GetAllAsync().ConfigureAwait(false);
                });
            }

            ScheduleDeferredMaintenance(needsAppRefreshAt2Min: hasDiskCache);
        }

        // 开发用：单独渲染一个桌面分组卡片
        var desktopShotIndex = Array.IndexOf(e.Args, "--desktop-shot");
        if (desktopShotIndex >= 0 && desktopShotIndex + 1 < e.Args.Length)
        {
            var shotPath = e.Args[desktopShotIndex + 1];
            var key = desktopShotIndex + 2 < e.Args.Length ? e.Args[desktopShotIndex + 2] : "games";
            var groupCfg = GroupContent.GetOrderedGroups(Store.Data)
                .FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase))
                ?? GroupContent.GetOrderedGroups(Store.Data).First();

            if (e.Args.Contains("--dark")) ThemeManager.Apply(true, force: true);
            else if (e.Args.Contains("--light")) ThemeManager.Apply(false, force: true);

            var demo = new DesktopGroupWindow(Store, SettingsService, groupCfg, previewMode: true);
            demo.Show();

            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(900);
                demo.EnsureIconsLoadedForShot();
                await Task.Delay(200);
                demo.SaveShot(shotPath);
                demo.Close();
                Shutdown();
            }), DispatcherPriority.Background);

            return;
        }

        // 开发用：单独渲染底部悬浮应用栏
        var bottomDockShotIndex = Array.IndexOf(e.Args, "--bottom-dock-shot");
        if (bottomDockShotIndex >= 0 && bottomDockShotIndex + 1 < e.Args.Length)
        {
            var shotPath = e.Args[bottomDockShotIndex + 1];
            SettingsService.Current.BottomDockShowBorder = e.Args.Contains("--border");
            SettingsService.Current.BottomDockLocked = e.Args.Contains("--locked");

            if (e.Args.Contains("--dark")) ThemeManager.Apply(true, force: true);
            else if (e.Args.Contains("--light")) ThemeManager.Apply(false, force: true);

            // 若当前无用户图标，临时填充几项常见文件/系统程序让验收图直观清晰
            if (Store.Data.DockItems.Count == 0)
            {
                foreach (var sample in new[]
                         {
                             Environment.ExpandEnvironmentVariables(@"%WINDIR%\explorer.exe"),
                             Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\notepad.exe"),
                             Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\calc.exe"),
                             Environment.ExpandEnvironmentVariables(@"%WINDIR%\System32\mspaint.exe"),
                         })
                {
                    var item = Launcher.BuildDockItemFromPath(sample);
                    if (item != null) Store.Data.DockItems.Add(item);
                }
            }

            var demoDock = new BottomDockWindow(Store, SettingsService, previewMode: true);
            demoDock.Show();

            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(700);
                demoDock.EnsureIconsLoadedForShot();
                await Task.Delay(200);
                demoDock.SaveShot(shotPath);
                demoDock.Close();
                Shutdown();
            }), DispatcherPriority.Background);

            return;
        }

        // 开发用：单独渲染自绘后台应用栏
        var trayShotIndex = Array.IndexOf(e.Args, "--tray-bar-shot");
        if (trayShotIndex >= 0 && trayShotIndex + 1 < e.Args.Length)
        {
            var shotPath = e.Args[trayShotIndex + 1];
            if (e.Args.Contains("--dark")) ThemeManager.Apply(true, force: true);
            else if (e.Args.Contains("--light")) ThemeManager.Apply(false, force: true);

            var demoTray = new BackgroundTrayWindow(previewMode: true);
            demoTray.LoadSamplesForShot();
            demoTray.Show();

            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(300);
                demoTray.SaveShot(shotPath);
                demoTray.Close();
                Shutdown();
            }), DispatcherPriority.Background);

            return;
        }

        var silentBoot = isAutoStart && !_silentMode && SettingsService.Current.CloseToTray;
        if (silentBoot)
        {
            // 开机静默自启：先显示底部应用栏与托盘，再创建延后加载的隐藏主窗口，确保秒级可点击
            if (SettingsService.Current.ShowBottomDock)
            {
                SyncBottomDock();
            }

            InitTrayService();

            _window = new MainWindow(Store, SettingsService, deferInitialLoad: true);
            MainWindow = _window;
            _window.EnsureBackgroundReady();

            if (SettingsService.Current.ShowDesktopGroups || e.Args.Contains("--desktop"))
            {
                SettingsService.Current.ShowDesktopGroups = true;
                SyncDesktopGroups();
            }
            return;
        }

        _window = new MainWindow(Store, SettingsService, deferInitialLoad: false);
        MainWindow = _window;
        _window.Show();

        if (_silentMode) return;

        if (SettingsService.Current.ShowBottomDock)
        {
            SyncBottomDock();
        }

        if (SettingsService.Current.ShowDesktopGroups || e.Args.Contains("--desktop"))
        {
            SettingsService.Current.ShowDesktopGroups = true;
            SyncDesktopGroups();
        }

        InitTrayService();
    }

    private void InitTrayService()
    {
        if (_tray != null) return;

        _tray = new TrayService(
            isDesktopEnabled: () => SettingsService.Current.ShowDesktopGroups,
            areAllDesktopLocked: AreAllDesktopGroupsLocked,
            isBottomDockEnabled: () => SettingsService.Current.ShowBottomDock,
            isBottomDockBordered: () => SettingsService.Current.BottomDockShowBorder,
            isBottomDockLocked: () => SettingsService.Current.BottomDockLocked,
            isAutoStartEnabled: AutoStartService.IsEnabled);

        _tray.ShowRequested += () => _window?.ShowFromTray();
        _tray.ImportRequested += async () =>
        {
            if (_window != null) await _window.ImportFromTrayAsync();
        };
        _tray.ToggleBottomDockRequested += () =>
        {
            SettingsService.Current.ShowBottomDock = !SettingsService.Current.ShowBottomDock;
            SettingsService.Save();
            SyncBottomDock();
        };
        _tray.ToggleBottomDockBorderRequested += () =>
        {
            SettingsService.Current.BottomDockShowBorder = !SettingsService.Current.BottomDockShowBorder;
            SettingsService.Save();
            _bottomDock?.ApplyAppearance();
        };
        _tray.ToggleBottomDockLockRequested += () =>
        {
            SettingsService.Current.BottomDockLocked = !SettingsService.Current.BottomDockLocked;
            SettingsService.Save();
            _bottomDock?.ApplyAppearance();
        };
        _tray.ResetBottomDockRequested += () => _bottomDock?.ResetPosition();
        _tray.CustomizeBottomDockRequested += () => OpenCustomizeFromOutside("dock");
        _tray.ToggleDesktopGroupsRequested += () =>
        {
            SettingsService.Current.ShowDesktopGroups = !SettingsService.Current.ShowDesktopGroups;
            SettingsService.Save();
            SyncDesktopGroups();
        };
        _tray.ExpandAllDesktopRequested += () => SetAllDesktopGroupsCollapsed(false);
        _tray.CollapseAllDesktopRequested += () => SetAllDesktopGroupsCollapsed(true);
        _tray.ToggleLockAllDesktopRequested += () => SetAllDesktopGroupsLocked(!AreAllDesktopGroupsLocked());
        _tray.ResetDesktopLayoutRequested += ResetDesktopGroupLayouts;
        _tray.ToggleAutoStartRequested += () =>
        {
            var next = !AutoStartService.IsEnabled();
            if (!AutoStartService.SetEnabled(next, out var err) && !string.IsNullOrEmpty(err))
            {
                MessageDialog.Info(_window, "开机自启动", err);
            }
        };
        _tray.SettingsRequested += () =>
        {
            _window?.ShowFromTray();
            _window?.OpenSettings();
        };
        _tray.ExitRequested += ExitApplication;
    }

    /// <summary>
    /// 启动后 2 分钟再执行非紧急后台维护：修正自启路径、清理过期图标缓存、静默刷新应用缓存并在有变化时更新界面。
    /// </summary>
    private void ScheduleDeferredMaintenance(bool needsAppRefreshAt2Min)
    {
        var ct = _shutdownCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;

                AutoStartService.SyncPathIfEnabled();
                IconService.RunDiskCacheCleanup();

                if (needsAppRefreshAt2Min && !ct.IsCancellationRequested)
                {
                    var changed = await InstalledAppsService.RefreshAndDetectChangesAsync().ConfigureAwait(false);
                    if (changed && !ct.IsCancellationRequested)
                    {
                        await Dispatcher.InvokeAsync(() =>
                        {
                            _window?.RefreshAppsFromCacheUpdate();
                            RefreshDesktopGroupsContent();
                        }, DispatcherPriority.Background);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 程序退出，取消延后维护
            }
            catch (Exception ex)
            {
                DebugLog.Write("延后维护异常: " + ex.Message);
            }
        }, ct);
    }

    // ───────────────────── 桌面分组框管理 ─────────────────────

    public bool AreAllDesktopGroupsLocked()
    {
        if (_desktopGroups.Count == 0) return false;
        return _desktopGroups.All(g => g.IsLocked);
    }

    /// <summary>根据 ShowDesktopGroups 与当前自定义分类同步桌面分组窗口。</summary>
    public void SyncDesktopGroups()
    {
        if (!SettingsService.Current.ShowDesktopGroups)
        {
            CloseDesktopGroups();
            return;
        }

        var wanted = GroupContent.GetOrderedGroups(Store.Data)
            .Where(g => g.ShowOnDesktop)
            .ToList();

        var wantedKeys = wanted.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 移除已被删除或取消桌面显示的分组
        foreach (var existing in _desktopGroups.Where(w => !wantedKeys.Contains(w.GroupKey)).ToList())
        {
            try
            {
                existing.SaveLayout();
                existing.Close();
            }
            catch { /* 忽略 */ }
            _desktopGroups.Remove(existing);
        }

        // 更新已有窗口 / 创建新窗口
        var index = 0;
        foreach (var cfg in wanted)
        {
            var existing = _desktopGroups.FirstOrDefault(w =>
                string.Equals(w.GroupKey, cfg.Key, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                existing.UpdateConfig(cfg);
                existing.Refresh();
            }
            else
            {
                var window = new DesktopGroupWindow(Store, SettingsService, cfg);
                _desktopGroups.Add(window);
                window.Show();
            }
            index++;
        }
    }

    public void RefreshDesktopGroupsContent()
    {
        foreach (var group in _desktopGroups) group.Refresh();
    }

    public void SetAllDesktopGroupsCollapsed(bool collapsed)
    {
        foreach (var group in _desktopGroups) group.SetCollapsed(collapsed);
    }

    public void SetAllDesktopGroupsLocked(bool locked)
    {
        foreach (var group in _desktopGroups) group.SetLocked(locked);
    }

    public void ResetDesktopGroupLayouts()
    {
        SettingsService.Current.DesktopGroups.Clear();
        SettingsService.Save();

        var index = 0;
        foreach (var group in _desktopGroups)
        {
            group.ResetPosition(index++);
        }
    }

    public void NotifyGroupsChanged()
    {
        _window?.ReloadGroups();
        SyncDesktopGroups();
    }

    private void CloseDesktopGroups()
    {
        foreach (var group in _desktopGroups.ToList())
        {
            try
            {
                group.SaveLayout();
                group.Close();
            }
            catch { /* 忽略 */ }
        }

        _desktopGroups.Clear();
    }

    // ───────────────────── 底部应用栏管理 ─────────────────────

    public void SyncBottomDock()
    {
        if (!SettingsService.Current.ShowBottomDock)
        {
            CloseBottomDock();
            return;
        }

        if (_bottomDock == null)
        {
            _bottomDock = new BottomDockWindow(Store, SettingsService);
            _bottomDock.Show();
        }
        else
        {
            _bottomDock.ApplyAppearance();
            _bottomDock.RefreshItems();
        }
    }

    public void RefreshBottomDock()
    {
        _bottomDock?.ApplyAppearance();
        _bottomDock?.RefreshItems();
    }

    public void ResetBottomDockPosition() => _bottomDock?.ResetPosition();

    public Point? GetBottomDockMenuOriginDip() => _bottomDock?.GetMenuButtonCenterDip();

    private void CloseBottomDock()
    {
        if (_bottomDock == null) return;
        try { _bottomDock.Close(); } catch { /* 忽略 */ }
        _bottomDock = null;
    }

    public void OpenCustomizeFromOutside(string? initialTab = null)
    {
        _window?.ShowFromTray();
        _window?.OpenSettings(initialTab ?? "groups");
    }

    public void ApplyMainWindowSize(double? width = null, double? height = null)
        => _window?.ApplyWindowSize(width, height);

    public void ApplyMainWindowSidebarStyle()
        => _window?.ApplySidebarStyle();

    public void ExitApplication()
    {
        DebugLog.Write($"ExitApplication 进入，_exitingApp={_exitingApp}");
        if (_exitingApp) return;
        _exitingApp = true;
        _shutdownCts.Cancel();

        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                CloseBottomDock();
                CloseDesktopGroups();
                DebugLog.Write("底部应用栏与桌面分组框已保存并关闭");

                _tray?.Dispose();
                _tray = null;
                DebugLog.Write("托盘已释放");

                _window?.ExitApplication();
                DebugLog.Write("主窗口已关闭");

                ReleaseSingleInstance();

                Shutdown();
                DebugLog.Write("Shutdown 已调用");
            }
            catch (Exception ex)
            {
                DebugLog.Write("退出异常: " + ex);
            }
        }), DispatcherPriority.Background);
    }

    private void ReleaseSingleInstance()
    {
        try
        {
            _wakeRegistration?.Unregister(null);
            _wakeRegistration = null;
        }
        catch { /* 忽略 */ }

        try
        {
            _wakeEvent?.Dispose();
            _wakeEvent = null;
        }
        catch { /* 忽略 */ }

        if (_instanceMutex != null)
        {
            if (_ownsMutex)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { /* 忽略 */ }
                _ownsMutex = false;
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shutdownCts.Cancel();
        _shutdownCts.Dispose();
        CloseBottomDock();
        CloseDesktopGroups();
        _tray?.Dispose();
        ReleaseSingleInstance();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        DebugLog.Write("未处理异常: " + e.Exception);

        if (_silentMode)
        {
            e.Handled = true;
            Shutdown(1);
            return;
        }

        MessageBox.Show(
            "叠页遇到一个问题：\n\n" + e.Exception.Message,
            "叠页",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}

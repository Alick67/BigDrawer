using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BigDrawer.Models;
using BigDrawer.Services;
using BigDrawer.ViewModels;

namespace BigDrawer.Views;

/// <summary>
/// 统一设置中心：按「常规与外观 / 一级分类 / 应用归类 / 底部应用栏 / 桌面分组框」五大区域集中管理，
/// 所有切换在同一窗口内完成，不重复弹窗跳转；修改即时生效并自动保存。
/// </summary>
public partial class SettingsWindow : Window
{
    public sealed class GroupChoice
    {
        public string Key { get; init; } = "";
        public string Title { get; init; } = "";
        public override string ToString() => Title;
    }

    public sealed class GroupEditVM : ObservableObject
    {
        public GroupEditVM(GroupConfig model) => Model = model;

        public GroupConfig Model { get; }

        public string Key => Model.Key;

        public string Title
        {
            get => Model.Title;
            set
            {
                if (Model.Title == value) return;
                Model.Title = value;
                OnPropertyChanged();
            }
        }

        public string IconKey
        {
            get => Model.IconKey;
            set
            {
                if (Model.IconKey == value) return;
                Model.IconKey = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IconPath));
            }
        }

        public string IconPath => IconCatalog.GetPath(Model.IconKey);

        public bool ShowOnDesktop
        {
            get => Model.ShowOnDesktop;
            set
            {
                if (Model.ShowOnDesktop == value) return;
                Model.ShowOnDesktop = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BadgeText));
            }
        }

        public bool CanDelete => !Model.IsFilesGroup;

        public string BadgeText => (Model.IsFilesGroup ? "文件抽屉 · " : "应用/快捷 · ")
                                   + (Model.ShowOnDesktop ? "桌面显示" : "仅主窗口");
    }

    public sealed class AppAssignVM : ObservableObject
    {
        private readonly LibraryStore _store;
        private readonly Action _onChanged;
        private bool _isChecked;

        public AppAssignVM(InstalledApp app, LibraryStore store, List<GroupChoice> options, Action onChanged)
        {
            App = app;
            _store = store;
            GroupOptions = options;
            _onChanged = onChanged;
        }

        public InstalledApp App { get; }

        public string Name => App.Name;

        public List<GroupChoice> GroupOptions { get; }

        public bool IsChecked
        {
            get => _isChecked;
            set => Set(ref _isChecked, value);
        }

        public string SelectedGroupKey
        {
            get => _store.Data.AppGroups.TryGetValue(App.LaunchPath, out var g) ? g : "";
            set
            {
                if (string.IsNullOrEmpty(value)) _store.Data.AppGroups.Remove(App.LaunchPath);
                else _store.Data.AppGroups[App.LaunchPath] = value;

                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentLabel));
                _onChanged();
            }
        }

        public string CurrentLabel
        {
            get
            {
                if (_store.Data.AppGroups.TryGetValue(App.LaunchPath, out var assigned))
                {
                    var match = GroupOptions.FirstOrDefault(o => string.Equals(o.Key, assigned, StringComparison.OrdinalIgnoreCase));
                    return match != null ? $"手动：{match.Title}" : "手动归类";
                }

                var auto = AppClassifier.Classify(App);
                if (auto == null) return "未归类（仅在「全部」）";
                var autoOpt = GroupOptions.FirstOrDefault(o => string.Equals(o.Key, auto, StringComparison.OrdinalIgnoreCase));
                return autoOpt != null ? $"自动：{autoOpt.Title}" : "自动归类";
            }
        }

        public void NotifyGroupChanged()
        {
            OnPropertyChanged(nameof(SelectedGroupKey));
            OnPropertyChanged(nameof(CurrentLabel));
        }
    }

    public sealed class DockEditVM : ObservableObject
    {
        public DockEditVM(DockItem model)
        {
            Model = model;
            var iconPath = model.IconSource ?? (model.Kind == ItemKind.App && !string.IsNullOrEmpty(model.LaunchTarget)
                ? model.LaunchTarget!
                : model.Path);
            Icon = IconService.Get(iconPath, model.Kind, model.Ext);
        }

        public DockItem Model { get; }
        public string DisplayName => Model.DisplayName;
        public string PathText => Model.Path;
        public ImageSource Icon { get; }
    }

    public sealed class DockCandidateVM : ObservableObject
    {
        public string Name { get; init; } = "";
        public string KeyPath { get; init; } = "";
        public string SourceLabel { get; init; } = "";
        public Func<DockItem> Build { get; init; } = null!;

        private bool _isAdded;
        public bool IsAdded
        {
            get => _isAdded;
            set
            {
                if (!Set(ref _isAdded, value)) return;
                OnPropertyChanged(nameof(CanAdd));
                OnPropertyChanged(nameof(ActionText));
            }
        }

        public bool CanAdd => !_isAdded;
        public string ActionText => _isAdded ? "已加入" : "＋ 加入";
    }

    private readonly LibraryStore _store;
    private readonly SettingsService _settings;
    private readonly ObservableCollection<GroupEditVM> _groups = new();
    private readonly ObservableCollection<DockEditVM> _dockItems = new();
    private readonly List<DockCandidateVM> _dockCandidates = new();
    private readonly List<AppAssignVM> _allApps = new();

    private bool _loaded;
    private bool _syncingEditor;
    private bool _groupsDirty;

    public SettingsWindow(LibraryStore store, SettingsService settings, string? initialTab = null)
    {
        InitializeComponent();
        WindowChromeHelper.Attach(this, RootCard, cornerRadius: 22, resizable: true);

        _store = store;
        _settings = settings;

        IconPickerHost.ItemsSource = IconCatalog.GroupIcons;
        GroupsList.ItemsSource = _groups;
        DockItemsList.ItemsSource = _dockItems;

        LoadGeneralSettings();
        LoadGroupsList();
        LoadDesktopSettings();
        LoadDockSettings();

        _loaded = true;
        SelectTab(string.IsNullOrWhiteSpace(initialTab) ? "general" : initialTab);
    }

    // ───────── 左侧分区导航 ─────────

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tab }) return;
        SelectTab(tab);
    }

    public void SelectTab(string tab)
    {
        var key = tab.ToLowerInvariant() switch
        {
            "groups" => "groups",
            "apps" => "apps",
            "dock" => "dock",
            "desktop" => "desktop",
            _ => "general",
        };

        NavGeneralBtn.IsChecked = key == "general";
        NavGroupsBtn.IsChecked = key == "groups";
        NavAppsBtn.IsChecked = key == "apps";
        NavDockBtn.IsChecked = key == "dock";
        NavDesktopBtn.IsChecked = key == "desktop";

        GeneralPanel.Visibility = key == "general" ? Visibility.Visible : Visibility.Collapsed;
        GroupsPanel.Visibility = key == "groups" ? Visibility.Visible : Visibility.Collapsed;
        AppsPanel.Visibility = key == "apps" ? Visibility.Visible : Visibility.Collapsed;
        DockPanel.Visibility = key == "dock" ? Visibility.Visible : Visibility.Collapsed;
        DesktopPanel.Visibility = key == "desktop" ? Visibility.Visible : Visibility.Collapsed;

        (SectionTitleText.Text, SectionDescText.Text) = key switch
        {
            "groups" => ("一级分类", "管理主界面左侧分类名称、图标、排序与是否同步到桌面"),
            "apps" => ("应用归类", "搜索并单独或批量指定已安装应用所属分类"),
            "dock" => ("底部应用栏", "设置悬浮应用栏外观行为，并从已有应用中快速增删排序"),
            "desktop" => ("桌面分组框", "开关桌面透明分组盒、一键展开/锁定及调节独立不透明度"),
            _ => ("常规与外观", "主题色彩、主界面打开方式、尺寸与系统行为"),
        };

        if (key == "apps") LoadAppsList();
        else if (key == "dock") LoadDockSettings();
        else if (key == "desktop") LoadDesktopSettings();
    }

    // ───────── 分区 1：常规与外观（即时生效保存） ─────────

    private void LoadGeneralSettings()
    {
        var s = _settings.Current;
        SelectThemeButtons(s.ThemeMode);
        SelectOpenModeButtons(s.MainPullAnimation);
        SelectSidebarStyleButtons(s.SidebarStyle);

        StartBox.Text = s.LightStart;
        EndBox.Text = s.LightEnd;
        OpacitySlider.Value = Math.Clamp(s.Opacity, 0.15, 1.0);
        OpacityText.Text = $"{OpacitySlider.Value:P0}";

        MainWidthSlider.Value = Math.Clamp(s.MainWindowWidth, AppSettings.MinMainWidth, AppSettings.MaxMainWidth);
        MainHeightSlider.Value = Math.Clamp(s.MainWindowHeight, AppSettings.MinMainHeight, AppSettings.MaxMainHeight);
        UpdateMainSizeText();

        AutoStartBox.IsChecked = AutoStartService.IsEnabled();
        CloseToTrayBox.IsChecked = s.CloseToTray;
        HotkeyBox.Text = s.Hotkey;
    }

    private void SelectThemeButtons(ThemeMode mode)
    {
        LightBtn.IsChecked = mode == ThemeMode.Light;
        DarkBtn.IsChecked = mode == ThemeMode.Dark;
        AutoBtn.IsChecked = mode == ThemeMode.Auto;
    }

    private void SelectOpenModeButtons(bool pullAnimation)
    {
        PullAnimBtn.IsChecked = pullAnimation;
        InstantAnimBtn.IsChecked = !pullAnimation;
    }

    private void SelectSidebarStyleButtons(SidebarStyle style)
    {
        SidebarClassicBtn.IsChecked = style == SidebarStyle.Classic;
        SidebarCapsuleBtn.IsChecked = style == SidebarStyle.Capsule;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag } || !Enum.TryParse<ThemeMode>(tag, out var mode)) return;
        _settings.Current.ThemeMode = mode;
        _settings.Save();
        SelectThemeButtons(mode);
        ThemeManager.Refresh();
    }

    private void TimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded) return;
        if (!AppSettings.TryParseTime(StartBox.Text.Trim(), out _) || !AppSettings.TryParseTime(EndBox.Text.Trim(), out _)) return;

        _settings.Current.LightStart = StartBox.Text.Trim();
        _settings.Current.LightEnd = EndBox.Text.Trim();
        _settings.Save();
        ThemeManager.Refresh();
    }

    private void OpenMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag }) return;
        var pull = tag == "Pull";
        _settings.Current.MainPullAnimation = pull;
        _settings.Save();
        SelectOpenModeButtons(pull);
    }

    private void SidebarStyle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag } || !Enum.TryParse<SidebarStyle>(tag, out var style)) return;
        _settings.Current.SidebarStyle = style;
        _settings.Save();
        SelectSidebarStyleButtons(style);
        (Application.Current as App)?.ApplyMainWindowSidebarStyle();
    }

    private void Opacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityText == null) return;
        OpacityText.Text = $"{e.NewValue:P0}";
        if (!_loaded) return;

        _settings.Current.Opacity = Math.Round(e.NewValue, 2);
        ThemeManager.SetMainOpacity(_settings.Current.Opacity);
        _settings.Save();
    }

    private void UpdateMainSizeText()
    {
        if (MainSizeText == null || MainWidthSlider == null || MainHeightSlider == null) return;
        MainSizeText.Text = $"{Math.Round(MainWidthSlider.Value):0} × {Math.Round(MainHeightSlider.Value):0}";
    }

    private void MainSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateMainSizeText();
        if (!_loaded) return;

        _settings.Current.MainWindowWidth = Math.Round(MainWidthSlider.Value);
        _settings.Current.MainWindowHeight = Math.Round(MainHeightSlider.Value);
        (Application.Current as App)?.ApplyMainWindowSize(_settings.Current.MainWindowWidth, _settings.Current.MainWindowHeight);
        _settings.Save();
    }

    private void SizePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var parts = tag.Split(',');
        if (parts.Length != 2 || !double.TryParse(parts[0], out var w) || !double.TryParse(parts[1], out var h)) return;

        MainWidthSlider.Value = Math.Clamp(w, AppSettings.MinMainWidth, AppSettings.MaxMainWidth);
        MainHeightSlider.Value = Math.Clamp(h, AppSettings.MinMainHeight, AppSettings.MaxMainHeight);
        UpdateMainSizeText();
        _settings.Current.MainWindowWidth = Math.Round(MainWidthSlider.Value);
        _settings.Current.MainWindowHeight = Math.Round(MainHeightSlider.Value);
        (Application.Current as App)?.ApplyMainWindowSize(_settings.Current.MainWindowWidth, _settings.Current.MainWindowHeight);
        _settings.Save();
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        var want = AutoStartBox.IsChecked == true;
        if (!AutoStartService.SetEnabled(want, out var err))
        {
            AutoStartBox.IsChecked = AutoStartService.IsEnabled();
            MessageDialog.Info(this, "开机自启动", err ?? "无法修改开机自启动设置。");
        }
    }

    private void CloseToTray_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.CloseToTray = CloseToTrayBox.IsChecked == true;
        _settings.Save();
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        string hotkey;
        if (key == Key.Back && Keyboard.Modifiers == ModifierKeys.None)
        {
            hotkey = "Ctrl+Alt+D";
        }
        else
        {
            var parts = new List<string>();
            var mods = Keyboard.Modifiers;
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (parts.Count == 0) return;
            parts.Add(key.ToString());
            hotkey = string.Join("+", parts);
        }

        HotkeyBox.Text = hotkey;
        _settings.Current.Hotkey = hotkey;
        _settings.Save();
        (Application.Current.MainWindow as MainWindow)?.ReRegisterHotkey();
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        var d = new AppSettings();
        var s = _settings.Current;
        s.ThemeMode = d.ThemeMode;
        s.LightStart = d.LightStart;
        s.LightEnd = d.LightEnd;
        s.MainPullAnimation = d.MainPullAnimation;
        s.SidebarStyle = d.SidebarStyle;
        s.Opacity = d.Opacity;
        s.MainWindowWidth = d.MainWindowWidth;
        s.MainWindowHeight = d.MainWindowHeight;
        s.CloseToTray = d.CloseToTray;
        s.Hotkey = d.Hotkey;
        _settings.Save();

        _loaded = false;
        LoadGeneralSettings();
        _loaded = true;

        ThemeManager.SetMainOpacity(s.Opacity);
        ThemeManager.Refresh();
        (Application.Current as App)?.ApplyMainWindowSize(s.MainWindowWidth, s.MainWindowHeight);
        (Application.Current as App)?.ApplyMainWindowSidebarStyle();
        (Application.Current.MainWindow as MainWindow)?.ReRegisterHotkey();
    }

    private void OpenGuide_Click(object sender, RoutedEventArgs e)
        => (Application.Current.MainWindow as MainWindow)?.OpenGuide();

    // ───────── 分区 2：一级分类管理 ─────────

    private void LoadGroupsList()
    {
        _groups.Clear();
        foreach (var cfg in GroupContent.GetOrderedGroups(_store.Data))
        {
            _groups.Add(new GroupEditVM(cfg));
        }

        if (GroupsList.SelectedIndex < 0 && _groups.Count > 0) GroupsList.SelectedIndex = 0;
    }

    private void GroupsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = GroupsList.SelectedItem as GroupEditVM;
        GroupEditorPanel.IsEnabled = selected != null;
        if (selected == null) return;

        _syncingEditor = true;
        GroupTitleBox.Text = selected.Title;
        GroupDesktopCheck.IsChecked = selected.ShowOnDesktop;
        SelectedIconLabel.Text = $"当前：{IconCatalog.GetLabel(selected.IconKey)}";
        GroupHintText.Text = selected.Model.IsFilesGroup
            ? "内置文件抽屉支持文件夹树浏览与递归导入，不可删除，但可改名、换图标或调整排序。"
            : "可自由改名、更换图标、排序或控制是否在桌面分组框中显示。删除分类不会删除磁盘文件。";
        _syncingEditor = false;
    }

    private void GroupTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingEditor || GroupsList.SelectedItem is not GroupEditVM vm) return;
        var text = GroupTitleBox.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;

        vm.Title = text;
        _groupsDirty = true;
    }

    private void GroupDesktopCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_syncingEditor || GroupsList.SelectedItem is not GroupEditVM vm) return;
        vm.ShowOnDesktop = GroupDesktopCheck.IsChecked == true;
        _groupsDirty = true;
        SaveAndNotifyGroups();
    }

    private void PickIcon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string iconKey }) return;
        if (GroupsList.SelectedItem is not GroupEditVM vm) return;

        vm.IconKey = iconKey;
        SelectedIconLabel.Text = $"当前：{IconCatalog.GetLabel(iconKey)}";
        _groupsDirty = true;
        SaveAndNotifyGroups();
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var title = TextPromptWindow.Prompt(this, "新增一级分类", "例如：设计、开发、影音、学习", "新分类");
        if (string.IsNullOrWhiteSpace(title)) return;

        var cfg = new GroupConfig
        {
            Key = GroupContent.CreateGroupKey(),
            Title = title.Trim(),
            IconKey = "layers",
            IsFilesGroup = false,
            ShowOnDesktop = true,
            Order = _groups.Count,
        };

        _store.Data.Groups.Add(cfg);
        var vm = new GroupEditVM(cfg);
        _groups.Add(vm);
        GroupsList.SelectedItem = vm;
        SaveAndNotifyGroups();
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GroupEditVM vm }) return;
        var idx = _groups.IndexOf(vm);
        if (idx <= 0) return;

        _groups.Move(idx, idx - 1);
        ReindexOrdersAndSave();
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GroupEditVM vm }) return;
        var idx = _groups.IndexOf(vm);
        if (idx < 0 || idx >= _groups.Count - 1) return;

        _groups.Move(idx, idx + 1);
        ReindexOrdersAndSave();
    }

    private void ReindexOrdersAndSave()
    {
        for (var i = 0; i < _groups.Count; i++) _groups[i].Model.Order = i;
        SaveAndNotifyGroups();
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GroupEditVM vm } || !vm.CanDelete) return;

        var ok = MessageDialog.Confirm(this, "删除一级分类",
            $"确定删除「{vm.Title}」？\n\n不会删除磁盘上的任何文件，已归入此分类的应用会恢复到自动/未归类。",
            "删除", "取消", danger: true);
        if (!ok) return;

        foreach (var item in _store.Data.Items.Where(i => string.Equals(i.Group, vm.Key, StringComparison.OrdinalIgnoreCase)))
        {
            item.Group = "files";
        }

        foreach (var kv in _store.Data.AppGroups
                     .Where(kv => string.Equals(kv.Value, vm.Key, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            _store.Data.AppGroups.Remove(kv.Key);
        }

        _store.Data.Groups.Remove(vm.Model);
        _groups.Remove(vm);
        if (GroupsList.SelectedIndex < 0 && _groups.Count > 0) GroupsList.SelectedIndex = 0;
        ReindexOrdersAndSave();
    }

    // ───────── 分区 3：应用归类 ─────────

    private List<GroupChoice> BuildGroupChoices()
    {
        var list = new List<GroupChoice> { new() { Key = "", Title = "跟随自动/不归类" } };
        foreach (var grp in _groups)
        {
            list.Add(new GroupChoice { Key = grp.Key, Title = grp.Title });
        }
        return list;
    }

    private void LoadAppsList()
    {
        var choices = BuildGroupChoices();
        BatchGroupCombo.ItemsSource = choices;
        BatchGroupCombo.SelectedIndex = choices.Count > 1 ? 1 : 0;

        _allApps.Clear();
        foreach (var app in InstalledAppsService.GetAll())
        {
            _allApps.Add(new AppAssignVM(app, _store, choices, () =>
            {
                _groupsDirty = true;
                _store.Save();
            }));
        }

        ApplyAppFilter();
    }

    private void ApplyAppFilter()
    {
        var term = AppSearchBox.Text.Trim();
        AppSearchPlaceholder.Visibility = term.Length > 0 ? Visibility.Collapsed : Visibility.Visible;

        var filtered = term.Length == 0
            ? _allApps
            : _allApps.Where(a => a.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();

        AppsList.ItemsSource = filtered;
        AppsSummaryText.Text = $"共 {filtered.Count} 个应用";
    }

    private void AppSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyAppFilter();

    private void SelectAllApps_Click(object sender, RoutedEventArgs e)
    {
        if (AppsList.ItemsSource is not IEnumerable<AppAssignVM> list) return;
        foreach (var item in list) item.IsChecked = true;
    }

    private void UnselectAllApps_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allApps) item.IsChecked = false;
    }

    private void BatchAssign_Click(object sender, RoutedEventArgs e)
    {
        var selected = _allApps.Where(a => a.IsChecked).ToList();
        if (selected.Count == 0)
        {
            MessageDialog.Info(this, "提示", "请先勾选要批量归类的应用。");
            return;
        }

        var targetKey = BatchGroupCombo.SelectedValue as string ?? "";
        foreach (var app in selected)
        {
            if (string.IsNullOrEmpty(targetKey)) _store.Data.AppGroups.Remove(app.App.LaunchPath);
            else _store.Data.AppGroups[app.App.LaunchPath] = targetKey;

            app.IsChecked = false;
            app.NotifyGroupChanged();
        }

        SaveAndNotifyGroups();
    }

    // ───────── 分区 4：底部应用栏管理 ─────────

    private void LoadDockSettings()
    {
        DockEnabledCheck.IsChecked = _settings.Current.ShowBottomDock;
        DockBorderCheck.IsChecked = _settings.Current.BottomDockShowBorder;
        DockLockedCheck.IsChecked = _settings.Current.BottomDockLocked;
        DockTopmostCheck.IsChecked = _settings.Current.BottomDockTopmost;

        _dockItems.Clear();
        foreach (var item in _store.Data.DockItems)
        {
            _dockItems.Add(new DockEditVM(item));
        }

        DockEmptyHint.Visibility = _dockItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        BuildDockCandidates();
        ApplyDockPickerFilter();
    }

    private void BuildDockCandidates()
    {
        _dockCandidates.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var addedSet = _store.Data.DockItems
            .Select(i => i.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var item in _store.Data.Items.Where(i => i.Kind is ItemKind.App or ItemKind.File))
        {
            if (!seen.Add(item.Path)) continue;
            var captured = item;
            _dockCandidates.Add(new DockCandidateVM
            {
                Name = captured.DisplayName,
                KeyPath = captured.Path,
                SourceLabel = captured.Kind == ItemKind.App ? "收纳库 · 软件" : "收纳库 · 文件",
                IsAdded = addedSet.Contains(captured.Path),
                Build = () => new DockItem
                {
                    Kind = captured.Kind,
                    Path = captured.Path,
                    DisplayName = captured.DisplayName,
                    Ext = captured.Ext,
                    LaunchTarget = captured.LaunchTarget,
                    IconSource = captured.IconSource,
                },
            });
        }

        foreach (var app in InstalledAppsService.GetAll())
        {
            if (!seen.Add(app.LaunchPath)) continue;
            var captured = app;
            _dockCandidates.Add(new DockCandidateVM
            {
                Name = captured.Name,
                KeyPath = captured.LaunchPath,
                SourceLabel = "菜单应用",
                IsAdded = addedSet.Contains(captured.LaunchPath),
                Build = () => Launcher.BuildDockItemFromApp(captured),
            });
        }
    }

    private void ApplyDockPickerFilter()
    {
        var term = DockPickerSearchBox.Text.Trim();
        DockPickerPlaceholder.Visibility = term.Length > 0 ? Visibility.Collapsed : Visibility.Visible;

        var filtered = term.Length == 0
            ? _dockCandidates
            : _dockCandidates.Where(c => c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();

        DockPickerList.ItemsSource = filtered;
    }

    private void SyncDockCandidateStates()
    {
        var addedSet = _store.Data.DockItems
            .Select(i => i.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in _dockCandidates)
        {
            candidate.IsAdded = addedSet.Contains(candidate.KeyPath);
        }
    }

    private void DockPickerSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyDockPickerFilter();

    private void DockPickerAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DockCandidateVM candidate } || candidate.IsAdded) return;
        if (_store.Data.DockItems.Any(i => string.Equals(i.Path, candidate.KeyPath, StringComparison.OrdinalIgnoreCase))) return;

        var item = candidate.Build();
        _store.Data.DockItems.Add(item);
        _dockItems.Add(new DockEditVM(item));
        SaveAndRefreshDock();
    }

    private void DockSetting_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        _settings.Current.ShowBottomDock = DockEnabledCheck.IsChecked == true;
        _settings.Current.BottomDockShowBorder = DockBorderCheck.IsChecked == true;
        _settings.Current.BottomDockLocked = DockLockedCheck.IsChecked == true;
        _settings.Current.BottomDockTopmost = DockTopmostCheck.IsChecked == true;
        _settings.Save();
        (Application.Current as App)?.SyncBottomDock();
    }

    private void ResetDockPos_Click(object sender, RoutedEventArgs e)
        => (Application.Current as App)?.ResetBottomDockPosition();

    private void AddDockFile_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.OpenFileDialog
        {
            Title = "选择要加入底部应用栏的程序或文件",
            Multiselect = true,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var changed = false;
        foreach (var path in dialog.FileNames)
        {
            if (_store.Data.DockItems.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            var item = Launcher.BuildDockItemFromPath(path);
            if (item == null) continue;
            _store.Data.DockItems.Add(item);
            _dockItems.Add(new DockEditVM(item));
            changed = true;
        }

        if (!changed) return;
        SaveAndRefreshDock();
    }

    private void DockMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DockEditVM vm }) return;
        var idx = _dockItems.IndexOf(vm);
        if (idx <= 0) return;

        _dockItems.Move(idx, idx - 1);
        SyncDockItemsOrder();
    }

    private void DockMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DockEditVM vm }) return;
        var idx = _dockItems.IndexOf(vm);
        if (idx < 0 || idx >= _dockItems.Count - 1) return;

        _dockItems.Move(idx, idx + 1);
        SyncDockItemsOrder();
    }

    private void DockRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DockEditVM vm }) return;
        _dockItems.Remove(vm);
        _store.Data.DockItems.Remove(vm.Model);
        SaveAndRefreshDock();
    }

    private void SyncDockItemsOrder()
    {
        _store.Data.DockItems.Clear();
        foreach (var vm in _dockItems) _store.Data.DockItems.Add(vm.Model);
        SaveAndRefreshDock();
    }

    private void SaveAndRefreshDock()
    {
        DockEmptyHint.Visibility = _dockItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SyncDockCandidateStates();
        _store.Save();
        (Application.Current as App)?.RefreshBottomDock();
    }

    // ───────── 分区 5：桌面分组框 ─────────

    private void LoadDesktopSettings()
    {
        DesktopEnabledToggle.IsChecked = _settings.Current.ShowDesktopGroups;
        DesktopOpacitySlider.Value = Math.Clamp(_settings.Current.DesktopGroupOpacity, 0.15, 1.0);
        DesktopOpacityText.Text = $"{DesktopOpacitySlider.Value:P0}";
    }

    private void DesktopEnabledToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.ShowDesktopGroups = DesktopEnabledToggle.IsChecked == true;
        _settings.Save();
        (Application.Current as App)?.SyncDesktopGroups();
    }

    private void DesktopOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DesktopOpacityText == null) return;
        DesktopOpacityText.Text = $"{e.NewValue:P0}";
        if (!_loaded) return;

        _settings.Current.DesktopGroupOpacity = Math.Round(e.NewValue, 2);
        ThemeManager.SetDesktopGroupOpacity(_settings.Current.DesktopGroupOpacity);
        _settings.Save();
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e) => (Application.Current as App)?.SetAllDesktopGroupsCollapsed(false);

    private void CollapseAll_Click(object sender, RoutedEventArgs e) => (Application.Current as App)?.SetAllDesktopGroupsCollapsed(true);

    private void LockAll_Click(object sender, RoutedEventArgs e) => (Application.Current as App)?.SetAllDesktopGroupsLocked(true);

    private void UnlockAll_Click(object sender, RoutedEventArgs e) => (Application.Current as App)?.SetAllDesktopGroupsLocked(false);

    private void ResetLayouts_Click(object sender, RoutedEventArgs e) => (Application.Current as App)?.ResetDesktopGroupLayouts();

    // ───────── 窗口与保存 ─────────

    private void SaveAndNotifyGroups()
    {
        for (var i = 0; i < _groups.Count; i++) _groups[i].Model.Order = i;
        _store.Save();
        _groupsDirty = false;
        (Application.Current as App)?.NotifyGroupsChanged();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* 忽略 */ }
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        if (_groupsDirty) SaveAndNotifyGroups();
        base.OnClosed(e);
    }
}

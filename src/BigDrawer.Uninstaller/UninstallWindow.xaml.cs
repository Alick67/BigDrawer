using System.Diagnostics;
using System.IO;
using System.Windows;

namespace BigDrawer.Uninstaller;

public partial class UninstallWindow : Window
{
    private readonly string _root;
    private readonly string _desktop;
    private bool _busy;

    public UninstallWindow()
    {
        InitializeComponent();

        _root = (Environment.GetEnvironmentVariable("BIGDRAWER_UNINSTALL_ROOT") ?? AppContext.BaseDirectory)
            .TrimEnd('\\');

        var desktop = Environment.GetEnvironmentVariable("BIGDRAWER_DESKTOP_OVERRIDE");
        _desktop = string.IsNullOrWhiteSpace(desktop)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            : desktop!;

        PathText.Text = "程序目录：" + _root;

        if (!File.Exists(Path.Combine(_root, "dist", "BigDrawer.exe")))
        {
            PathText.Text += "\n\n这里看起来不是大抽屉的安装目录，已停止。";
            UninstallButton.IsEnabled = false;
        }

        if (Environment.GetCommandLineArgs().Contains("/quiet"))
        {
            Loaded += async (_, _) =>
            {
                BackupBox.IsChecked = false;
                await RunUninstallAsync();
            };
        }
    }

    private async Task RunUninstallAsync()
    {
        if (_busy) return;
        _busy = true;

        var dist = Path.Combine(_root, "dist");
        if (!File.Exists(Path.Combine(dist, "BigDrawer.exe")))
        {
            MessageBox.Show(this, "没有找到 dist\\BigDrawer.exe，已停止。", "卸载大抽屉",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            _busy = false;
            return;
        }

        try
        {
            if (BackupBox.IsChecked == true)
            {
                var data = Path.Combine(dist, "data");
                if (Directory.Exists(data))
                {
                    var backup = Path.Combine(_desktop, "大抽屉数据备份");
                    CopyDirectory(data, backup);
                    SetStatus("数据已备份到：" + backup);
                    await Task.Delay(400);
                }
            }

            SetStatus("正在关闭大抽屉…");
            foreach (var process in Process.GetProcessesByName("BigDrawer"))
            {
                try { process.Kill(); } catch { /* 已退出 */ }
            }
            await Task.Delay(700);

            SetStatus("正在删除桌面快捷方式…");
            try
            {
                var link = Path.Combine(_desktop, "大抽屉.lnk");
                if (File.Exists(link)) File.Delete(link);
            }
            catch
            {
                // 快捷方式删不掉不影响主流程
            }

            SetStatus("正在删除程序文件…");
            ScheduleDelete(_root);

            SetStatus("卸载完成，窗口即将关闭。");
            await Task.Delay(900);

            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "卸载失败：" + ex.Message, "卸载大抽屉",
                MessageBoxButton.OK, MessageBoxImage.Error);
            _busy = false;
        }
    }

    /// <summary>自己就在要删的目录里，交给延迟的 cmd 处理。</summary>
    private static void ScheduleDelete(string root)
    {
        var psi = new ProcessStartInfo("cmd.exe")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = $"/c ping 127.0.0.1 -n 3 >nul & rd /s /q \"{root}\"",
        };

        Process.Start(psi);
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = Visibility.Visible;
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e) => await RunUninstallAsync();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}

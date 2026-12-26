using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
#if !UNINSTALLER
using System.IO.Compression;
#endif

namespace DieYeInstaller
{
    static class NativeDpi
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        public static void Enable()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
                {
                    return;
                }
            }
            catch
            {
            }

            try
            {
                SetProcessDPIAware();
            }
            catch
            {
            }
        }
    }

    static class ShellHelper
    {
        public static void KillRunningApp()
        {
            Process[] procs = Process.GetProcessesByName("BigDrawer");
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    if (!procs[i].HasExited)
                    {
                        procs[i].Kill();
                        procs[i].WaitForExit(2000);
                    }
                }
                catch
                {
                }
                finally
                {
                    procs[i].Dispose();
                }
            }
        }

        public static void RemoveAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key != null)
                    {
                        key.DeleteValue("BigDrawer", false);
                    }
                }
            }
            catch
            {
            }
        }

#if !UNINSTALLER
        public static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                return;
            }

            object shell = Activator.CreateInstance(shellType);
            object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            Type linkType = link.GetType();
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { targetPath });
            linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { workingDir });
            linkType.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { description });
            linkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { targetPath + ",0" });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);

            if (Marshal.IsComObject(link))
            {
                Marshal.ReleaseComObject(link);
            }
            if (Marshal.IsComObject(shell))
            {
                Marshal.ReleaseComObject(shell);
            }
        }

        public static int ComputeDirectorySizeKb(string dir)
        {
            long total = 0;
            try
            {
                string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        total += new FileInfo(files[i]).Length;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return (int)Math.Max(1, (total + 1023) / 1024);
        }
#endif
    }

    static class IconHelper
    {
        public static Icon ExtractSelfIcon()
        {
            try
            {
                Icon ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ico != null)
                {
                    return ico;
                }
            }
            catch
            {
            }
            return SystemIcons.Application;
        }

        public static Bitmap RenderLogoBitmap(int size)
        {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                using (Icon ico = new Icon(ExtractSelfIcon(), new Size(size, size)))
                {
                    g.DrawIcon(ico, new Rectangle(0, 0, size, size));
                }
            }
            return bmp;
        }
    }

#if UNINSTALLER
    sealed class UninstallForm : Form
    {
        private readonly string _installDir;
        private readonly CheckBox _removeAutoStartBox;
        private readonly Label _statusLabel;
        private readonly Button _uninstallBtn;
        private readonly Button _cancelBtn;

        public UninstallForm()
        {
            _installDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Text = "卸载 叠页";
            ClientSize = new Size(440, 230);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            Icon = IconHelper.ExtractSelfIcon();

            Panel header = new Panel();
            header.BackColor = Color.FromArgb(247, 249, 252);
            header.SetBounds(0, 0, 440, 74);

            PictureBox logo = new PictureBox();
            logo.SetBounds(22, 17, 40, 40);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.Image = IconHelper.RenderLogoBitmap(64);
            header.Controls.Add(logo);

            Label title = new Label();
            title.Text = "卸载 叠页";
            title.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 27, 32);
            title.SetBounds(74, 16, 340, 26);
            header.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "将移除程序文件与快捷方式，个人分类数据默认保留在 %AppData%。";
            sub.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            sub.ForeColor = Color.FromArgb(95, 106, 124);
            sub.SetBounds(74, 43, 350, 20);
            header.Controls.Add(sub);

            Controls.Add(header);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(228, 233, 241);
            divider.SetBounds(0, 74, 440, 1);
            Controls.Add(divider);

            Label dirLabel = new Label();
            dirLabel.Text = "安装目录：" + _installDir;
            dirLabel.ForeColor = Color.FromArgb(55, 65, 81);
            dirLabel.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            dirLabel.SetBounds(24, 92, 392, 22);
            dirLabel.AutoEllipsis = true;
            Controls.Add(dirLabel);

            _removeAutoStartBox = new CheckBox();
            _removeAutoStartBox.Text = "同时清除开机自启动项";
            _removeAutoStartBox.Checked = true;
            _removeAutoStartBox.ForeColor = Color.FromArgb(31, 41, 55);
            _removeAutoStartBox.SetBounds(24, 122, 360, 24);
            Controls.Add(_removeAutoStartBox);

            _statusLabel = new Label();
            _statusLabel.Text = "";
            _statusLabel.ForeColor = Color.FromArgb(100, 116, 139);
            _statusLabel.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            _statusLabel.SetBounds(24, 152, 392, 20);
            Controls.Add(_statusLabel);

            _uninstallBtn = new Button();
            _uninstallBtn.Text = "卸载";
            _uninstallBtn.SetBounds(232, 178, 90, 34);
            _uninstallBtn.FlatStyle = FlatStyle.Flat;
            _uninstallBtn.FlatAppearance.BorderSize = 0;
            _uninstallBtn.BackColor = Color.FromArgb(220, 38, 38);
            _uninstallBtn.ForeColor = Color.White;
            _uninstallBtn.Cursor = Cursors.Hand;
            _uninstallBtn.Click += OnUninstallClick;
            Controls.Add(_uninstallBtn);

            _cancelBtn = new Button();
            _cancelBtn.Text = "取消";
            _cancelBtn.SetBounds(330, 178, 86, 34);
            _cancelBtn.FlatStyle = FlatStyle.Flat;
            _cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            _cancelBtn.BackColor = Color.White;
            _cancelBtn.ForeColor = Color.FromArgb(55, 65, 81);
            _cancelBtn.Cursor = Cursors.Hand;
            _cancelBtn.Click += OnCancelClick;
            Controls.Add(_cancelBtn);
        }

        private void OnCancelClick(object sender, EventArgs e)
        {
            Close();
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            _uninstallBtn.Enabled = false;
            _cancelBtn.Enabled = false;

            try
            {
                _statusLabel.Text = "正在关闭运行中的叠页…";
                Application.DoEvents();
                ShellHelper.KillRunningApp();

                if (_removeAutoStartBox.Checked)
                {
                    ShellHelper.RemoveAutoStart();
                }

                try
                {
                    string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    string desktopLink = Path.Combine(desktop, "叠页.lnk");
                    if (File.Exists(desktopLink))
                    {
                        File.Delete(desktopLink);
                    }
                }
                catch
                {
                }

                try
                {
                    string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "叠页");
                    if (Directory.Exists(startMenu))
                    {
                        Directory.Delete(startMenu, true);
                    }
                }
                catch
                {
                }

                try
                {
                    Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BigDrawer", false);
                }
                catch
                {
                }

                string exeCheck = Path.Combine(_installDir, "BigDrawer.exe");
                if (File.Exists(exeCheck))
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    psi.Arguments = "/c ping 127.0.0.1 -n 3 >nul & rd /s /q \"" + _installDir + "\"";
                    Process.Start(psi);
                }

                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "卸载失败：" + ex.Message, "卸载 叠页", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _uninstallBtn.Enabled = true;
                _cancelBtn.Enabled = true;
            }
        }
    }
#else
    sealed class SetupForm : Form
    {
#if !SELF_CONTAINED
        private const string DotNetDownloadUrl = "https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0";
        private const string DotNetDirectExeUrl = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe";
#endif

        private readonly TextBox _pathBox;
        private readonly Button _browseBtn;
        private readonly CheckBox _desktopBox;
        private readonly CheckBox _startMenuBox;
        private readonly CheckBox _autoStartBox;
        private readonly CheckBox _launchBox;
        private readonly ProgressBar _progressBar;
        private readonly Label _statusLabel;
        private readonly Button _installBtn;
        private readonly Button _cancelBtn;
        private bool _installing;

        public SetupForm()
        {
#if SELF_CONTAINED
            Text = "叠页 1.0.0 安装向导（离线完整版）";
#else
            Text = "叠页 1.0.0 安装向导（轻量版）";
#endif
            ClientSize = new Size(520, 418);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Regular);
            Icon = IconHelper.ExtractSelfIcon();

            // 顶部品牌头
            Panel header = new Panel();
            header.BackColor = Color.FromArgb(247, 249, 252);
            header.SetBounds(0, 0, 520, 86);

            PictureBox logo = new PictureBox();
            logo.SetBounds(26, 19, 48, 48);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.Image = IconHelper.RenderLogoBitmap(64);
            header.Controls.Add(logo);

            Label title = new Label();
#if SELF_CONTAINED
            title.Text = "叠页 1.0.0 安装向导（离线完整版）";
#else
            title.Text = "叠页 1.0.0 安装向导（轻量版）";
#endif
            title.Font = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(20, 22, 26);
            title.SetBounds(88, 20, 412, 28);
            header.Controls.Add(title);

            Label subtitle = new Label();
            subtitle.Text = "轻量级桌面美化与应用收纳工具";
            subtitle.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            subtitle.ForeColor = Color.FromArgb(95, 106, 124);
            subtitle.SetBounds(88, 50, 380, 20);
            header.Controls.Add(subtitle);

            Controls.Add(header);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(226, 232, 240);
            divider.SetBounds(0, 86, 520, 1);
            Controls.Add(divider);

            // 运行环境提示条
            Panel rtBanner = new Panel();
#if SELF_CONTAINED
            rtBanner.SetBounds(26, 102, 468, 34);
            rtBanner.BackColor = Color.FromArgb(236, 253, 245);
            rtBanner.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (Pen p = new Pen(Color.FromArgb(167, 243, 208), 1f))
                {
                    pe.Graphics.DrawRectangle(p, 0, 0, rtBanner.Width - 1, rtBanner.Height - 1);
                }
            };
            Label rtOk = new Label();
            rtOk.Text = "✓ 已内置 .NET 8 桌面运行环境，断网也可安装即用";
            rtOk.ForeColor = Color.FromArgb(6, 95, 70);
            rtOk.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
            rtOk.SetBounds(12, 8, 444, 18);
            rtBanner.Controls.Add(rtOk);
            int y = 148;
#else
            bool hasDotNet8 = DetectDotNet8DesktopRuntime();
            rtBanner.SetBounds(26, 102, 468, hasDotNet8 ? 34 : 52);
            rtBanner.BackColor = hasDotNet8
                ? Color.FromArgb(236, 253, 245)
                : Color.FromArgb(239, 246, 255);
            rtBanner.Paint += delegate(object s, PaintEventArgs pe)
            {
                Color border = hasDotNet8
                    ? Color.FromArgb(167, 243, 208)
                    : Color.FromArgb(191, 219, 254);
                using (Pen p = new Pen(border, 1f))
                {
                    pe.Graphics.DrawRectangle(p, 0, 0, rtBanner.Width - 1, rtBanner.Height - 1);
                }
            };

            if (hasDotNet8)
            {
                Label rtOk = new Label();
                rtOk.Text = "✓ 已检测到 .NET 8 桌面运行环境，可直接安装运行";
                rtOk.ForeColor = Color.FromArgb(6, 95, 70);
                rtOk.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
                rtOk.SetBounds(12, 8, 444, 18);
                rtBanner.Controls.Add(rtOk);
            }
            else
            {
                Label rtInfo = new Label();
                rtInfo.Text = "ℹ 未检测到 .NET 8 运行环境，点击「立即安装」将自动下载并安装（需联网）";
                rtInfo.ForeColor = Color.FromArgb(30, 64, 175);
                rtInfo.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
                rtInfo.SetBounds(12, 8, 444, 18);
                rtBanner.Controls.Add(rtInfo);

                LinkLabel rtLink = new LinkLabel();
                rtLink.Text = "或手动前往微软官网下载 .NET 8 Desktop Runtime (x64)";
                rtLink.LinkColor = Color.FromArgb(37, 99, 235);
                rtLink.Font = new Font("Microsoft YaHei UI", 8.35f, FontStyle.Regular);
                rtLink.SetBounds(12, 28, 390, 18);
                rtLink.LinkClicked += delegate
                {
                    try { Process.Start(DotNetDownloadUrl); } catch { }
                };
                rtBanner.Controls.Add(rtLink);
            }
            int y = hasDotNet8 ? 148 : 166;
#endif
            Controls.Add(rtBanner);

            // 安装目录
            Label pathTitle = new Label();
            pathTitle.Text = "安装位置（无需管理员权限）：";
            pathTitle.ForeColor = Color.FromArgb(51, 65, 85);
            pathTitle.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            pathTitle.SetBounds(26, y, 360, 20);
            Controls.Add(pathTitle);

            y += 24;
            _pathBox = new TextBox();
            _pathBox.Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "叠页");
            _pathBox.SetBounds(26, y, 378, 28);
            Controls.Add(_pathBox);

            _browseBtn = new Button();
            _browseBtn.Text = "浏览…";
            _browseBtn.SetBounds(412, y - 1, 82, 29);
            _browseBtn.FlatStyle = FlatStyle.Flat;
            _browseBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            _browseBtn.BackColor = Color.FromArgb(248, 250, 252);
            _browseBtn.ForeColor = Color.FromArgb(51, 65, 85);
            _browseBtn.Cursor = Cursors.Hand;
            _browseBtn.Click += OnBrowseClick;
            Controls.Add(_browseBtn);

            y += 38;
            _desktopBox = new CheckBox();
            _desktopBox.Text = "创建桌面快捷方式";
            _desktopBox.Checked = true;
            _desktopBox.SetBounds(26, y, 220, 22);
            Controls.Add(_desktopBox);

            _startMenuBox = new CheckBox();
            _startMenuBox.Text = "创建开始菜单快捷方式";
            _startMenuBox.Checked = true;
            _startMenuBox.SetBounds(264, y, 220, 22);
            Controls.Add(_startMenuBox);

            y += 26;
            _autoStartBox = new CheckBox();
            _autoStartBox.Text = "开机自动启动（随系统静默启动到托盘与底部栏）";
            _autoStartBox.Checked = false;
            _autoStartBox.SetBounds(26, y, 450, 22);
            Controls.Add(_autoStartBox);

            y += 26;
            _launchBox = new CheckBox();
            _launchBox.Text = "安装完成后立即启动「叠页」";
            _launchBox.Checked = true;
            _launchBox.SetBounds(26, y, 360, 22);
            Controls.Add(_launchBox);

            // 底部进度条与操作按钮
            _progressBar = new ProgressBar();
            _progressBar.SetBounds(26, 320, 468, 12);
            _progressBar.Visible = false;
            Controls.Add(_progressBar);

            _statusLabel = new Label();
#if SELF_CONTAINED
            _statusLabel.Text = "免环境完整版，安装后无需联网即可运行，数据安全保存在 %AppData%";
#else
            _statusLabel.Text = "安装包体积精简，缺少运行库时自动补齐，数据保存在 %AppData%";
#endif
            _statusLabel.ForeColor = Color.FromArgb(100, 116, 139);
            _statusLabel.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            _statusLabel.SetBounds(26, 338, 468, 18);
            Controls.Add(_statusLabel);

            Panel footLine = new Panel();
            footLine.BackColor = Color.FromArgb(226, 232, 240);
            footLine.SetBounds(0, 362, 520, 1);
            Controls.Add(footLine);

            _installBtn = new Button();
            _installBtn.Text = "立即安装";
            _installBtn.SetBounds(298, 374, 102, 32);
            _installBtn.FlatStyle = FlatStyle.Flat;
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.BackColor = Color.FromArgb(24, 27, 32);
            _installBtn.ForeColor = Color.White;
            _installBtn.Font = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Bold);
            _installBtn.Cursor = Cursors.Hand;
            _installBtn.Click += OnInstallClick;
            Controls.Add(_installBtn);

            _cancelBtn = new Button();
            _cancelBtn.Text = "取消";
            _cancelBtn.SetBounds(410, 374, 84, 32);
            _cancelBtn.FlatStyle = FlatStyle.Flat;
            _cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            _cancelBtn.BackColor = Color.White;
            _cancelBtn.ForeColor = Color.FromArgb(51, 65, 85);
            _cancelBtn.Cursor = Cursors.Hand;
            _cancelBtn.Click += delegate { Close(); };
            Controls.Add(_cancelBtn);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

#if !SELF_CONTAINED
        private static bool DetectDotNet8DesktopRuntime()
        {
            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string sharedDir = Path.Combine(pf, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                if (Directory.Exists(sharedDir))
                {
                    string[] dirs = Directory.GetDirectories(sharedDir, "8.*");
                    if (dirs.Length > 0)
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App", false))
                {
                    if (key != null)
                    {
                        string[] names = key.GetValueNames();
                        for (int i = 0; i < names.Length; i++)
                        {
                            if (names[i].StartsWith("8.", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private void DownloadAndInstallDotNet8()
        {
            string tempInstaller = Path.Combine(Path.GetTempPath(), "windowsdesktop-runtime-8-win-x64.exe");
            try
            {
                // .NET Framework 4.x 需显式启用 TLS 1.2
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

                ReportProgress(4, "正在连接微软官方服务器获取 .NET 8 运行环境…");
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(DotNetDirectExeUrl);
                req.AllowAutoRedirect = true;
                req.UserAgent = "DieYe-Setup/1.0";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream input = resp.GetResponseStream())
                using (FileStream output = new FileStream(tempInstaller, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long totalBytes = resp.ContentLength;
                    byte[] buffer = new byte[65536];
                    long readTotal = 0;
                    int read;
                    int lastPercent = -1;

                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        readTotal += read;

                        if (totalBytes > 0)
                        {
                            int pct = 5 + (int)(readTotal * 45L / totalBytes);
                            if (pct != lastPercent)
                            {
                                lastPercent = pct;
                                double readMb = readTotal / 1048576.0;
                                double totalMb = totalBytes / 1048576.0;
                                ReportProgress(pct, string.Format("正在下载 .NET 8 运行环境（{0:F1} / {1:F1} MB）…", readMb, totalMb));
                            }
                        }
                        else
                        {
                            ReportProgress(25, string.Format("正在下载 .NET 8 运行环境（已下载 {0:F1} MB）…", readTotal / 1048576.0));
                        }
                    }
                }

                ReportProgress(55, "正在静默安装 .NET 8 运行环境，请在系统弹窗中点击「是」…");
                ProcessStartInfo psi = new ProcessStartInfo(tempInstaller);
                psi.Arguments = "/install /quiet /norestart";
                psi.UseShellExecute = true;
                psi.Verb = "runas";

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        throw new InvalidOperationException("无法启动 .NET 8 运行库安装程序。");
                    }
                    proc.WaitForExit();
                    int code = proc.ExitCode;
                    // 0=成功, 3010=成功待重启, 1638=已安装更高版本
                    if (code != 0 && code != 3010 && code != 1638)
                    {
                        throw new InvalidOperationException(".NET 8 运行环境安装失败（退出码 " + code + "）。");
                    }
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempInstaller))
                    {
                        File.Delete(tempInstaller);
                    }
                }
                catch
                {
                }
            }
        }
#endif

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择「叠页」的安装文件夹";
                dlg.SelectedPath = _pathBox.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string picked = dlg.SelectedPath;
                    if (!picked.EndsWith("叠页", StringComparison.OrdinalIgnoreCase))
                    {
                        picked = Path.Combine(picked, "叠页");
                    }
                    _pathBox.Text = picked;
                }
            }
        }

        private void SetControlsEnabled(bool enabled)
        {
            _installBtn.Enabled = enabled;
            _browseBtn.Enabled = enabled;
            _pathBox.Enabled = enabled;
            _desktopBox.Enabled = enabled;
            _startMenuBox.Enabled = enabled;
            _autoStartBox.Enabled = enabled;
            _launchBox.Enabled = enabled;
            _cancelBtn.Enabled = enabled;
        }

        private void ReportProgress(int percent, string message)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }
            BeginInvoke((MethodInvoker)delegate
            {
                if (IsDisposed)
                {
                    return;
                }
                _progressBar.Visible = true;
                _progressBar.Value = Math.Max(0, Math.Min(100, percent));
                _statusLabel.Text = message;
            });
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            string targetDir = _pathBox.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show(this, "请先选择安装位置。", "叠页 安装向导", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool createDesktop = _desktopBox.Checked;
            bool createStartMenu = _startMenuBox.Checked;
            bool enableAutoStart = _autoStartBox.Checked;
            bool launchAfter = _launchBox.Checked;

            _installing = true;
            SetControlsEnabled(false);

            Thread worker = new Thread(delegate()
            {
                try
                {
#if !SELF_CONTAINED
                    if (!DetectDotNet8DesktopRuntime())
                    {
                        DownloadAndInstallDotNet8();
                    }
#endif
                    ReportProgress(65, "正在检查并关闭旧版本进程…");
                    ShellHelper.KillRunningApp();

                    ReportProgress(75, "正在解压程序文件…");
                    ExtractPayload(targetDir);

                    string exePath = Path.Combine(targetDir, "BigDrawer.exe");
                    string uninstallPath = Path.Combine(targetDir, "Uninstall.exe");

                    ReportProgress(90, "正在创建快捷方式与卸载信息…");
                    if (createDesktop)
                    {
                        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                        ShellHelper.CreateShortcut(Path.Combine(desktop, "叠页.lnk"), exePath, targetDir, "叠页 · 桌面美化与应用收纳");
                    }

                    if (createStartMenu)
                    {
                        string menuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "叠页");
                        Directory.CreateDirectory(menuDir);
                        ShellHelper.CreateShortcut(Path.Combine(menuDir, "叠页.lnk"), exePath, targetDir, "叠页 · 桌面美化与应用收纳");
                        if (File.Exists(uninstallPath))
                        {
                            ShellHelper.CreateShortcut(Path.Combine(menuDir, "卸载 叠页.lnk"), uninstallPath, targetDir, "卸载 叠页");
                        }
                    }

                    if (enableAutoStart)
                    {
                        using (RegistryKey runKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                        {
                            if (runKey != null)
                            {
                                runKey.SetValue("BigDrawer", "\"" + exePath + "\" --autostart", RegistryValueKind.String);
                            }
                        }
                    }

                    int estKb = ShellHelper.ComputeDirectorySizeKb(targetDir);
                    using (RegistryKey unKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BigDrawer", true))
                    {
                        if (unKey != null)
                        {
                            unKey.SetValue("DisplayName", "叠页", RegistryValueKind.String);
                            unKey.SetValue("DisplayVersion", "1.0.0", RegistryValueKind.String);
                            unKey.SetValue("Publisher", "叠页", RegistryValueKind.String);
                            unKey.SetValue("DisplayIcon", exePath + ",0", RegistryValueKind.String);
                            unKey.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                            unKey.SetValue("UninstallString", "\"" + uninstallPath + "\"", RegistryValueKind.String);
                            unKey.SetValue("EstimatedSize", estKb, RegistryValueKind.DWord);
                            unKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                            unKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        }
                    }

                    ReportProgress(100, "安装完成！");

                    if (launchAfter && File.Exists(exePath))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(exePath);
                        psi.WorkingDirectory = targetDir;
                        Process.Start(psi);
                    }

                    Thread.Sleep(500);
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _installing = false;
                        Close();
                    });
                }
                catch (Exception ex)
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _installing = false;
                        MessageBox.Show(this, "安装失败：" + ex.Message, "叠页 安装向导", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        SetControlsEnabled(true);
                    });
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        public static void ExtractPayload(string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream("payload.zip"))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("安装包内缺少程序载荷 payload.zip。");
                }

                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    for (int i = 0; i < archive.Entries.Count; i++)
                    {
                        ZipArchiveEntry entry = archive.Entries[i];
                        string destPath = Path.Combine(targetDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destPath);
                            continue;
                        }

                        string parent = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        entry.ExtractToFile(destPath, true);
                    }
                }
            }
        }
    }
#endif

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            NativeDpi.Enable();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

#if UNINSTALLER
            Application.Run(new UninstallForm());
            return 0;
#else
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--smoke-test" && i + 1 < args.Length)
                {
                    string tempDir = args[i + 1];
                    SetupForm.ExtractPayload(tempDir);
#if SELF_CONTAINED
                    string[] required = new string[]
                    {
                        "BigDrawer.exe",
                        "Uninstall.exe"
                    };
#else
                    string[] required = new string[]
                    {
                        "BigDrawer.exe",
                        "BigDrawer.dll",
                        "BigDrawer.deps.json",
                        "BigDrawer.runtimeconfig.json",
                        "Uninstall.exe"
                    };
#endif
                    for (int j = 0; j < required.Length; j++)
                    {
                        string p = Path.Combine(tempDir, required[j]);
                        if (!File.Exists(p) || new FileInfo(p).Length == 0)
                        {
                            Console.WriteLine("SMOKE_TEST=FAIL missing " + required[j]);
                            return 1;
                        }
                    }
                    Console.WriteLine("SMOKE_TEST=OK");
                    return 0;
                }

                if (args[i] == "--screenshot" && i + 1 < args.Length)
                {
                    string outPath = args[i + 1];
                    using (SetupForm form = new SetupForm())
                    {
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-4000, -4000);
                        form.ShowInTaskbar = false;
                        form.Show();
                        form.PerformLayout();
                        Application.DoEvents();
                        using (Bitmap bmp = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                            string dir = Path.GetDirectoryName(outPath);
                            if (!string.IsNullOrEmpty(dir))
                            {
                                Directory.CreateDirectory(dir);
                            }
                            bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        form.Close();
                    }
                    return 0;
                }
            }

            Application.Run(new SetupForm());
            return 0;
#endif
        }
    }
}

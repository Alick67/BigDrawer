using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using BigDrawer.Models;
using Microsoft.Win32;

namespace BigDrawer.Services;

public sealed class BackgroundAppEntry
{
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = "";
    public string ExePath { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsSelf { get; init; }
    public ImageSource Icon { get; init; } = null!;
}

/// <summary>
/// 读取 Windows NotifyIconSettings 与当前会话运行进程，生成大抽屉自绘的后台应用列表。
/// 完全不触碰、不注入、不唤出已隐藏的系统任务栏。
/// </summary>
public static class BackgroundAppsService
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint WmClose = 0x0010;
    private const int SwShow = 5;
    private const int SwRestore = 9;

    private static readonly HashSet<string> NoiseProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "MoNotificationUx",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "TextInputHost",
        "ApplicationFrameHost",
        "SystemSettings",
        "WidgetBoard",
        "Widgets",
        "PhoneExperienceHost",
        "backgroundTaskHost",
        "RuntimeBroker",
        "svchost",
        "conhost",
        "dllhost",
        "sihost",
        "ctfmon",
        "taskhostw",
        "smartscreen",
        "msedgewebview2",
        "crashpad_handler",
    };

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static List<BackgroundAppEntry> GetRunningBackgroundApps()
    {
        var (byPath, byName) = LoadNotifyIconIndex();
        var results = new List<BackgroundAppEntry>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var currentProcess = Process.GetCurrentProcess();
        var currentSessionId = currentProcess.SessionId;
        var selfPid = currentProcess.Id;
        var selfPath = Environment.ProcessPath ?? GetProcessExePath(selfPid) ?? "";

        foreach (var proc in Process.GetProcesses())
        {
            using (proc)
            {
                try
                {
                    if (proc.SessionId != currentSessionId) continue;

                    var isSelf = proc.Id == selfPid;
                    if (!isSelf && NoiseProcessNames.Contains(proc.ProcessName)) continue;

                    var exePath = isSelf ? selfPath : GetProcessExePath(proc.Id);
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) continue;

                    if (!isSelf)
                    {
                        var registered = byPath.ContainsKey(exePath) || byName.ContainsKey(proc.ProcessName);
                        if (!registered) continue;
                    }

                    if (!seenPaths.Add(exePath)) continue;

                    string? tooltip = null;
                    if (!isSelf)
                    {
                        if (!byPath.TryGetValue(exePath, out tooltip))
                        {
                            byName.TryGetValue(proc.ProcessName, out tooltip);
                        }
                    }

                    var displayName = isSelf ? "叠页" : ResolveDisplayName(exePath, proc.ProcessName, tooltip);
                    var icon = IconService.Get(exePath, ItemKind.App, "exe");

                    results.Add(new BackgroundAppEntry
                    {
                        ProcessId = proc.Id,
                        ProcessName = proc.ProcessName,
                        ExePath = exePath,
                        DisplayName = displayName,
                        IsSelf = isSelf,
                        Icon = icon,
                    });
                }
                catch
                {
                    // 跳过无法查询的受保护进程
                }
            }
        }

        return results
            .OrderBy(a => a.IsSelf ? 1 : 0)
            .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static void ActivateApp(BackgroundAppEntry app)
    {
        if (app.IsSelf)
        {
            (Application.Current.MainWindow as MainWindow)?.ShowFromTray();
            return;
        }

        var pids = GetMatchingPids(app.ProcessName);
        var best = FindBestWindowForPids(pids);

        if (best != IntPtr.Zero)
        {
            ShowWindow(best, IsIconic(best) ? SwRestore : SwShow);
            SetForegroundWindow(best);
            return;
        }

        // 所有窗口都隐藏在托盘时，再次拉起单实例 exe 通常可唤醒主窗口
        if (File.Exists(app.ExePath))
        {
            try
            {
                Process.Start(new ProcessStartInfo(app.ExePath) { UseShellExecute = true });
            }
            catch
            {
                // 忽略启动失败
            }
        }
    }

    public static void RevealLocation(BackgroundAppEntry app)
    {
        if (string.IsNullOrWhiteSpace(app.ExePath) || !File.Exists(app.ExePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{app.ExePath}\"") { UseShellExecute = true });
        }
        catch
        {
            // 忽略
        }
    }

    public static void CloseApp(BackgroundAppEntry app, bool force)
    {
        if (app.IsSelf)
        {
            (Application.Current as App)?.ExitApplication();
            return;
        }

        var closedAny = false;
        var pids = new HashSet<uint>();

        foreach (var proc in Process.GetProcessesByName(app.ProcessName))
        {
            using (proc)
            {
                pids.Add((uint)proc.Id);
                try
                {
                    if (force)
                    {
                        proc.Kill(entireProcessTree: false);
                        closedAny = true;
                    }
                    else if (proc.MainWindowHandle != IntPtr.Zero && proc.CloseMainWindow())
                    {
                        closedAny = true;
                    }
                }
                catch
                {
                    // 权限不足或进程已退出
                }
            }
        }

        if (!force && !closedAny && pids.Count > 0)
        {
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out var pid);
                if (pids.Contains(pid))
                {
                    PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                }
                return true;
            }, IntPtr.Zero);
        }
    }

    private static (Dictionary<string, string?> ByPath, Dictionary<string, string?> ByName) LoadNotifyIconIndex()
    {
        var byPath = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root == null) return (byPath, byName);

            foreach (var subName in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(subName);
                if (sub == null) continue;

                var rawPath = sub.GetValue("ExecutablePath") as string;
                if (string.IsNullOrWhiteSpace(rawPath)) continue;

                var expanded = InstalledAppsService.ExpandKnownFolderPath(rawPath) ?? rawPath;
                var tooltip = CleanTooltip(sub.GetValue("InitialTooltip") as string);

                if (!byPath.TryGetValue(expanded, out var oldPathTip) || string.IsNullOrWhiteSpace(oldPathTip))
                {
                    byPath[expanded] = tooltip;
                }

                var fileName = Path.GetFileNameWithoutExtension(expanded);
                if (!string.IsNullOrWhiteSpace(fileName)
                    && (!byName.TryGetValue(fileName, out var oldNameTip) || string.IsNullOrWhiteSpace(oldNameTip)))
                {
                    byName[fileName] = tooltip;
                }
            }
        }
        catch
        {
            // 注册表读取失败时返回空索引
        }

        return (byPath, byName);
    }

    private static string? CleanTooltip(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var firstLine = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstLine)) return null;
        return firstLine.Length > 48 ? firstLine[..48] : firstLine;
    }

    private static string ResolveDisplayName(string exePath, string processName, string? tooltip)
    {
        if (!string.IsNullOrWhiteSpace(tooltip)) return tooltip;

        try
        {
            var desc = FileVersionInfo.GetVersionInfo(exePath).FileDescription?.Trim();
            if (!string.IsNullOrWhiteSpace(desc)) return desc;
        }
        catch
        {
            // 忽略版本信息读取失败
        }

        var friendly = TypeCatalog.DisplayNameForFile(exePath);
        return string.IsNullOrWhiteSpace(friendly) ? processName : friendly;
    }

    private static string? GetProcessExePath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static HashSet<uint> GetMatchingPids(string processName)
    {
        var set = new HashSet<uint>();
        try
        {
            foreach (var proc in Process.GetProcessesByName(processName))
            {
                using (proc) set.Add((uint)proc.Id);
            }
        }
        catch
        {
            // 忽略
        }
        return set;
    }

    private static IntPtr FindBestWindowForPids(HashSet<uint> pids)
    {
        if (pids.Count == 0) return IntPtr.Zero;

        IntPtr visibleTitled = IntPtr.Zero;
        IntPtr anyTitled = IntPtr.Zero;

        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (!pids.Contains(pid)) return true;

            var titleLen = GetWindowTextLength(hwnd);
            if (titleLen <= 0) return true;

            if (IsWindowVisible(hwnd))
            {
                visibleTitled = hwnd;
                return false;
            }

            if (anyTitled == IntPtr.Zero) anyTitled = hwnd;
            return true;
        }, IntPtr.Zero);

        return visibleTitled != IntPtr.Zero ? visibleTitled : anyTitled;
    }
}

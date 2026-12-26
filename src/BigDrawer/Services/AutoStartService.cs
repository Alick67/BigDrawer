using Microsoft.Win32;

namespace BigDrawer.Services;

/// <summary>
/// 当前用户级开机自启动管理（写入 HKCU\Software\Microsoft\Windows\CurrentVersion\Run，无需管理员权限）。
/// </summary>
public static class AutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BigDrawer";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null)
            {
                error = "无法打开当前用户的启动项注册表。";
                return false;
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    error = "无法定位当前程序路径。";
                    return false;
                }

                key.SetValue(ValueName, BuildCommand(exePath), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = "修改开机自启动失败：" + ex.Message;
            return false;
        }
    }

    /// <summary>若已开启开机自启动但程序目录发生移动/重装，启动时静默修正为当前路径。</summary>
    public static void SyncPathIfEnabled()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return;

            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            var current = key?.GetValue(ValueName) as string;
            if (string.IsNullOrWhiteSpace(current)) return;

            var expected = BuildCommand(exePath);
            if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
            {
                key!.SetValue(ValueName, expected, RegistryValueKind.String);
            }
        }
        catch
        {
            // 启动时静默容错，不阻断主程序
        }
    }

    private static string BuildCommand(string exePath) => $"\"{exePath}\" --autostart";
}

using System.IO;
using System.Runtime.InteropServices;

namespace BigDrawer.Services;

/// <summary>
/// 统一的 .lnk 快捷方式目标解析器，替换各服务里重复的 WScript.Shell 调用。
/// </summary>
public static class ShortcutResolver
{
    private static readonly Type? ShellType = Type.GetTypeFromProgID("WScript.Shell");

    public static string? ResolveTarget(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || ShellType == null) return null;

        object? shell = null;
        object? shortcut = null;

        try
        {
            shell = Activator.CreateInstance(ShellType);
            if (shell == null) return null;

            dynamic dShell = shell;
            shortcut = dShell.CreateShortcut(lnkPath);
            if (shortcut == null) return null;

            dynamic dShortcut = shortcut;
            string? target = dShortcut.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut))
            {
                try { Marshal.ReleaseComObject(shortcut); } catch { /* 忽略 */ }
            }

            if (shell != null && Marshal.IsComObject(shell))
            {
                try { Marshal.ReleaseComObject(shell); } catch { /* 忽略 */ }
            }
        }
    }

    /// <summary>读取 .lnk 显式指定的自定义 .ico 文件路径（如无则返回 null）。</summary>
    public static string? ResolveIconFile(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || ShellType == null) return null;

        object? shell = null;
        object? shortcut = null;

        try
        {
            shell = Activator.CreateInstance(ShellType);
            if (shell == null) return null;

            dynamic dShell = shell;
            shortcut = dShell.CreateShortcut(lnkPath);
            if (shortcut == null) return null;

            dynamic dShortcut = shortcut;
            string? location = dShortcut.IconLocation;
            if (string.IsNullOrWhiteSpace(location)) return null;

            var comma = location.LastIndexOf(',');
            var rawPath = (comma >= 0 ? location[..comma] : location).Trim().Trim('"');
            rawPath = Environment.ExpandEnvironmentVariables(rawPath);

            if (rawPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && File.Exists(rawPath))
            {
                return rawPath;
            }

            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut))
            {
                try { Marshal.ReleaseComObject(shortcut); } catch { /* 忽略 */ }
            }

            if (shell != null && Marshal.IsComObject(shell))
            {
                try { Marshal.ReleaseComObject(shell); } catch { /* 忽略 */ }
            }
        }
    }
}

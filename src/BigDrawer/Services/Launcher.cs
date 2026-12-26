using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using BigDrawer.Models;

namespace BigDrawer.Services;

/// <summary>一律交给系统默认程序打开，符合「只做入口」的产品定位。</summary>
public static class Launcher
{
    private const uint InputKeyboard = 1;
    private const ushort VkLWin = 0x5B;
    private const uint KeyEventFKeyUp = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    /// <summary>轻量化呼出 Windows 原生「开始菜单」（模拟按下/释放左 Win 键）。</summary>
    public static void OpenStartMenu()
    {
        try
        {
            var inputs = new INPUT[2];
            inputs[0] = new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = VkLWin } },
            };
            inputs[1] = new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = VkLWin, dwFlags = KeyEventFKeyUp } },
            };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>将拖入或选择的本地路径转换为底部应用栏条目。</summary>
    public static DockItem? BuildDockItemFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        if (Directory.Exists(path))
        {
            var dir = new DirectoryInfo(path);
            return new DockItem
            {
                Kind = ItemKind.Folder,
                Path = dir.FullName,
                DisplayName = dir.Name,
                Ext = "",
            };
        }

        if (!File.Exists(path)) return null;

        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var isExe = ext == "exe";
        string? launchTarget = isExe ? path : null;

        if (ext == "lnk")
        {
            var resolved = ShortcutResolver.ResolveTarget(path);
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                launchTarget = resolved;
            }
        }

        return new DockItem
        {
            Kind = isExe || ext == "lnk" ? ItemKind.App : ItemKind.File,
            Path = path,
            DisplayName = TypeCatalog.DisplayNameForFile(path),
            Ext = ext,
            LaunchTarget = launchTarget,
            IconSource = path,
        };
    }

    /// <summary>将已安装应用转换为底部应用栏条目。</summary>
    public static DockItem BuildDockItemFromApp(InstalledApp app) => new()
    {
        Kind = ItemKind.App,
        Path = app.LaunchPath,
        DisplayName = app.Name,
        Ext = app.ExePath != null ? "exe" : "",
        LaunchTarget = app.ExePath,
        IconSource = app.IconPath,
    };
    public static bool Open(Item item)
    {
        try
        {
            var target = item.LaunchPath;

            if (item.Kind == ItemKind.Url)
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return true;
            }

            if (string.IsNullOrWhiteSpace(target)) return false;

            // UWP / 应用列表里的 shell 标识
            if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
                return true;
            }

            // 游戏平台协议：steam://、com.epicgames.launcher:// 等
            if (target.Contains("://", StringComparison.Ordinal))
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return true;
            }

            if (!File.Exists(target) && !Directory.Exists(target))
            {
                return false;
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void RevealInExplorer(Item item)
    {
        try
        {
            var target = item.LaunchPath;
            if (string.IsNullOrWhiteSpace(target)) return;

            if (item.Kind == ItemKind.Url)
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return;
            }

            if (File.Exists(target))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
            }
            else if (Directory.Exists(target))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
            }
        }
        catch
        {
            // 打开资源管理器失败时不打扰用户。
        }
    }

    /// <summary>调用系统「打开方式」对话框（Shift+F10 的「打开方式」等价物）。</summary>
    public static void OpenWith(Item item)
    {
        try
        {
            if (item.Kind != ItemKind.File) return;
            if (!File.Exists(item.Path)) return;

            var psi = new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL \"{item.Path}\"")
            {
                UseShellExecute = true,
            };
            Process.Start(psi);
        }
        catch
        {
            // 忽略。
        }
    }
}

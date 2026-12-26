using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace BigDrawer.Services;

/// <summary>
/// 调用 Windows 原生 Shell IContextMenu，弹出与桌面图标完全一致的系统右键菜单，
/// 并支持在底部追加「从底部应用栏移除」自定义项。
/// </summary>
public static class ShellContextMenu
{
    private const uint SfgAoNone = 0;
    private const uint CmfNormal = 0x00000000;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;
    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint IdCmdFirst = 1;
    private const uint IdCmdLast = 0x7000;
    private const uint RemoveCmdId = 0x7001;
    private const int SwShowNormal = 1;

    private static readonly Guid IidIShellFolder = new("000214E6-0000-0000-C000-000000000046");
    private static readonly Guid IidIContextMenu = new("000214E4-0000-0000-C000-000000000046");

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    private interface IShellFolder
    {
        void ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName,
            ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        void EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        void CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        void GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgfInOut);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl,
            ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214E4-0000-0000-C000-000000000046")]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct CMINVOKECOMMANDINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    /// <summary>
    /// 弹出指定路径的 Windows 原生右键菜单。成功处理返回 true；协议/虚拟路径无法解析时返回 false。
    /// </summary>
    public static bool ShowForPath(Window owner, string path, Point screenPoint, Action? onRemoveFromDock = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        var hwnd = new WindowInteropHelper(owner).Handle;
        if (hwnd == IntPtr.Zero) return false;

        IntPtr fullPidl = IntPtr.Zero;
        IntPtr folderPtr = IntPtr.Zero;
        IntPtr cmPtr = IntPtr.Zero;
        IntPtr hMenu = IntPtr.Zero;
        IShellFolder? folder = null;
        IContextMenu? contextMenu = null;

        try
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out fullPidl, SfgAoNone, out _) != 0 || fullPidl == IntPtr.Zero)
            {
                return false;
            }

            var folderIid = IidIShellFolder;
            if (SHBindToParent(fullPidl, ref folderIid, out folderPtr, out var childPidl) != 0 || folderPtr == IntPtr.Zero)
            {
                return false;
            }

            folder = (IShellFolder)Marshal.GetObjectForIUnknown(folderPtr);

            var cmIid = IidIContextMenu;
            if (folder.GetUIObjectOf(hwnd, 1, new[] { childPidl }, ref cmIid, IntPtr.Zero, out cmPtr) != 0 || cmPtr == IntPtr.Zero)
            {
                return false;
            }

            contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown(cmPtr);
            hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return false;

            var qcm = contextMenu.QueryContextMenu(hMenu, 0, IdCmdFirst, IdCmdLast, CmfNormal);
            if (qcm < 0) return false;

            if (onRemoveFromDock != null)
            {
                AppendMenu(hMenu, MfSeparator, UIntPtr.Zero, null);
                AppendMenu(hMenu, MfString, new UIntPtr(RemoveCmdId), "从底部应用栏移除");
            }

            var selected = TrackPopupMenuEx(
                hMenu,
                TpmReturnCmd | TpmRightButton,
                (int)Math.Round(screenPoint.X),
                (int)Math.Round(screenPoint.Y),
                hwnd,
                IntPtr.Zero);

            if (selected == RemoveCmdId)
            {
                onRemoveFromDock?.Invoke();
                return true;
            }

            if (selected >= IdCmdFirst && selected <= IdCmdLast)
            {
                var info = new CMINVOKECOMMANDINFO
                {
                    cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFO>(),
                    hwnd = hwnd,
                    lpVerb = new IntPtr(selected - IdCmdFirst),
                    nShow = SwShowNormal,
                };
                contextMenu.InvokeCommand(ref info);
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (hMenu != IntPtr.Zero) DestroyMenu(hMenu);
            if (contextMenu != null) Marshal.ReleaseComObject(contextMenu);
            if (cmPtr != IntPtr.Zero) Marshal.Release(cmPtr);
            if (folder != null) Marshal.ReleaseComObject(folder);
            if (folderPtr != IntPtr.Zero) Marshal.Release(folderPtr);
            if (fullPidl != IntPtr.Zero) ILFree(fullPidl);
        }
    }
}

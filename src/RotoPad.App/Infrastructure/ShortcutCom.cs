using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 直接使用 Shell Link COM（IShellLinkW / IPersistFile）读取目标、IconLocation 和 PIDL 图标。
/// 不依赖 WScript.Shell，兼容未注册 Windows Script Host 的受限环境。
/// </summary>
internal static class ShortcutCom
{
    private const string ShellLinkClsid = "00021401-0000-0000-C000-000000000046";
    private const uint CLSCTX_INPROC_SERVER = 1;

    internal sealed record LinkData(string? TargetPath, string? IconLocation);

    internal static LinkData? Read(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            if (CoCreateInstance(new Guid(ShellLinkClsid), IntPtr.Zero, CLSCTX_INPROC_SERVER,
                    typeof(IShellLinkW).GUID, out IShellLinkW? link) != 0 || link is null)
            {
                return null;
            }

            try
            {
                var persist = (IPersistFile)link;
                if (persist.Load(lnkPath, 0) != 0) return null;

                var path = new StringBuilder(1024);
                link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
                var icon = new StringBuilder(1024);
                link.GetIconLocation(icon, icon.Capacity, out int iconIndex);
                string iconLocation = icon.Length > 0 || iconIndex != 0
                    ? icon + "," + iconIndex
                    : string.Empty;
                return new LinkData(path.ToString(), iconLocation);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
        catch
        {
            return null;
        }
    }

    internal static ImageSource? LoadShellItemIcon(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
        IntPtr hBitmap = IntPtr.Zero;
        IShellItemImageFactory? factory = null;
        IShellLinkW? link = null;
        IntPtr pidl = IntPtr.Zero;
        try
        {
            if (CoCreateInstance(new Guid(ShellLinkClsid), IntPtr.Zero, CLSCTX_INPROC_SERVER,
                    typeof(IShellLinkW).GUID, out link) != 0 || link is null)
            {
                return null;
            }

            var persist = (IPersistFile)link;
            if (persist.Load(lnkPath, 0) != 0) return null;
            if (link.GetIDList(out pidl) != 0 || pidl == IntPtr.Zero) return null;

            Guid iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromIDList(pidl, ref iid, out factory) != 0 || factory is null) return null;
            if (factory.GetImage(new SIZE { cx = 32, cy = 32 }, 0x4 /* SIIGBF_ICONONLY */, out hBitmap) != 0
                || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            if (factory is not null) { try { Marshal.ReleaseComObject(factory); } catch { /* 忽略 */ } }
            if (link is not null) { try { Marshal.ReleaseComObject(link); } catch { /* 忽略 */ } }
        }
    }

    /// <summary>测试与工具辅助：直接通过 Shell Link COM 创建 .lnk（不经过 WScript.Shell）。</summary>
    internal static bool TryCreateShortcut(string lnkPath, string targetPath, string? iconLocation = null)
    {
        IntPtr pidl = IntPtr.Zero;
        IShellLinkW? link = null;
        try
        {
            if (CoCreateInstance(new Guid(ShellLinkClsid), IntPtr.Zero, CLSCTX_INPROC_SERVER,
                    typeof(IShellLinkW).GUID, out link) != 0 || link is null)
            {
                return false;
            }

            if (targetPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                || targetPath.StartsWith("::", StringComparison.Ordinal))
            {
                if (SHParseDisplayName(targetPath, IntPtr.Zero, out pidl, 0, out _) == 0
                    && pidl != IntPtr.Zero
                    && link.SetIDList(pidl) == 0)
                {
                    // PIDL 已设置
                }
                else
                {
                    return false;
                }
            }
            else if (link.SetPath(targetPath) != 0)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(iconLocation))
            {
                string raw = iconLocation.Trim();
                int comma = raw.LastIndexOf(',');
                string iconPath = raw;
                int iconIndex = 0;
                if (comma >= 0 && int.TryParse(raw[(comma + 1)..].Trim(), out int parsed))
                {
                    iconPath = raw[..comma].Trim();
                    iconIndex = parsed;
                }

                if (link.SetIconLocation(iconPath, iconIndex) != 0) return false;
            }

            return ((IPersistFile)link).Save(lnkPath, true) == 0 && File.Exists(lnkPath);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            if (link is not null) { try { Marshal.ReleaseComObject(link); } catch { /* 忽略 */ } }
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellLinkW? ppv);

    [DllImport("shell32.dll")]
    private static extern int SHCreateItemFromIDList(
        IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        [PreserveSig] int GetIDList(out IntPtr ppidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out short pwHotkey);
        [PreserveSig] int SetHotkey(short wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        [PreserveSig] int Resolve(IntPtr hwnd, uint fFlags);
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        [PreserveSig] int Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName,
            [MarshalAs(UnmanagedType.Bool)] bool fRemember);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 最后一级快捷方式图标回退：当 .lnk 没有 TargetPath、也没有有效 IconLocation 时
/// （典型是 UWP / shell:AppsFolder 等 Shell 命名空间快捷方式），从 Shell Link 的目标 PIDL
/// 取 Shell 项图标，避免直接对 .lnk 调 SHGetFileInfo 带出快捷方式小箭头。
/// 任何 COM / GDI 失败都返回 null，由调用方回退到普通 .lnk Shell 图标。
/// </summary>
public static class ShortcutShellIcon
{
    public static ImageSource? Load(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
        object? shellLinkObject = null;
        object? factoryObject = null;
        IntPtr pidl = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            var shellLinkType = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"));
            if (shellLinkType is null) return null;
            shellLinkObject = Activator.CreateInstance(shellLinkType);
            if (shellLinkObject is not IShellLinkW shellLink) return null;

            if (shellLinkObject is not IPersistFile persist) return null;
            if (persist.Load(lnkPath, 0) != 0) return null;
            if (shellLink.GetIDList(out pidl) != 0 || pidl == IntPtr.Zero) return null;

            Guid iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromIDList(pidl, ref iid, out object? factory) != 0 || factory is null) return null;
            factoryObject = factory;
            if (factory is not IShellItemImageFactory imageFactory) return null;
            if (imageFactory.GetImage(new SIZE { cx = 32, cy = 32 }, 0x4 /* SIIGBF_ICONONLY */, out hBitmap) != 0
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
            if (factoryObject is not null)
            {
                try { Marshal.ReleaseComObject(factoryObject); } catch { /* 忽略 */ }
            }
            if (shellLinkObject is not null)
            {
                try { Marshal.ReleaseComObject(shellLinkObject); } catch { /* 忽略 */ }
            }
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHCreateItemFromIDList(
        IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath(IntPtr pszFile, int cch, IntPtr pfd, uint fFlags);
        [PreserveSig] int GetIDList(out IntPtr ppidl);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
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

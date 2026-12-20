using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FoldDesktop.Core;

/// <summary>Shell 图标提取（SHGetFileInfoW），按路径缓存 BitmapSource。</summary>
public static class IconCache
{
    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_LARGEICON = 0x0;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    // 仅由 UI 线程操作字典。相同路径共享一次后台读取，旧结果不能写入已改用其他图标的控件。
    private static readonly Dictionary<string, Task<BitmapSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Slots = new(3);
    private static readonly SemaphoreSlim RepairSlots = new(1);

    // Shell 首次读取慢或源失效时仍有固定大小的图标，动画开始时不会从零尺寸跳出来。
    private static readonly Lazy<BitmapSource> Placeholder = new(() =>
    {
        var icon = Imaging.CreateBitmapSourceFromHIcon(System.Drawing.SystemIcons.Application.Handle,
            Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        icon.Freeze();
        return icon;
    });

    public static Task<BitmapSource?> GetAsync(string path)
    {
        if (!Cache.TryGetValue(path, out var pending))
            Cache[path] = pending = LoadAsync(path);
        return pending;
    }

    public static async void Set(Image image, string? path)
    {
        if (path == null) { image.Tag = null; image.Source = null; return; }
        var pending = GetAsync(path);
        if (ReferenceEquals(image.Tag, pending)) return;
        image.Tag = pending;
        if (!pending.IsCompleted) image.Source = Placeholder.Value;
        var icon = await pending;
        if (ReferenceEquals(image.Tag, pending)) image.Source = icon ?? Placeholder.Value;
    }

    public static async Task<BitmapSource?> LoadAsync(string path)
    {
        try
        {
            // 失效的桌面引用可能需要枚举已安装程序，不能占住正常图标的全部并发槽。
            await Slots.WaitAsync().ConfigureAwait(false);
            try
            {
                var result = await Task.Run(() =>
                    !File.Exists(path) && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                        ? (Repair: true, Icon: null) : (Repair: false, Icon: Load(path)))
                    .ConfigureAwait(false);
                if (!result.Repair) return result.Icon;
            }
            finally { Slots.Release(); }

            await RepairSlots.WaitAsync().ConfigureAwait(false);
            try { return await Task.Run(() => Load(ShortcutResolver.Resolve(path))).ConfigureAwait(false); }
            finally { RepairSlots.Release(); }
        }
        catch { return null; }
    }

    private static BitmapSource? Load(string path)
    {
        var info = new SHFILEINFO();
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;
        if (!File.Exists(path))
            flags |= SHGFI_USEFILEATTRIBUTES; // 文件不在盘上：按扩展名取图标

        SHGetFileInfoW(path, FILE_ATTRIBUTE_NORMAL, ref info,
            (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (info.hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }

    public static void Clear() => Cache.Clear();
}

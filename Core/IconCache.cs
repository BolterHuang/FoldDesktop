using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FoldDesktop.Core;

/// <summary>优先提取快捷方式指定的图标，其他项目由 Shell 提供图标。</summary>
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHDefExtractIconW(string file, int index, uint flags,
        out IntPtr large, IntPtr small, uint size);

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

    public static Task<BitmapSource?> GetAsync(StackMember member)
    {
        var path = member.OpenPath;
        if (!Cache.TryGetValue(path, out var pending))
            Cache[path] = pending = LoadAsync(path, path == member.Path ? member.OriginalPath : null);
        return pending;
    }

    public static async void Set(Image image, StackMember? member)
    {
        if (member == null) { image.Tag = null; image.Source = null; return; }
        var pending = GetAsync(member);
        if (ReferenceEquals(image.Tag, pending)) return;
        image.Tag = pending;
        if (!pending.IsCompleted) image.Source = Placeholder.Value;
        var icon = await pending;
        if (ReferenceEquals(image.Tag, pending)) image.Source = icon ?? Placeholder.Value;
    }

    public static async Task<BitmapSource?> LoadAsync(string path, string? originalPath = null)
    {
        try
        {
            // 失效的桌面引用可能需要枚举已安装程序，不能占住正常图标的全部并发槽。
            await Slots.WaitAsync().ConfigureAwait(false);
            try
            {
                var result = await Task.Run(() =>
                    !File.Exists(path) && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                        ? (Repair: true, Icon: null) : (Repair: false, Icon: Load(path, originalPath)))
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

    private static BitmapSource? Load(string path, string? originalPath = null)
    {
        // Shell 对移入 store 的 .url 和部分 .lnk 会成功返回通用图标，不能只判断 hIcon 是否为空。
        try
        {
            if (ShortcutIcon(path, originalPath) is { } icon) return icon;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or COMException) { /* 损坏或不可访问的图标仍交给 Shell。 */ }

        var info = new SHFILEINFO();
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;
        if (!File.Exists(path))
            flags |= SHGFI_USEFILEATTRIBUTES; // 文件不在盘上：按扩展名取图标

        SHGetFileInfoW(path, FILE_ATTRIBUTE_NORMAL, ref info,
            (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        return FromHandle(info.hIcon);
    }

    private static BitmapSource? ShortcutIcon(string path, string? originalPath)
    {
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(path) && ShortcutResolver.ReadLink(path, readIcon: true) is { } link)
        {
            string file = link.IconLocation;
            int index = 0;
            int comma = file.LastIndexOf(',');
            if (comma >= 0 && int.TryParse(file.AsSpan(comma + 1), out index))
                file = file[..comma];
            return Extract(file, index, originalPath ?? path) ?? Extract(link.Target, 0, path);
        }
        if (!path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return null;
        var (iconFile, iconIndex) = ReadInternetShortcut(path);
        return Extract(iconFile, iconIndex, originalPath ?? path);
    }

    private static (string File, int Index) ReadInternetShortcut(string path)
    {
        // Steam 会在 [InternetShortcut] 之前写入其它节，且 IconIndex 可能排在 IconFile 前面。
        using var stream = File.OpenRead(path);
        if (stream.Length > 64 * 1024) return ("", 0);
        string text;
        try
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true),
                detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            text = reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            stream.Position = 0;
            using var reader = new StreamReader(stream, CodePagesEncodingProvider.Instance.GetEncoding(0)!);
            text = reader.ReadToEnd();
        }
        bool inSection = false;
        string iconFile = "";
        int iconIndex = 0;
        using var lines = new StringReader(text);
        while (lines.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
                inSection = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
            if (!inSection) continue;
            int equals = line.IndexOf('=');
            if (equals < 1) continue;
            string key = line[..equals].Trim();
            if (key.Equals("IconFile", StringComparison.OrdinalIgnoreCase)) iconFile = line[(equals + 1)..];
            if (key.Equals("IconIndex", StringComparison.OrdinalIgnoreCase)) int.TryParse(line.AsSpan(equals + 1), out iconIndex);
        }
        return (iconFile, iconIndex);
    }

    private static BitmapSource? Extract(string file, int index, string shortcut)
    {
        file = Environment.ExpandEnvironmentVariables(file.Trim().Trim('"'));
        if (file.Length == 0) return null;
        file = Path.GetFullPath(file, Path.GetDirectoryName(Path.GetFullPath(shortcut))!);
        if (file.StartsWith(@"\\")) return null;
        if (Path.GetExtension(file).ToLowerInvariant() is not (".exe" or ".ico" or ".dll" or ".icl") ||
            !File.Exists(file)) return null;
        // 48 DIP 的展开图标在 200% 缩放时需要 96 像素。仅提取资源，不启动目标程序。
        SHDefExtractIconW(file, index, 0, out var handle, IntPtr.Zero, 96);
        return FromHandle(handle);
    }

    private static BitmapSource? FromHandle(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public static void Clear() => Cache.Clear();
}

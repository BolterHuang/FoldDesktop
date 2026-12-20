using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FoldDesktop.Core;

/// <summary>将每个成员的图标、名称和运动曲线一次提交给桌面合成器。</summary>
internal sealed class MotionCompositor : IDisposable
{
    private const string Library = "FoldMotion.dll";
    private const int Samples = 21;
    private const int SampleSize = 5; // Native/FoldMotion.cpp 的 Sample
    private const int Side = 48;
    private const int BytesPerIcon = Side * Side * 4;

    [DllImport(Library)] private static extern int CreateMemberMotion(IntPtr hwnd, out IntPtr layer);
    [DllImport(Library)] private static extern int SetMotionIcon(IntPtr layer, int index, byte[] pixels, int side);
    [DllImport(Library)] private static extern int SetMotionLabel(IntPtr layer, int index, byte[] pixels,
        int width, int height, float x, float y, float pixelSize);
    [DllImport(Library)] private static extern int PlayMotion(IntPtr layer, int count,
        float[] tracks, int steps, double seconds);
    [DllImport(Library)] private static extern int ClearMotion(IntPtr layer);
    [DllImport(Library)] private static extern void DestroyMotion(IntPtr layer);

    private IntPtr _layer;
    private byte[] _pixels = new byte[BytesPerIcon];
    private float[] _tracks = [];
    private readonly List<BitmapSource?> _sources = [];
    private readonly List<(BitmapSource? Bitmap, System.Windows.Point Offset)> _labels = [];

    public static MotionCompositor? Create(IntPtr hwnd)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return null;
        try
        {
            return CreateMemberMotion(hwnd, out var layer) >= 0 ? new MotionCompositor { _layer = layer } : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    // 同一张图标只上传一次，滚动、重新关联或异步加载完成后按需替换。
    public bool PrepareMember(int index, MotionMember member)
    {
        if (!PrepareIcon(index, member.Icon)) return false;
        while (_labels.Count <= index) _labels.Add(default);
        var label = member.Label;
        var offset = member.LabelOffset;
        if (_labels[index] == (label, offset)) return true;
        int stride = label.PixelWidth * 4;
        int length = stride * label.PixelHeight;
        if (_pixels.Length < length) _pixels = new byte[length];
        label.CopyPixels(_pixels, stride, 0);
        if (SetMotionLabel(_layer, index, _pixels, label.PixelWidth, label.PixelHeight,
            (float)offset.X, (float)offset.Y, (float)(96 / label.DpiX)) < 0) return false;
        _labels[index] = (label, offset);
        return true;
    }

    private bool PrepareIcon(int index, Image icon)
    {
        if (_layer == IntPtr.Zero || icon.Source is not BitmapSource source) return false;
        while (_sources.Count <= index) _sources.Add(null);
        if (source == _sources[index]) return true;
        BitmapSource bitmap = source;
        if (source.PixelWidth != Side || source.PixelHeight != Side)
            bitmap = new TransformedBitmap(source, new ScaleTransform(
                (double)Side / source.PixelWidth, (double)Side / source.PixelHeight));
        if (bitmap.Format != PixelFormats.Pbgra32)
            bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
        bitmap.CopyPixels(_pixels, Side * 4, 0);
        if (SetMotionIcon(_layer, index, _pixels, Side) < 0) return false;
        _sources[index] = source;
        return true;
    }

    public bool IsCurrent(int slot, MotionMember member) =>
        slot < _labels.Count && _labels[slot] == (member.Label, member.LabelOffset) &&
        member.Icon.Source == _sources[slot] && (member.Icon.Tag is not Task task || task.IsCompleted);

    public bool Play(IReadOnlyList<(MotionMember Member, StackMotion Path, int Index)> flights,
        double dpi, double from, double to, double seconds)
    {
        if (_layer == IntPtr.Zero || flights.Count == 0 || seconds < 0.001) return false;
        int length = Samples * SampleSize * flights.Count;
        if (_tracks.Length < length) _tracks = new float[length];
        for (int i = 0; i < flights.Count; i++)
        {
            var (member, path, index) = flights[i];
            if (!PrepareMember(i, member)) return false;
            for (int j = 0; j < Samples; j++)
            {
                double p = from + (to - from) * j / (Samples - 1);
                var rect = path.At(p);
                int k = (i * Samples + j) * SampleSize;
                _tracks[k] = (float)(rect.Left * dpi);
                _tracks[k + 1] = (float)(rect.Top * dpi);
                _tracks[k + 2] = (float)(rect.Width * dpi / Side);
                _tracks[k + 3] = (float)path.OpacityAt(p, index);
                _tracks[k + 4] = (float)path.RevealAt(p);
            }
        }
        return PlayMotion(_layer, flights.Count, _tracks, Samples, seconds) >= 0;
    }

    public void Clear()
    {
        if (_layer != IntPtr.Zero && ClearMotion(_layer) < 0) Dispose();
    }

    public void Dispose()
    {
        if (_layer == IntPtr.Zero) return;
        DestroyMotion(_layer);
        _layer = IntPtr.Zero;
    }
}

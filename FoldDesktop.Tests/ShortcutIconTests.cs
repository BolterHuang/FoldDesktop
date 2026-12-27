using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;
using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class ShortcutIconTests
{
    [Theory]
    [InlineData("utf8")]
    [InlineData("utf16")]
    [InlineData("ansi")]
    public async Task MovedSteamUrl_UsesRelativeIconFileFromOriginalFolder(string encoding)
    {
        string folder = TestDataRoot.NewCaseDir();
        string shortcut = Path.Combine(folder, "游戏.url");
        var charset = encoding switch
        {
            "utf16" => Encoding.Unicode,
            "ansi" => CodePagesEncodingProvider.Instance.GetEncoding(0)!,
            _ => new UTF8Encoding(false)
        };
        string name = charset.GetString(charset.GetBytes("游戏")) == "游戏" ? "游戏,1.ico" : "Game,1.ico";
        using (var stream = File.Create(Path.Combine(folder, name)))
            System.Drawing.SystemIcons.Warning.Save(stream);
        File.WriteAllText(shortcut, $"[Other]\r\nIconFile=wrong.ico\r\n[InternetShortcut]\r\n" +
            $"IconIndex=0\r\nURL=steam://rungameid/123\r\nIconFile=\"{name}\"\r\n", charset);
        var member = StoreManager.MoveFileIntoStack(folder, new StackModel(), shortcut);
        var icon = await IconCache.LoadAsync(member.Path, member.OriginalPath);
        Assert.NotNull(icon);
        Assert.True(icon.IsFrozen);
        Assert.Equal(96, icon.PixelWidth);
        Assert.Equal(member.Path, ShortcutResolver.StartInfo(member.Path).FileName);
    }

    [Fact]
    public async Task Link_PrefersCustomIconThenFallsBackToExecutable_WithoutChangingLaunchPath()
    {
        string folder = TestDataRoot.NewCaseDir();
        string shortcut = Path.Combine(folder, "启动器.lnk");
        string iconPath = Path.Combine(folder, "custom,icon.ico");
        using (var stream = File.Create(iconPath)) System.Drawing.SystemIcons.Warning.Save(stream);
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic link = ((dynamic)shell).CreateShortcut(shortcut);
        try
        {
            link.TargetPath = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            link.Arguments = "example.txt";
            link.IconLocation = iconPath + ",0";
            link.Save();
        }
        finally
        {
            Marshal.ReleaseComObject(link);
            Marshal.ReleaseComObject(shell);
        }
        var member = StoreManager.MoveFileIntoStack(folder, new StackModel(), shortcut);
        var custom = await IconCache.LoadAsync(member.Path);
        File.Delete(iconPath);
        var target = await IconCache.LoadAsync(member.Path);
        Assert.NotNull(custom);
        Assert.NotNull(target);
        Assert.Equal(96, custom.PixelWidth);
        Assert.Equal(96, target.PixelWidth);
        Assert.NotEqual(Pixels(custom), Pixels(target));
        Assert.Equal(member.Path, ShortcutResolver.StartInfo(member.Path).FileName);
    }

    private static byte[] Pixels(BitmapSource icon)
    {
        int stride = icon.PixelWidth * 4;
        var data = new byte[stride * icon.PixelHeight];
        icon.CopyPixels(data, stride, 0);
        return data;
    }
}

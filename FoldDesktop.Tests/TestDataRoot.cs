using System.Runtime.CompilerServices;
using Xunit;

namespace FoldDesktop.Tests;

/// <summary>整个测试进程把数据目录指到临时位置，绝不碰真实 %LOCALAPPDATA%\FoldDesktop。</summary>
internal static class TestDataRoot
{
    public static readonly string Dir = Path.Combine(
        Path.GetTempPath(), "FoldDesktopTests_" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    public static void Init()
    {
        Directory.CreateDirectory(Dir);
        Environment.SetEnvironmentVariable("FOLDDESKTOP_DATA", Dir);
    }

    public static string NewCaseDir()
    {
        string dir = Path.Combine(Dir, "case_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

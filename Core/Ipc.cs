namespace FoldDesktop.Core;

/// <summary>
/// 单实例 IPC：第二实例用命名事件把请求转给主实例（自己不碰任何配置）。
/// </summary>
public static class Ipc
{
    public const string OpenSettingsEvent = "FoldDesktop.IPC.OpenSettings";
    public const string NewStackEvent = "FoldDesktop.IPC.NewStack";

    public static EventWaitHandle Create(string name) =>
        new EventWaitHandle(false, EventResetMode.AutoReset, name);

    public static void Signal(string name)
    {
        try
        {
            using var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            ev.Set();
        }
        catch
        {
            // 主实例还没起：放弃，不阻塞退出
        }
    }
}

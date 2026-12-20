using System.Runtime.InteropServices;
using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class DesktopLayerTests
{
    // 用隐藏的独立窗口模拟桌面和应用，避免更改用户的真实窗口顺序。
    private sealed class TestWindow : IDisposable
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title,
            uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu,
            IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        public IntPtr Owner => GetWindow(Handle, 4);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
            int width, int height, uint flags);

        public IntPtr Handle { get; } = CreateWindowEx(0, "STATIC", "", 0x80000000,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        public TestWindow() => Assert.NotEqual(IntPtr.Zero, Handle);
        public void PlaceBehind(TestWindow other) =>
            Assert.True(SetWindowPos(Handle, other.Handle, 0, 0, 0, 0, 0x0013));
        public void Dispose() => DestroyWindow(Handle);
    }

    [Fact]
    public void ShowDesktopCarriesStackAndPanelWithoutWaitingForRepair()
    {
        using var upper = new TestWindow();
        using var app = new TestWindow();
        using var host = new TestWindow();
        using var stack = new TestWindow();
        using var panel = new TestWindow();
        app.PlaceBehind(upper);
        stack.PlaceBehind(app);
        panel.PlaceBehind(stack);
        host.PlaceBehind(panel);
        DesktopLayer.EnsureOrder(host.Handle, [stack.Handle, panel.Handle]);

        // 模拟系统只移动桌面宿主。这里不再调用 EnsureOrder，直接检查同一帧的结果。
        host.PlaceBehind(upper);
        Assert.True(NativeMethods.IsBelowInZOrder(host.Handle, app.Handle));
        foreach (var window in new[] { stack, panel })
        {
            Assert.Equal(host.Handle, window.Owner);
            Assert.True(NativeMethods.IsBelowInZOrder(window.Handle, host.Handle));
            Assert.True(NativeMethods.IsBelowInZOrder(upper.Handle, window.Handle));
            Assert.False(NativeMethods.IsTopmost(window.Handle));
            Assert.False(NativeMethods.IsWindowVisible(window.Handle));
        }

        app.PlaceBehind(upper);
        Assert.True(NativeMethods.IsBelowInZOrder(app.Handle, stack.Handle));
        Assert.True(NativeMethods.IsBelowInZOrder(app.Handle, panel.Handle));
    }

    [Fact]
    public void RebindsWhenIconHostIsReplacedEvenIfOrderIsAlreadyCorrect()
    {
        using var oldHost = new TestWindow();
        using var newHost = new TestWindow();
        using var stack = new TestWindow();
        oldHost.PlaceBehind(stack);
        DesktopLayer.EnsureOrder(oldHost.Handle, [stack.Handle]);
        Assert.Equal(oldHost.Handle, stack.Owner);
        newHost.PlaceBehind(stack);
        DesktopLayer.EnsureOrder(newHost.Handle, [IntPtr.Zero, stack.Handle, stack.Handle]);
        Assert.Equal(newHost.Handle, stack.Owner);
        Assert.True(NativeMethods.IsBelowInZOrder(stack.Handle, newHost.Handle));
        Assert.False(NativeMethods.IsTopmost(stack.Handle));
    }

    [Fact]
    public void RepairMovesBothRaisedStackAndBuriedPanelBetweenAppAndDesktop()
    {
        using var stack = new TestWindow();
        using var app = new TestWindow();
        using var host = new TestWindow();
        using var panel = new TestWindow();
        app.PlaceBehind(stack);
        host.PlaceBehind(app);
        panel.PlaceBehind(host);
        Assert.False(NativeMethods.IsTopmost(stack.Handle));
        Assert.True(NativeMethods.IsBelowInZOrder(stack.Handle, app.Handle));
        Assert.True(NativeMethods.IsBelowInZOrder(host.Handle, panel.Handle));

        DesktopLayer.EnsureOrder(host.Handle, [stack.Handle, panel.Handle]);

        foreach (var window in new[] { stack, panel })
        {
            Assert.True(NativeMethods.IsBelowInZOrder(app.Handle, window.Handle));
            Assert.True(NativeMethods.IsBelowInZOrder(window.Handle, host.Handle));
            Assert.False(NativeMethods.IsTopmost(window.Handle));
        }
    }

    [Fact]
    public void RepairClearsTopmostAndDoesNotShuffleHealthyStacks()
    {
        using var app = new TestWindow();
        using var first = new TestWindow();
        using var second = new TestWindow();
        using var host = new TestWindow();
        first.PlaceBehind(app);
        second.PlaceBehind(first);
        host.PlaceBehind(second);
        NativeMethods.SetWindowTopmost(first.Handle, true);
        Assert.True(NativeMethods.IsTopmost(first.Handle));

        DesktopLayer.EnsureOrder(host.Handle, [first.Handle, second.Handle]);
        Assert.False(NativeMethods.IsTopmost(first.Handle));
        Assert.True(NativeMethods.IsBelowInZOrder(app.Handle, first.Handle));
        Assert.True(NativeMethods.IsBelowInZOrder(first.Handle, host.Handle));
        bool secondBelowFirst = NativeMethods.IsBelowInZOrder(first.Handle, second.Handle);
        DesktopLayer.EnsureOrder(host.Handle, [second.Handle, first.Handle]);
        Assert.Equal(secondBelowFirst, NativeMethods.IsBelowInZOrder(first.Handle, second.Handle));
    }
}

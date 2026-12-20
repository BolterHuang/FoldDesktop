using System.Windows;
using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class StackMotionTests
{
    private static readonly Rect Grid = new(0, 0, 416, 312);

    [Theory]
    [InlineData(190, 340, true)]
    [InlineData(190, -60, true)]
    [InlineData(-60, 140, false)]
    [InlineData(450, 140, false)]
    public void FartherIconsLeaveFirstAndAllReturnToTheStack(double x, double y, bool vertical)
    {
        var source = new Rect(x, y, 33, 33);
        var paths = (from row in Enumerable.Range(0, 3)
                     from col in Enumerable.Range(0, 4)
                     let target = new Rect(28 + col * 104, 8 + row * 104, 48, 48)
                     select StackMotion.Create(source, target, Grid, vertical)).ToArray();
        double Distance(StackMotion path) => vertical
            ? Math.Abs(path.Destination.Y - y) : Math.Abs(path.Destination.X - x);
        var far = paths.MaxBy(Distance);
        var near = paths.MinBy(Distance);
        Assert.True(far.Delay < near.Delay);
        Assert.NotEqual(source, far.At(near.Delay));
        Assert.Equal(source, near.At(near.Delay));
        Assert.Single(paths.Select(path => path.At(0)).Distinct());
        Assert.Equal(12, paths.Select(path => path.At(0.5)).Distinct().Count());
        foreach (var path in paths)
        {
            Assert.Equal(path.Destination, path.At(1));
            var previous = path.Destination;
            for (int i = 99; i >= 0; --i)
            {
                var current = path.At(i / 100.0);
                Assert.InRange(current.Width, source.Width, previous.Width);
                Assert.InRange((current.TopLeft - source.TopLeft).Length, 0,
                    (previous.TopLeft - source.TopLeft).Length + 1e-8);
                previous = current;
            }
            Assert.Equal(source, previous);
        }
    }

    [Fact]
    public void PathsFanOutGraduallyWhileLiftingOffFromTheStack()
    {
        var source = new Rect(180, 340, 44, 44);
        var target = new Rect(28, 8, 48, 48);
        var path = StackMotion.Create(source, target, Grid, true);
        var mid = path.At(0.35);
        double lift = (source.Y - mid.Y) / (source.Y - target.Y);
        double spread = (source.X - mid.X) / (source.X - target.X);
        Assert.InRange(spread, 0.01, lift - 0.01);
        Assert.True(lift < 1);
    }

    [Fact]
    public void SamplingAtFractionalDpiPreservesBothEnds()
    {
        var source = new Rect(-49.333, 10.667, 38.667, 38.667);
        var target = new Rect(133.333, 112.667, 48, 48);
        var path = StackMotion.Create(source, target, Grid, false);
        Assert.Equal(source, path.At(-0.1));
        Assert.Equal(target, path.At(1.1));
        Assert.Equal(38.667, path.At(path.Delay).Height);
        Assert.InRange((path.At(0.999).TopLeft - target.TopLeft).Length, 0, 0.001);
    }

    [Fact]
    public void ReversingStartsAtTheCurrentPositionAndUsesOnlyTheRemainingTime()
    {
        var mid = StackMotion.Progress(1, 0, 94, StackMotion.SwitchCloseMs);
        Assert.InRange(mid, 0.1, 0.9);
        Assert.Equal(mid, StackMotion.Progress(mid, 1, 0, StackMotion.OpenMs));
        Assert.Equal(1, StackMotion.Progress(mid, 1, (1 - mid) * StackMotion.OpenMs, StackMotion.OpenMs), 8);
        Assert.Equal(0, StackMotion.Progress(mid, 0, StackMotion.CloseMs + 1, StackMotion.CloseMs));
    }

    [Fact]
    public void SwitchHasNoGapBetweenOutgoingAndIncomingIcons()
    {
        var path = StackMotion.Create(new Rect(180, 340, 33, 33), new Rect(28, 216, 48, 48), Grid, true);
        for (int ms = 0; ms <= StackMotion.OpenMs; ms++)
        {
            double outgoing = StackMotion.Progress(1, 0, ms, StackMotion.SwitchCloseMs);
            double incoming = StackMotion.Progress(0, 1, ms, StackMotion.OpenMs);
            Assert.True(path.OpacityAt(outgoing, 10) + path.OpacityAt(incoming, 10) >= 0.95);
        }
    }

    [Fact]
    public void LabelAndIconRevealTogetherInBothDirectionsIncludingReversals()
    {
        var path = StackMotion.Create(new Rect(180, 340, 33, 33), new Rect(28, 216, 48, 48), Grid, true);
        Assert.Equal(0, path.RevealAt(0));
        Assert.Equal(0, path.RevealAt(path.Delay));
        Assert.Equal(1, path.RevealAt(1));
        foreach (var index in new[] { 0, 1, 2, 3, 30 })
        {
            var cover = path.OpacityAt(0, index);
            foreach (double p in new[] { 0d, path.Delay, path.Delay + .05, .5, 1, .4, .28, .2, .3, .5, 0 })
            {
                double label = path.RevealAt(p);
                Assert.Equal(cover + (1 - cover) * label, path.OpacityAt(p, index), 9);
                if (p > path.Delay) Assert.True(label > 0);
                if (index >= 3) Assert.Equal(label, path.OpacityAt(p, index));
            }
        }
    }

    [Fact]
    public void CoverMatchesFanAndEveryIconIsFullyVisibleOnLanding()
    {
        var path = StackMotion.Create(new Rect(180, 340, 33, 33), new Rect(28, 216, 48, 48), Grid, true);
        double[] initial = [1, 0.88, 0.72, 0];
        for (int i = 0; i < initial.Length; ++i)
        {
            Assert.Equal(initial[i], path.OpacityAt(0, i));
            Assert.Equal(1, path.OpacityAt(1, i));
        }
    }
}

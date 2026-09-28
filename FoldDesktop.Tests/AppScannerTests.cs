using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class AppScannerTests
{
    [Fact]
    public void Scan_DoesNotThrow_AndReturnsUniquePaths()
    {
        var apps = AppScanner.Scan();

        Assert.NotNull(apps);
        var dupes = apps.GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        Assert.Empty(dupes);
        foreach (var app in apps)
        {
            Assert.False(string.IsNullOrWhiteSpace(app.Name));
            Assert.False(string.IsNullOrWhiteSpace(app.Path));
        }
    }
}

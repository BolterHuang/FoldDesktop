using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using FoldDesktop.Core;
using Xunit;

namespace FoldDesktop.Tests;

public class UpdateClientTests
{
    private const string Api = "https://api.github.com/repos/BolterHuang/FoldDesktop/releases/latest";
    private const string Proxy = "https://gh-proxy.com/";
    private const string Url = "https://github.com/BolterHuang/FoldDesktop/releases/download/v0.0.10/FoldDesktop-Setup-0.0.10.exe";
    private static readonly byte[] Package = [4, 5, 6, 7];
    private static readonly string Digest = Convert.ToHexString(SHA256.HashData(Package)).ToLowerInvariant();

    private sealed class Stub(Func<string, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(response(request.RequestUri!.OriginalString));
    }

    private static HttpResponseMessage Release(string tag = "v0.0.10", bool draft = false,
        bool prerelease = false, string url = Url, string? digest = null) => new()
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            tag_name = tag, draft, prerelease,
            assets = new[] { new { name = "FoldDesktop-Setup-0.0.10.exe", browser_download_url = url,
                digest = digest ?? "sha256:" + Digest, size = Package.Length } }
        }))
    };

    [Theory]
    [InlineData("v0.0.2", false, false, false)]
    [InlineData("0.0.2.0", false, false, false)]
    [InlineData("v0.0.1", false, false, false)]
    [InlineData("v0.0.10", false, false, true)]
    [InlineData("v0.1.0", true, false, false)]
    [InlineData("v0.1.0-beta", false, true, false)]
    [InlineData("1.0", false, false, true)]
    public async Task DetectsOnlyNewerStableVersions(string tag, bool draft, bool preview, bool newer)
    {
        using var http = new HttpClient(new Stub(_ => Release(tag, draft, preview)));
        var result = await new UpdateClient(http).CheckAsync(new Version(0, 0, 2, 0), default);
        Assert.Equal(newer, result != null);
    }

    [Theory]
    [InlineData("https://example.org/installer.exe", null)]
    [InlineData(Url, "")]
    [InlineData(Url, "sha256:1234")]
    public async Task MissingOrUntrustedAsset_OnlyOffersReleasePage(string url, string? digest)
    {
        using var http = new HttpClient(new Stub(_ => Release(url: url, digest: digest)));
        var result = await new UpdateClient(http).CheckAsync(new Version(0, 0, 2), default);
        Assert.NotNull(result);
        Assert.Null(result.Installer);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task VerifiesInstallerAndFallsBackAcrossHosts(bool apiBlocked, bool corruptProxy)
    {
        var requests = new List<string>();
        using var http = new HttpClient(new Stub(url =>
        {
            requests.Add(url);
            if (url == Api && apiBlocked) return new(HttpStatusCode.Forbidden);
            if (url == Api || url == Proxy + Api) return Release();
            return new() { Content = new ByteArrayContent(url == Proxy + Url && corruptProxy ? [0, 0, 0, 0] : Package) };
        }));
        var client = new UpdateClient(http);
        var info = await client.CheckAsync(new Version(0, 0, 2), default);
        var installer = Assert.IsType<Installer>(info?.Installer);
        string dest = Path.Combine(TestDataRoot.NewCaseDir(), installer.Name);
        await client.DownloadAsync(installer, dest, new Progress<int>(), default);
        Assert.Equal(Package, File.ReadAllBytes(dest));
        string[] expected = apiBlocked ? [Api, Proxy + Api, Url] :
            corruptProxy ? [Api, Proxy + Url, Url] : [Api, Proxy + Url];
        Assert.Equal(expected, requests);
    }

    [Fact]
    public async Task InvalidDigest_DoesNotOverwriteExistingFileOrLeavePartialDownload()
    {
        using var http = new HttpClient(new Stub(_ => new() { Content = new ByteArrayContent([0, 0, 0, 0]) }));
        string folder = TestDataRoot.NewCaseDir();
        string dest = Path.Combine(folder, "setup.exe");
        File.WriteAllText(dest, "original");
        var installer = new Installer("setup.exe", Url, Package.Length, Digest, true);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateClient(http).DownloadAsync(installer, dest, new Progress<int>(), default));
        Assert.Equal("original", File.ReadAllText(dest));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Cancellation_DoesNotRetryOrLeaveFiles()
    {
        using var stop = new CancellationTokenSource();
        int calls = 0;
        using var http = new HttpClient(new Stub(_ =>
        {
            calls++;
            stop.Cancel();
            return new() { Content = new ByteArrayContent(Package) };
        }));
        string folder = TestDataRoot.NewCaseDir();
        var installer = new Installer("setup.exe", Url, Package.Length, Digest, true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new UpdateClient(http).DownloadAsync(installer, Path.Combine(folder, installer.Name),
                new Progress<int>(), stop.Token));
        Assert.Equal(1, calls);
        Assert.Empty(Directory.GetFiles(folder));
    }
}

using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace FoldDesktop.Core;

internal sealed record UpdateInfo(Version Version, Installer? Installer);
internal sealed record Installer(string Name, string Url, long Size, string Sha256, bool AllowProxy);

/// <summary>只查询本项目的正式发布，只接受与版本匹配的安装包。</summary>
internal sealed class UpdateClient(HttpClient http)
{
    private const string Repository = "BolterHuang/FoldDesktop";
    private const string Api = $"https://api.github.com/repos/{Repository}/releases/latest";
    private const string Releases = $"https://github.com/{Repository}/releases";
    private const string Proxy = "https://gh-proxy.com/";
    public const string ReleasePage = Releases + "/latest";

    private sealed record Release(string? TagName, bool Draft, bool Prerelease, Asset[]? Assets);
    private sealed record Asset(string Name, string BrowserDownloadUrl, long Size, string? Digest);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken token)
    {
        // 优先从 GitHub 本身获取摘要。直连失败时仍能通过代理发现新版本。
        try { return await ReadReleaseAsync(Api, current, token).ConfigureAwait(false); }
        catch (Exception ex) when (CanRetry(ex, token))
        {
            return await ReadReleaseAsync(Proxy + Api, current, token).ConfigureAwait(false);
        }
    }

    private async Task<UpdateInfo?> ReadReleaseAsync(string url, Version current, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        var release = JsonSerializer.Deserialize<Release>(body, Json);
        if (release?.TagName is not { Length: > 0 } tag) throw new InvalidDataException();
        if (release.Draft || release.Prerelease) return null;
        var number = tag[0] is 'v' or 'V' ? tag[1..] : tag;
        if (!Version.TryParse(number, out var version) || version.ToString() != number)
            throw new InvalidDataException();
        if (Normalize(version) <= Normalize(current)) return null;

        string name = $"FoldDesktop-Setup-{number}.exe";
        string download = $"{Releases}/download/{tag}/{name}";
        var asset = release.Assets?.FirstOrDefault(a => a?.Name == name && a.BrowserDownloadUrl == download);
        Installer? installer = null;
        if (asset is { Size: > 0, Digest: { Length: 71 } digest } &&
            digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest[7..].All(char.IsAsciiHexDigit))
        {
            // 不让同一个代理同时提供校验值和待校验的可执行文件。
            installer = new Installer(name, download, asset.Size, digest[7..], AllowProxy: url == Api);
        }
        return new UpdateInfo(version, installer);
    }

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    private static bool CanRetry(Exception ex, CancellationToken token) =>
        !token.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException
            or InvalidDataException or JsonException or IOException;

    public async Task DownloadAsync(Installer installer, string destination, IProgress<int> progress,
        CancellationToken token)
    {
        // 同目录暂存，校验通过后再替换用户在另存为对话框中确认的目标。
        string temp = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName() + ".partial");
        try
        {
            if (installer.AllowProxy)
            {
                try
                {
                    await DownloadFromAsync(Proxy + installer.Url, installer, temp, progress, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (CanRetry(ex, token))
                {
                    progress.Report(0);
                    await DownloadFromAsync(installer.Url, installer, temp, progress, token).ConfigureAwait(false);
                }
            }
            else await DownloadFromAsync(installer.Url, installer, temp, progress, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task DownloadFromAsync(string url, Installer installer, string temp, IProgress<int> progress,
        CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != installer.Size)
            throw new InvalidDataException();

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await using var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        var buffer = new byte[81920];
        long total = 0;
        int percent = 0;
        while (true)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            int read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > installer.Size) throw new InvalidDataException();
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
            int next = (int)(100.0 * total / installer.Size);
            if (next != percent) progress.Report(percent = next);
        }
        if (total != installer.Size ||
            !Convert.ToHexString(hash.GetHashAndReset()).Equals(installer.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
}

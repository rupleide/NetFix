using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using NetFix.Models;

namespace NetFix.Services;

public class UpdateService
{
    private const string GitHubRepo = "rupleide/NetFix";
    private const string ApiUrl = $"https://api.github.com/repos/{GitHubRepo}/releases/latest";

    public static async Task<(bool hasUpdate, string newVersion, string downloadUrl, string error)> CheckAsync(bool useWebFallback = false)
    {
        if (useWebFallback)
        {
            return await CheckViaWebFallbackAsync();
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");

            var json = await http.GetStringAsync(ApiUrl);
            var doc = System.Text.Json.JsonDocument.Parse(json);

            string latestTag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            string latestVersion = latestTag.TrimStart('v');

            string downloadUrl = "";
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                string name = asset.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    string candidateUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                    if (IsValidUpdateDownloadUrl(candidateUrl))
                    {
                        downloadUrl = candidateUrl;
                        break;
                    }
                }
            }

            string currentVersion = System.Reflection.Assembly
                .GetExecutingAssembly()
                .GetName()
                .Version?.ToString(3) ?? "0.0.0";

            bool hasUpdate = new Version(latestVersion) > new Version(currentVersion);
            return (hasUpdate, latestVersion, downloadUrl, "");
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("403") || ex.Message.Contains("429"))
            {
                var fallback = await CheckViaWebFallbackAsync();
                if (string.IsNullOrEmpty(fallback.error))
                    return fallback;
            }
            return (false, "", "", ex.Message);
        }
    }

    public static async Task<(bool hasUpdate, string newVersion, string downloadUrl, string error)> CheckViaWebFallbackAsync()
    {
        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

            var request = new HttpRequestMessage(HttpMethod.Head, $"https://github.com/{GitHubRepo}/releases/latest");
            var response = await http.SendAsync(request);

            Uri? location = response.Headers.Location;
            if (location == null)
            {
                var getRequest = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{GitHubRepo}/releases/latest");
                var getResponse = await http.SendAsync(getRequest);
                location = getResponse.Headers.Location;
            }

            if (location != null)
            {
                string path = location.OriginalString;
                int tagIdx = path.LastIndexOf("/tag/", StringComparison.OrdinalIgnoreCase);
                if (tagIdx >= 0)
                {
                    string latestTag = path.Substring(tagIdx + 5).Trim().TrimEnd('/');
                    string latestVersion = latestTag.TrimStart('v');

                    string downloadUrl = "";
                    try
                    {
                        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                        string assetsHtml = await client.GetStringAsync($"https://github.com/{GitHubRepo}/releases/expanded_assets/{latestTag}");

                        var match = System.Text.RegularExpressions.Regex.Match(
                            assetsHtml,
                            @"href=""(/[^""]+/releases/download/[^""]+\.exe)""",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                        if (match.Success)
                        {
                            string candidateUrl = "https://github.com" + match.Groups[1].Value;
                            if (IsValidUpdateDownloadUrl(candidateUrl)) downloadUrl = candidateUrl;
                        }
                    }
                    catch
                    {
                    }

                    if (!IsValidUpdateDownloadUrl(downloadUrl)) downloadUrl = "";

                    string currentVersion = System.Reflection.Assembly
                        .GetExecutingAssembly()
                        .GetName()
                        .Version?.ToString(3) ?? "0.0.0";

                    bool hasUpdate = new Version(latestVersion) > new Version(currentVersion);
                    return (hasUpdate, latestVersion, downloadUrl, "");
                }
            }

            return (false, "", "", "Не удалось определить версию через прямой веб-запрос GitHub");
        }
        catch (Exception ex)
        {
            return (false, "", "", ex.Message);
        }
    }

    private const int ByteReportIntervalMs = 200;

    public static async Task DownloadAndInstallAsync(string downloadUrl, Action<int>? onProgress = null, CancellationToken cancellationToken = default, Action<long, long>? onBytes = null)
    {
        if (!IsValidUpdateDownloadUrl(downloadUrl))
            throw new InvalidOperationException("Обновление должно скачиваться с проверенного GitHub Release NetFix.");

        string tempRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "NetFix", "Updates");
        Directory.CreateDirectory(tempRoot);
        RestrictDirectoryToAdministrators(tempRoot);
        string tempPath = Path.Combine(tempRoot, $"NetFix_Setup_{Guid.NewGuid():N}.exe");
        bool installerStarted = false;

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");

            using var response = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var totalBytes = response.Content.Headers.ContentLength ?? 0;
            if (totalBytes > MaxUpdateBytes)
                throw new InvalidOperationException("Файл обновления слишком большой.");

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var fileStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

            var buffer = new byte[81920];
            long downloaded = 0;
            int read;
            int lastPercent = -1;
            long lastReportTicks = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            onBytes?.Invoke(0, totalBytes);

            while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (downloaded + read > MaxUpdateBytes)
                    throw new InvalidOperationException("Файл обновления слишком большой.");

                await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                downloaded += read;
                if (totalBytes > 0)
                {
                    int percent = (int)(downloaded * 100 / totalBytes);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        onProgress?.Invoke(percent);
                    }
                }
                if (clock.ElapsedMilliseconds - lastReportTicks >= ByteReportIntervalMs)
                {
                    lastReportTicks = clock.ElapsedMilliseconds;
                    onBytes?.Invoke(downloaded, totalBytes);
                }
            }
            onBytes?.Invoke(downloaded, totalBytes);

            fileStream.Close();
            cancellationToken.ThrowIfCancellationRequested();

            if (totalBytes > 0 && downloaded != totalBytes)
                throw new InvalidOperationException("Файл обновления скачался не полностью.");

            string? expectedSha256 = await TryResolveExpectedSha256Async(downloadUrl);
            if (string.IsNullOrEmpty(expectedSha256))
                throw new InvalidOperationException("GitHub не вернул SHA-256 checksum обновления.");

            string actualSha256 = await ComputeSha256Async(tempPath, cancellationToken);
            if (!ConstantTimeHexEquals(actualSha256, expectedSha256))
                throw new InvalidOperationException("SHA-256 checksum обновления не совпадает.");

            if (!AuthenticodeVerifier.VerifyPinnedPublisher(tempPath))
                throw new InvalidOperationException("Authenticode-подпись обновления или ожидаемый издатель не подтверждён.");

            using var installerProcess = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = tempPath,
                UseShellExecute = true
            });
            if (installerProcess is null) throw new InvalidOperationException("Не удалось запустить установщик обновления.");
            installerStarted = true;

            if (System.Windows.Application.Current.MainWindow is MainWindow main) main.ForceExit();
            else System.Windows.Application.Current.Shutdown();
        }
        catch
        {
            if (!installerStarted)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
            throw;
        }
    }

    private static void RestrictDirectoryToAdministrators(string directory)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        security.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));

        new DirectoryInfo(directory).SetAccessControl(security);
    }

    internal const long MaxUpdateBytes = 512L * 1024 * 1024;
    internal const string RequiredReleasePathPrefix = "/rupleide/NetFix/releases/download/";

    internal static bool IsValidUpdateDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        if (url.Contains("..", StringComparison.Ordinal)) return false;
        return uri.AbsolutePath.StartsWith(RequiredReleasePathPrefix, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        const string prefix = "sha256:";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var hex = digest[prefix.Length..].Trim();
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit)) return null;
        return hex.ToLowerInvariant();
    }

    internal static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        var hash = await System.Security.Cryptography.SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task<string?> TryResolveExpectedSha256Async(string downloadUrl)
    {
        if (!TryGetReleaseDownloadInfo(downloadUrl, out var tag, out var assetName)) return null;
        return await TryResolveReleaseAssetSha256Async(GitHubRepo, tag, assetName);
    }

    internal static async Task<string?> TryResolveReleaseAssetSha256Async(string repo, string tag, string assetName)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NetFix/1.0");
            var apiUrl = $"https://api.github.com/repos/{repo}/releases/tags/{Uri.EscapeDataString(tag)}";
            var json = await http.GetStringAsync(apiUrl);
            using var doc = System.Text.Json.JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("assets", out var assets)) return null;
            foreach (var asset in assets.EnumerateArray())
            {
                if (!asset.TryGetProperty("name", out var name) || name.GetString() != assetName) continue;
                if (!asset.TryGetProperty("digest", out var digest) || digest.ValueKind != System.Text.Json.JsonValueKind.String) return null;
                return ParseSha256Digest(digest.GetString());
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    internal static bool TryGetReleaseDownloadInfo(string url, out string tag, out string assetName)
    {
        tag = "";
        assetName = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var prefixSegments = RequiredReleasePathPrefix.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != prefixSegments.Length + 2) return false;
        for (int i = 0; i < prefixSegments.Length; i++)
            if (!string.Equals(segments[i], prefixSegments[i], StringComparison.OrdinalIgnoreCase)) return false;

        tag = Uri.UnescapeDataString(segments[^2]);
        assetName = Uri.UnescapeDataString(segments[^1]);
        return tag.Length > 0 && assetName.Length > 0;
    }

    private static bool ConstantTimeHexEquals(string actual, string expected)
    {
        if (actual.Length != expected.Length) return false;
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual),
            System.Text.Encoding.ASCII.GetBytes(expected));
    }
}

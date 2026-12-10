using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NetFix.Services;

public static partial class CloudDiskDownloader
{
    private const int CopyBufferSize = 81920;
    private const int MaxSafeRedirects = 5;
    private const string YandexResolveEndpoint = "https://cloud-api.yandex.net/v1/disk/public/resources/download?public_key=";
    private const string GoogleDownloadEndpoint = "https://drive.usercontent.google.com/download?export=download&confirm=t&id=";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };
    private static readonly HttpClient DownloadHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectCallback = ConnectVerifiedRemoteEndpointAsync
    }) { Timeout = TimeSpan.FromMinutes(30) };

    public static async Task<T> DownloadFirstWorkingAsync<T>(
        string yandexPublicUrl,
        string googleDriveUrl,
        long maxBytes,
        IProgress<double> progress,
        Func<string, T> install,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(install);
        string temp = Path.Combine(Path.GetTempPath(), $"NetFix_Download_{Guid.NewGuid():N}.zip");
        var failures = new List<string>();
        try
        {
            foreach (var (name, resolve) in Sources(yandexPublicUrl, googleDriveUrl))
            {
                try
                {
                    progress.Report(0);
                    if (File.Exists(temp)) File.Delete(temp);
                    string url = await resolve(cancellationToken);
                    await DownloadAsync(url, temp, maxBytes, progress, cancellationToken);
                    return await Task.Run(() => install(temp), cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures.Add($"{name}: {ex.Message}");
                    Console.WriteLine($"Архив через {name} не скачался: {ex.Message}");
                }
            }
            throw new InvalidOperationException(failures.Count == 0
                ? "Ссылка на архив пока не указана"
                : string.Join(" · ", failures));
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) { Console.WriteLine($"Временный архив не удалён: {ex.Message}"); }
        }
    }

    private static IEnumerable<(string Name, Func<CancellationToken, Task<string>> Resolve)> Sources(string yandexPublicUrl, string googleDriveUrl)
    {
        if (yandexPublicUrl.Length > 0) yield return ("Яндекс Диск", ct => ResolveYandexAsync(yandexPublicUrl, ct));
        if (googleDriveUrl.Length > 0) yield return ("Google Диск", _ => Task.FromResult(ResolveGoogle(googleDriveUrl)));
    }

    private static async Task<string> ResolveYandexAsync(string publicUrl, CancellationToken cancellationToken)
    {
        string json = await Http.GetStringAsync(YandexResolveEndpoint + Uri.EscapeDataString(publicUrl), cancellationToken);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("href", out var href) && href.GetString() is { Length: > 0 } link
            ? link
            : throw new InvalidOperationException("Яндекс Диск не выдал ссылку на файл");
    }

    private static string ResolveGoogle(string driveUrl)
    {
        var match = GoogleFileIdRegex().Match(driveUrl);
        return match.Success
            ? GoogleDownloadEndpoint + match.Groups[1].Value
            : throw new InvalidOperationException("Не удалось найти id файла в ссылке Google Диска");
    }

    private static async Task DownloadAsync(string url, string target, long maxBytes, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var currentUri) || !IsSafeDownloadUri(currentUri))
            throw new InvalidOperationException("Разрешены только абсолютные https-ссылки для загрузки.");

        for (int redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            using var response = await DownloadHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (IsRedirect(response.StatusCode))
            {
                if (redirects >= MaxSafeRedirects) throw new InvalidOperationException("Слишком много редиректов при загрузке.");
                var location = response.Headers.Location ?? throw new InvalidOperationException("Редирект без адреса назначения.");
                currentUri = ResolveSafeRedirect(currentUri, location);
                continue;
            }

            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri is not { } finalUri || !IsSafeDownloadUri(finalUri))
                throw new InvalidOperationException("Загрузка завершилась на небезопасной ссылке.");

            if (response.Content.Headers.ContentType?.MediaType is "text/html")
                throw new InvalidOperationException("вместо архива пришла веб-страница (возможно, превышен лимит скачиваний)");

            long? total = response.Content.Headers.ContentLength;
            if (total > maxBytes) throw new InvalidOperationException("архив слишком большой");

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[CopyBufferSize];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (received > maxBytes) throw new InvalidOperationException("архив слишком большой");
                if (total > 0) progress.Report((double)received / total.Value);
            }
            if (total > 0 && received != total) throw new InvalidOperationException("архив скачался не полностью");
            return;
        }
    }

    private static async ValueTask<Stream> ConnectVerifiedRemoteEndpointAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Length == 0 || addresses.Any(DnsServiceCheckService.IsUnusableAddress))
            throw new HttpRequestException("Адрес загрузки разрешён только в public IP; private / reserved или пустой DNS отклонён.");

        Exception? lastException = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                if (!HasVerifiedRemoteEndPoint(socket.RemoteEndPoint, context.DnsEndPoint.Port, address))
                    throw new HttpRequestException("Фактическая точка соединения не соответствует ожидаемому IPEndPoint.");
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException)
            {
                socket.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                lastException = ex;
                socket.Dispose();
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException("Не удалось подключиться к проверенному public address.", lastException);
    }

    internal static bool HasVerifiedRemoteEndPoint(EndPoint? remoteEndPoint, int expectedPort, IPAddress? expectedAddress = null) =>
        remoteEndPoint is IPEndPoint ipEndPoint &&
        ipEndPoint.Address != null &&
        ipEndPoint.Port == expectedPort &&
        (expectedAddress is null || ipEndPoint.Address.Equals(expectedAddress)) &&
        !DnsServiceCheckService.IsUnusableAddress(ipEndPoint.Address);

    internal static bool IsSafeDownloadUri(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps;

    internal static Uri ResolveSafeRedirect(Uri currentUri, Uri location)
    {
        var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
        if (!IsSafeDownloadUri(nextUri)) throw new InvalidOperationException("Редирект разрешён только на https-ссылку.");
        return nextUri;
    }

    private static bool IsRedirect(HttpStatusCode statusCode) => statusCode is
        HttpStatusCode.MovedPermanently or
        HttpStatusCode.Found or
        HttpStatusCode.SeeOther or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect;

    [GeneratedRegex(@"(?:/d/|[?&]id=)([\w-]{10,})")]
    private static partial Regex GoogleFileIdRegex();
}

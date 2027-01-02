using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using Visibility = System.Windows.Visibility;

namespace NetFix.Views;

public partial class SiteCheckWindow : Window
{
    private static readonly Color Waiting = NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A);
    private static readonly Color Good = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private static readonly Color Bad = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);

    private readonly Dictionary<SiteTarget, (System.Windows.Shapes.Ellipse Dot, TextBlock Status)> _rows = [];
    private CancellationTokenSource? _cancel;
    private string? _customHost;
    private bool _customByDomain;
    private static readonly HttpClient CustomProbe = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(5),
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromSeconds(30)
    })
    { Timeout = TimeSpan.FromSeconds(8) };

    public SiteCheckWindow()
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        BuildRows();
        Loaded += (_, _) =>
        {
            Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
            PlayEnter(Body);
            _ = RunChecksAsync();
        };
        Closed += (_, _) => _cancel?.Cancel();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void Recheck_Click(object sender, RoutedEventArgs e) => _ = RunChecksAsync();

    private void BuildRows()
    {
        foreach (var site in SiteProbe.All)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Waiting), VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock
            {
                Text = site.Name,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("BrushTextPrimary"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var status = new TextBlock
            {
                Text = "проверяю…",
                FontSize = 12.5,
                Foreground = (Brush)FindResource("BrushTextSecondary"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var row = new Grid { Height = 44, Margin = new Thickness(14, 0, 14, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(name, 1);
            Grid.SetColumn(status, 2);
            row.Children.Add(dot);
            row.Children.Add(name);
            row.Children.Add(status);
            Rows.Children.Add(row);
            _rows[site] = (dot, status);
        }
    }

    private void SetRow(SiteTarget site, Color color, string text)
    {
        var (dot, status) = _rows[site];
        dot.Fill = new SolidColorBrush(color);
        status.Text = text;
    }

    private async Task RunChecksAsync()
    {
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        RecheckBtn.IsEnabled = false;
        foreach (var site in SiteProbe.All) SetRow(site, Waiting, "проверяю…");
        SummaryText.Text = "Проверяю сайты, это займёт несколько секунд.";

        try
        {
            var tasks = SiteProbe.All.Select(async site =>
            {
                var result = await SiteProbe.ProbeAsync(site, cancel.Token);
                SetRow(site, result.Ok ? Good : Bad, result.Ok ? $"открывается · {result.Milliseconds} мс" : "не открывается");
                return result;
            });
            var results = await Task.WhenAll(tasks);
            int ok = results.Count(r => r.Ok);
            SummaryText.Text = ok == results.Length
                ? "Всё открывается."
                : ok == 0
                    ? "Ничего не открылось. Проверьте интернет и включите обход большой кнопкой."
                    : $"Открывается {ok} из {results.Length}. Если нужный сайт в списке красный, включите обход или смените стратегию.";
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_cancel, cancel)) RecheckBtn.IsEnabled = true;
        }
    }

    private void CustomInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = CheckCustomAsync();
    }

    private void CheckCustom_Click(object sender, RoutedEventArgs e) => _ = CheckCustomAsync();

    private async Task CheckCustomAsync()
    {
        string raw = CustomInput.Text.Trim();
        CustomAddBtn.Visibility = Visibility.Collapsed;
        _customHost = null;
        if (raw.Length == 0)
        {
            CustomResult.Text = "Введите домен или адрес сайта.";
            return;
        }
        string host = ParseHost(raw, out string? explicitIp);
        if (host.Length == 0)
        {
            CustomResult.Text = "Не удалось разобрать адрес.";
            return;
        }
        CheckCustomBtn.IsEnabled = false;
        CustomResult.Text = $"Проверяю {host}…";
        try
        {
            if (explicitIp is not null)
            {
                bool netOk = await DiagnosticsEngine.CheckInternetAsync();
                if (!netOk)
                {
                    CustomResult.Text = $"{host} — нет доступа к интернету (1.1.1.1 / 8.8.8.8 не отвечают). Проверьте подключение — это не похоже на блокировку сайта.";
                    return;
                }
                if (System.Windows.Application.Current.MainWindow is MainWindow mwIp && mwIp.IsZapretTargetAdded(host, false))
                {
                    CustomResult.Text = $"{host} уже есть в списке обхода Zapret, но всё равно не открывается — возможно, не подходит текущая стратегия или адрес заблокирован по IP (нужен VPN).";
                    return;
                }
                _customHost = host;
                _customByDomain = false;
                CustomResult.Text = $"{host} — интернет работает (ICMP до самого адреса многие CDN режут, это нормально). Если соединения до него зависают в SYN_SENT — добавьте в обход Zapret.";
                CustomAddBtn.Visibility = Visibility.Visible;
                return;
            }

            var dns = await DiagnosticsEngine.CheckDnsAsync(host);
            bool isFakeIp = dns.SystemIps.Count == 0
                || dns.SystemIps.Any(ipStr => IPAddress.TryParse(ipStr, out var addr) && IsBogonOrLocal(addr));
            if (isFakeIp && dns.DohIps.Count > 0)
            {
                CustomResult.Text = $"{host} — провайдер подменяет DNS-ответ (выдан локальный или пустой адрес). Включите безопасный DNS (DoH) в настройках NetFix, иначе Zapret не сработает.";
                return;
            }

            string? ip = dns.DohIps.FirstOrDefault() ?? dns.SystemIps.FirstOrDefault();
            if (ip is null)
            {
                CustomResult.Text = $"{host} — адрес не определён: DNS не отвечает или домен не существует. Zapret тут не поможет.";
                return;
            }
            bool netOk2 = await DiagnosticsEngine.CheckInternetAsync();
            string tls = await DiagnosticsEngine.TlsHandshakeAsync(ip, host);
            if (tls is "rst" or "timeout")
            {
                if (netOk2)
                {
                    if (System.Windows.Application.Current.MainWindow is MainWindow mwTls && mwTls.IsZapretTargetAdded(host, true))
                    {
                        CustomResult.Text = $"{host} уже есть в списке обхода Zapret, но всё равно не открывается — возможно, не подходит текущая стратегия или адрес заблокирован по IP (нужен VPN).";
                        return;
                    }
                    _customHost = host;
                    _customByDomain = true;
                    CustomResult.Text = $"{host} — заблокировано ТСПУ (DPI): рукопожатие обрывается ({tls}), хотя интернет в целом работает.";
                    CustomAddBtn.Visibility = Visibility.Visible;
                    return;
                }
                CustomResult.Text = $"{host} — сайт недоступен: нет ответа ни на интернет-проверку, ни на TLS ({tls}). Это не похоже на DPI — проверьте интернет.";
                return;
            }
            if (tls != "ok")
            {
                CustomResult.Text = $"{host} — TLS-рукопожатие не удалось ({tls}).";
                return;
            }
            string url = raw.Contains("://", StringComparison.Ordinal) ? raw : $"https://{host}";
            int status = await GetHttpStatusAsync(url);
            if (status is 403 or 451)
                CustomResult.Text = $"{host} — сайт сам блокирует вход из РФ (геоблок, HTTP {status}). Zapret не поможет — нужен VPN.";
            else if (status > 0)
                CustomResult.Text = $"{host} — открывается (HTTP {status}).";
            else
                CustomResult.Text = $"{host} — TLS отвечает, но HTTP-ответ не получен (сайт не отдаёт страницу по этому адресу).";
        }
        catch (Exception ex)
        {
            CustomResult.Text = $"Не удалось проверить {host}: {ex.Message}";
        }
        finally
        {
            CheckCustomBtn.IsEnabled = true;
        }
    }

    private void CustomAdd_Click(object sender, RoutedEventArgs e) => _ = AddCustomToZapretAsync();

    private async Task AddCustomToZapretAsync()
    {
        string? target = _customHost;
        if (target is null) return;
        if (System.Windows.Application.Current.MainWindow is not MainWindow mw)
        {
            CustomResult.Text = "Главное окно не найдено, добавьте вручную.";
            return;
        }
        CustomAddBtn.IsEnabled = false;
        try
        {
            if (!mw.AddZapretTarget(target, _customByDomain, out string error))
            {
                CustomResult.Text = $"Не удалось добавить {target} в обход Zapret: {error}";
                return;
            }
            if (!ZapretServiceController.IsWinwsRunning())
            {
                CustomResult.Text = _customByDomain
                    ? $"{target} добавлен в обход Zapret (list-general-user.txt). Применится при следующем запуске службы."
                    : $"{target} добавлен в обход Zapret (ipset-all-user.txt). Применится при следующем запуске службы.";
                CustomAddBtn.Visibility = Visibility.Collapsed;
                return;
            }
            CustomResult.Text = _customByDomain
                ? $"{target} добавлен в обход Zapret (list-general-user.txt). Перезапускаю службу…"
                : $"{target} добавлен в обход Zapret (ipset-all-user.txt). Перезапускаю службу…";
            CustomAddBtn.Visibility = Visibility.Collapsed;
            bool ok = await mw.RestartZapretForListsAsync();
            CustomResult.Text = ok
                ? $"Готово: {target} теперь идёт через Zapret."
                : $"{target} в списке обхода, но Zapret не перезапустился — подробнее в «Журнале работы».";
            if (ok) _ = RunChecksAsync();
        }
        catch (Exception ex)
        {
            CustomResult.Text = $"Не удалось применить: {ex.Message}";
        }
        finally
        {
            CustomAddBtn.IsEnabled = true;
        }
    }

    private static string ParseHost(string raw, out string? explicitIp)
    {
        explicitIp = null;
        string s = raw.Trim().TrimEnd('/');
        if (s.Length == 0) return "";

        string candidate = s.Contains("://", StringComparison.Ordinal)
            ? (Uri.TryCreate(s, UriKind.Absolute, out var uri) ? uri.Host : s[(s.IndexOf("://", StringComparison.Ordinal) + 3)..])
            : s;

        int slash = candidate.IndexOf('/');
        if (slash >= 0) candidate = candidate[..slash];
        int colon = candidate.LastIndexOf(':');
        if (colon > 0 && int.TryParse(candidate[(colon + 1)..], out _)) candidate = candidate[..colon];
        if (candidate.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) candidate = candidate[4..];

        if (IPAddress.TryParse(candidate, out var ip)) { explicitIp = ip.ToString(); return candidate; }
        return candidate;
    }

    private static async Task<int> GetHttpStatusAsync(string url)
    {
        try
        {
            using var resp = await CustomProbe.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            return (int)resp.StatusCode;
        }
        catch { return 0; }
    }

    private static bool IsBogonOrLocal(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
        byte[] b = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return b[0] == 0 || b[0] == 10 || b[0] == 127
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
        }
        return b[0] >= 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);
    }

    private static void PlayEnter(FrameworkElement element)
    {
        var ease = new KeySpline(0.32, 0.72, 0, 1);
        var shift = new TranslateTransform(0, 8);
        element.RenderTransform = shift;
        element.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.24)), ease) }
        });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(8, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.24)), ease) }
        });
    }
}

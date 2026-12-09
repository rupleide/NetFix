using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace NetFix.Services;

public sealed class ConfigTestWatchdog : IDisposable
{
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan FirstConfigLimit = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OutputDrainLimit = TimeSpan.FromSeconds(5);

    private readonly object _sync = new();
    private readonly Process _process;
    private readonly Regex _configLine;
    private readonly Stopwatch _total = Stopwatch.StartNew();
    private readonly Stopwatch _silence = Stopwatch.StartNew();
    private StreamWriter? _log;
    private bool _configSeen;

    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix", "config_test.log");

    public ConfigTestWatchdog(Process process, Regex configLine)
    {
        _process = process;
        _configLine = configLine;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            _log = new StreamWriter(new FileStream(LogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), Encoding.UTF8) { AutoFlush = true };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Лог проверки конфигов не открыт: {ex.Message}");
        }
        Write($"Проверка начата {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
        process.OutputDataReceived += OnOutput;
    }

    public async Task WaitForExitAsync()
    {
        var exit = _process.WaitForExitAsync();
        while (!_process.HasExited)
        {
            await Task.WhenAny(exit, Task.Delay(1000));
            if (!_process.HasExited && DescribeStall() is { } stall)
            {
                Write(stall);
                StopHungTest();
                throw new TimeoutException($"{stall}\n\nПроверьте, что VPN выключен и антивирус не блокирует PowerShell, затем повторите.\nЖурнал проверки: {LogPath}");
            }
        }
        await Task.WhenAny(exit, Task.Delay(OutputDrainLimit));
        Write($"PowerShell завершился, код {_process.ExitCode}, прошло {_total.Elapsed:mm\\:ss}");
    }

    private string? DescribeStall()
    {
        lock (_sync)
        {
            if (_silence.Elapsed > SilenceLimit)
                return $"Проверка зависла: нет ответа {SilenceLimit.TotalMinutes:0} минуты.";
            if (!_configSeen && _total.Elapsed > FirstConfigLimit)
                return $"Проверка зависла: за {FirstConfigLimit.TotalMinutes:0} минут не начался ни один конфиг.";
            return null;
        }
    }

    private void StopHungTest()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            Write($"PowerShell не остановлен: {ex.Message}");
        }

        foreach (var winws in ZapretServiceController.GetWinwsProcesses())
        {
            try
            {
                winws.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Write($"winws не остановлен: {ex.Message}");
            }
            finally
            {
                winws.Dispose();
            }
        }
    }

    private void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        lock (_sync)
        {
            _silence.Restart();
            _configSeen |= _configLine.IsMatch(e.Data);
        }
        Write(e.Data);
    }

    private void Write(string line)
    {
        lock (_sync)
        {
            _log?.WriteLine(line);
        }
    }

    public void Dispose()
    {
        _process.OutputDataReceived -= OnOutput;
        lock (_sync)
        {
            _log?.Dispose();
            _log = null;
        }
    }
}

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace NetFix.Services;

public static class UserLauncher
{
    private const int DesktopWindowClass = 8;
    private const int NeedDispatch = 1;
    private const int ShowNormal = 1;
    private static readonly Guid ShellWindowsClassId = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    public static async Task WaitForDesktopAsync(TimeSpan timeout, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        while (GetShellWindow() == IntPtr.Zero && clock.Elapsed < timeout)
            await Task.Delay(500, cancel);
        if (GetShellWindow() == IntPtr.Zero)
            ServiceDebugLog.Write("launch", "Рабочий стол не появился за отведённое время.");
    }

    public static void Open(string target, string? workingDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        string directory = workingDirectory ?? (File.Exists(target) ? Path.GetDirectoryName(target) ?? "" : "");
        try
        {
            OpenThroughDesktopShell(target, directory);
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("launch", $"Запуск через проводник не удался ({ex.Message}), запускаю напрямую: {Path.GetFileName(target)}");
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = directory })?.Dispose();
        }
    }

    public static async Task WaitForProcessAsync(string processName, TimeSpan timeout, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            var processes = Process.GetProcessesByName(processName);
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) return;
            await Task.Delay(100, cancel);
        }
    }

    private static void OpenThroughDesktopShell(string target, string directory)
    {
        var type = Type.GetTypeFromCLSID(ShellWindowsClassId, throwOnError: true)!;
        object windows = Activator.CreateInstance(type) ?? throw new InvalidOperationException("ShellWindows недоступен");

        object?[] arguments = [0, null, DesktopWindowClass, 0, NeedDispatch];
        var byReference = new ParameterModifier(arguments.Length);
        byReference[3] = true;
        object desktop = windows.GetType().InvokeMember("FindWindowSW", BindingFlags.InvokeMethod, null, windows, arguments, [byReference], null, null)
            ?? throw new InvalidOperationException("Рабочий стол не найден");

        object document = Read(desktop, "Document");
        object shell = Read(document, "Application");
        shell.GetType().InvokeMember("ShellExecute", BindingFlags.InvokeMethod, null, shell, [target, "", directory, "open", ShowNormal]);
    }

    private static object Read(object source, string property) =>
        source.GetType().InvokeMember(property, BindingFlags.GetProperty, null, source, null)
        ?? throw new InvalidOperationException($"Проводник не отдал {property}");
}

using System;
using System.IO;
using System.Text.Json;

namespace NetFix.Services;

public static class TgWsProxySettingsService
{
    private static string ConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TgWsProxy", "config.json");

    public static int GetPort(int fallback = 1443)
    {
        try
        {
            if (!File.Exists(ConfigPath)) return fallback;
            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
            return doc.RootElement.TryGetProperty("port", out var prop) && prop.TryGetInt32(out int port) && port > 0
                ? port
                : fallback;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"TgWsProxy port read failed: {ex.Message}");
            return fallback;
        }
    }

    public static bool ConfigExists => File.Exists(ConfigPath);

    public static bool GetCheckUpdates() => GetBool("check_updates", fallback: true);

    public static bool SetCheckUpdates(bool value) => SetBool("check_updates", value);

    public static bool GetNoSecure() => GetBool("no_secure", fallback: false);

    public static bool SetNoSecure(bool value) => SetBool("no_secure", value);

    private static bool GetBool(string key, bool fallback)
    {
        try
        {
            if (!File.Exists(ConfigPath)) return fallback;
            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
            return doc.RootElement.TryGetProperty(key, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? prop.GetBoolean()
                : fallback;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"TgWsProxy {key} read failed: {ex.Message}");
            return fallback;
        }
    }

    private static bool SetBool(string key, bool value)
    {
        try
        {
            if (!File.Exists(ConfigPath)) return false;

            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                foreach (var el in doc.RootElement.EnumerateObject())
                {
                    if (el.NameEquals(key)) writer.WriteBoolean(key, value);
                    else el.WriteTo(writer);
                }
                if (!doc.RootElement.TryGetProperty(key, out _)) writer.WriteBoolean(key, value);
                writer.WriteEndObject();
            }

            File.WriteAllBytes(ConfigPath, stream.ToArray());
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"TgWsProxy {key} write failed: {ex.Message}");
            return false;
        }
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "TgWsProxy";
    private const string SingleInstanceMutex = @"Local\TgWsProxy_SingleInstance";

    public static bool IsRunning()
    {
        if (System.Diagnostics.Process.GetProcessesByName("TgWsProxy").Length > 0) return true;
        try
        {
            if (!System.Threading.Mutex.TryOpenExisting(SingleInstanceMutex, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    public static bool RemoveOwnAutostart()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(RunValueName) is null) return false;
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"TgWsProxy autostart removal failed: {ex.Message}");
            return false;
        }
    }
}

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetFix.Models;

namespace NetFix.Services;

public static class SettingsService
{
    private static readonly string AppDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetFix");
    private static readonly string SettingsFile = Path.Combine(AppDir, "settings.json");
    private static readonly string OnboardFile = Path.Combine(AppDir, ".onboarded");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static bool _migrated;

    private static void EnsureMigrated()
    {
        if (_migrated) return;
        _migrated = true;

        try
        {
            var oldDir = AppContext.BaseDirectory;
            var oldSettings = Path.Combine(oldDir, "settings.json");
            var oldOnboard = Path.Combine(oldDir, ".onboarded");

            Directory.CreateDirectory(AppDir);

            if (!File.Exists(SettingsFile) && File.Exists(oldSettings))
                File.Copy(oldSettings, SettingsFile);

            if (!File.Exists(OnboardFile) && File.Exists(oldOnboard))
                File.Copy(oldOnboard, OnboardFile);
        }
        catch { }
    }

    public static AppSettings Load()
    {
        EnsureMigrated();
        if (!File.Exists(SettingsFile)) return new();
        try
        {
            var settings = ReadSettingsFile(SettingsFile) ?? RecoverFromBackup();
            if (settings is { Mode: FixMode.Full, FullModeConfirmed: false }) settings.Mode = FixMode.Fast;
            var notice = ZapretPaths.Reconcile(settings);
            ZapretPaths.Active = settings.ZapretGeneration == ZapretPaths.GenerationV2 ? ZapretPaths.GenerationV2 : ZapretPaths.GenerationV1;
            if (notice is not null) Save(settings);
            return settings;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Settings load failed: {ex.Message}");
            return new();
        }
    }

    private static string BackupFile => SettingsFile + ".bak";

    private static AppSettings? ReadSettingsFile(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOpts);
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine($"Settings file {path} unreadable: {ex.Message}");
            return null;
        }
    }

    private static AppSettings RecoverFromBackup()
    {
        try
        {
            File.Copy(SettingsFile, Path.Combine(AppDir, $"settings.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json"), overwrite: true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Broken settings copy failed: {ex.Message}");
        }
        var restored = File.Exists(BackupFile) ? ReadSettingsFile(BackupFile) : null;
        if (restored is not null) Save(restored);
        return restored ?? new();
    }

    public static bool Save(AppSettings s)
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            var temp = $"{SettingsFile}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(s, JsonOpts));
            if (File.Exists(SettingsFile))
                File.Replace(temp, SettingsFile, BackupFile, ignoreMetadataErrors: true);
            else
                File.Move(temp, SettingsFile);
            return true;
        }
        catch (Exception ex)
        {
            // пустой catch прятал потерю настроек — хотя бы видно в Debug
            System.Diagnostics.Debug.WriteLine($"Settings save failed: {ex.Message}");
            return false;
        }
    }

    public static bool IsOnboarded => File.Exists(OnboardFile);

    public static void MarkOnboarded()
    {
        try { File.WriteAllText(OnboardFile, "1"); }
        catch { }
    }

    public static void ResetOnboarding()
    {
        try { if (File.Exists(OnboardFile)) File.Delete(OnboardFile); }
        catch { }
    }


    public static bool ExportSettings(string filePath)
    {
        try
        {
            var settings = Load();
            var json = JsonSerializer.Serialize(settings, JsonOpts);
            File.WriteAllText(filePath, json);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ImportSettings(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;

            var json = File.ReadAllText(filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);

            if (settings == null) return false;

            return Save(settings);
        }
        catch
        {
            return false;
        }
    }
}

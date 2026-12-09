using System.IO;
using NetFix.Models;

namespace NetFix.Services;

public static class ZapretPaths
{
    public const int GenerationV1 = 1;
    public const int GenerationV2 = 2;
    public const string V2FolderName = "v2";
    public const string RootV1 = @"C:\Zapret";
    public const string RootV2 = @"C:\Zapret\v2";

    public static int Active { get; set; } = GenerationV1;

    private static string? _pendingNotice;
    private static readonly HashSet<string> ShownNotices = [];

    public static string? TakeNotice()
    {
        var notice = _pendingNotice;
        _pendingNotice = null;
        return notice;
    }

    private static void QueueNotice(string notice)
    {
        lock (ShownNotices)
        {
            if (ShownNotices.Add(notice)) _pendingNotice = notice;
        }
    }

    public static string? Reconcile(AppSettings settings)
    {
        string? notice = null;
        bool v1Ready = IsInstalled(GenerationV1);
        bool v2Ready = IsInstalled(GenerationV2);

        if (settings.ZapretGeneration == GenerationV2 && !v2Ready && V2FolderLooksDamaged())
        {
            QueueNotice($"В Zapret 2 не хватает {BinaryNameFor(GenerationV2)}. Скорее всего, его удалил антивирус. Добавьте {RootV1} в исключения антивируса и переустановите Zapret 2: настройки → «Zapret».");
        }
        else if (settings.ZapretGeneration == GenerationV2 && !v2Ready)
        {
            settings.ZapretGeneration = GenerationV1;
            settings.ZapretPath = v1Ready ? ServiceBatFor(GenerationV1) : settings.ZapretPath;
            notice = v1Ready
                ? "Zapret 2 не найден на компьютере, включён Zapret 1. Установить Zapret 2 можно в настройках."
                : "Zapret 2 не найден на компьютере. Установите Zapret в настройках.";
            QueueNotice(notice);
        }
        else if (settings.ZapretGeneration == GenerationV2 && !string.Equals(settings.ZapretPath, ServiceBatFor(GenerationV2), StringComparison.OrdinalIgnoreCase))
        {
            settings.ZapretPath = ServiceBatFor(GenerationV2);
        }
        else if (settings.ZapretGeneration != GenerationV2 && v2Ready && IsInsideV2(settings.ZapretPath ?? ""))
        {
            settings.ZapretGeneration = GenerationV2;
        }
        return notice;
    }

    private static bool V2FolderLooksDamaged() =>
        File.Exists(ServiceBatFor(GenerationV2)) || Directory.Exists(RootV2 + ".old");

    public static string ActiveRoot => RootFor(Active);

    public static string ActiveServiceBat => ServiceBatFor(Active);

    public static bool IsInsideV2(string path) =>
        path.StartsWith(RootV2 + @"\", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.TrimEnd('\\'), RootV2, StringComparison.OrdinalIgnoreCase);

    public static string RootFor(int generation) => generation == GenerationV2 ? RootV2 : RootV1;

    public static string ServiceBatFor(int generation) => Path.Combine(RootFor(generation), "service.bat");

    public static string[] ProcessNamesFor(int generation) => generation == GenerationV2 ? ["winws2"] : ["winws"];

    public static string BinaryNameFor(int generation) => generation == GenerationV2 ? "winws2.exe" : "winws.exe";

    public static string ConfigCacheFileName(int generation) => generation == GenerationV2 ? "zapret_configs_v2.json" : "zapret_configs.json";

    public static bool IsInstalled(int generation) =>
        File.Exists(ServiceBatFor(generation)) && File.Exists(Path.Combine(RootFor(generation), "bin", BinaryNameFor(generation)));

    public static int DetectGeneration(string? serviceBatPath)
    {
        if (string.IsNullOrEmpty(serviceBatPath)) return GenerationV1;
        var dir = Path.GetDirectoryName(serviceBatPath) ?? "";
        return string.Equals(dir.TrimEnd('\\'), RootV2, StringComparison.OrdinalIgnoreCase) ? GenerationV2 : GenerationV1;
    }

    public static int GenerationOfBatFile(string? batPath)
    {
        try
        {
            if (string.IsNullOrEmpty(batPath) || !File.Exists(batPath)) return GenerationV1;
            foreach (var line in File.ReadLines(batPath))
            {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("::") || trimmed.StartsWith("rem ", StringComparison.OrdinalIgnoreCase)) continue;
                if (trimmed.Contains("winws2", StringComparison.OrdinalIgnoreCase)) return GenerationV2;
            }
            return GenerationV1;
        }
        catch (IOException)
        {
            return GenerationV1;
        }
    }

    public static bool IsV2Directory(string path) =>
        string.Equals(Path.GetFileName(path.TrimEnd('\\')), V2FolderName, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetDirectoryName(path.TrimEnd('\\')), RootV1, StringComparison.OrdinalIgnoreCase);
}

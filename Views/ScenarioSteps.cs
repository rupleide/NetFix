using System.Windows.Media;
using NetFix.Models;
using Color = System.Windows.Media.Color;

namespace NetFix.Views;

public static class ScenarioSteps
{
    private static readonly Color Grey = NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA);
    private static readonly Color Green = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private static readonly Color Red = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);

    public static string Caption(ScenarioStepKind kind) => kind switch
    {
        ScenarioStepKind.OpenSite => "открыть сайт",
        ScenarioStepKind.OpenProgram => "открыть программу",
        ScenarioStepKind.StartTgWsProxy => "запустить",
        ScenarioStepKind.StopTgWsProxy => "выключить",
        ScenarioStepKind.StopZapret => "выключить",
        ScenarioStepKind.CloseProcess => "закрыть программу",
        ScenarioStepKind.WatchProcess => "её запуск",
        _ => ""
    };

    public static string IconKey(ScenarioStepKind kind) => kind switch
    {
        ScenarioStepKind.OpenSite => "LucideGlobe",
        ScenarioStepKind.OpenProgram => "LucideLayoutGrid",
        ScenarioStepKind.StartTgWsProxy => "LucidePlay",
        ScenarioStepKind.StopTgWsProxy => "LucidePower",
        ScenarioStepKind.StopZapret => "LucideLayers",
        ScenarioStepKind.CloseProcess => "LucideX",
        _ => "LucideLayoutGrid"
    };

    public static Color Accent(ScenarioStepKind kind) => kind switch
    {
        ScenarioStepKind.StartTgWsProxy => Green,
        ScenarioStepKind.StopTgWsProxy or ScenarioStepKind.StopZapret or ScenarioStepKind.CloseProcess => Red,
        _ => Grey
    };
}

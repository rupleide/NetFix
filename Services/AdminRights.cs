using System.Security.Principal;

namespace NetFix.Services;

public static class AdminRights
{
    public const string NotElevatedAdvice =
        "NetFix запущен без прав администратора. Закройте NetFix и запустите его от имени администратора";

    private static readonly Lazy<bool> _isElevated = new(CheckElevated);

    public static bool IsElevated => _isElevated.Value;

    public static string ZapretStartFailedText => IsElevated
        ? "Zapret не запустился, подробнее в логе"
        : $"Zapret не запустился: {NotElevatedAdvice}";

    private static bool CheckElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"AdminRights: не удалось проверить права: {ex.Message}");
            return false;
        }
    }
}

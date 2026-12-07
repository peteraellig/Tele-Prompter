using System.Reflection;

namespace Teleprompter.Services;

/// <summary>
/// Reads the assembly metadata set in Teleprompter.csproj (Company,
/// Version) back out at runtime — the C# equivalent of VB's
/// My.Application.Info, which isn't available outside VB projects. Feeds
/// the version/company line shown in the page header itself (via the
/// getAppInfo bridge request); the OS window title bars just say
/// "Teleprompter" / "Prompter" and don't repeat it.
/// </summary>
public static class AppInfo
{
    private static readonly Assembly Asm = Assembly.GetExecutingAssembly();

    // The one version number from Prompter3.csproj (the installer reads
    // the same number from the exe).
    public static string Version => Asm.GetName().Version?.ToString() ?? "";

    public static string Company => Asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";
}

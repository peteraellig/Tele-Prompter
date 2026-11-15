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

    // ClickOnce sets this env var to the actually-deployed version at
    // launch — ApplicationVersion plus whatever ApplicationRevision the
    // Publish wizard auto-incremented to, which the compiled-in
    // AssemblyVersion below never reflects (it's a separate, only
    // manually-bumped number). Only set when actually running as an
    // installed ClickOnce app, hence the fallback for local dev builds.
    public static string Version
    {
        get
        {
            var clickOnce = Environment.GetEnvironmentVariable("ClickOnce_CurrentVersion");
            if (!string.IsNullOrEmpty(clickOnce)) return clickOnce;
            return Asm.GetName().Version?.ToString() ?? "";
        }
    }

    public static string Company => Asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";
}

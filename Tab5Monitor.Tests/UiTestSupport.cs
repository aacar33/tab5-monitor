using System.IO;
using FlaUI.Core.AutomationElements;

namespace Tab5Monitor.Tests;

internal static class UiTestSupport
{
    public static AutomationElement? Find(AutomationElement window, string automationId) =>
        window.FindFirstDescendant(condition => condition.ByAutomationId(automationId));

    public static string FindSolutionDirectory() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    public static string FindApplicationExecutable()
    {
        var configuredPath = Environment.GetEnvironmentVariable("TAB5_MONITOR_EXE");
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (File.Exists(configuredPath))
            {
                return configuredPath;
            }

            throw new FileNotFoundException("TAB5_MONITOR_EXE does not point to an existing application.", configuredPath);
        }

        var solutionDirectory = FindSolutionDirectory();

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var candidate = Path.Combine(
                solutionDirectory,
                "Tab5Monitor",
                "bin",
                configuration,
                "net8.0-windows",
                "Tab5Monitor.exe");

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "Build Tab5Monitor first, or set TAB5_MONITOR_EXE to the application executable.");
    }
}

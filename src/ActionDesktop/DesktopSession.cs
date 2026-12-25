using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;

namespace ActionDesktop;

public sealed class DesktopSession : IDisposable
{
    public required UIA3Automation Automation { get; init; }
    public Application? Application { get; init; }
    public Process? Process { get; init; }
    public bool OwnsProcess { get; init; }
    public Window? MainWindow { get; set; }

    public static string StateKey(string? desktopKey)
    {
        if (string.IsNullOrWhiteSpace(desktopKey) ||
            string.Equals(desktopKey, "default", StringComparison.OrdinalIgnoreCase))
        {
            return "desktop:default";
        }

        return desktopKey.StartsWith("desktop:", StringComparison.OrdinalIgnoreCase)
            ? desktopKey
            : $"desktop:{desktopKey}";
    }

    public void Dispose()
    {
        try
        {
            if (OwnsProcess)
            {
                Application?.Close();
                if (Process is { HasExited: false })
                {
                    Process.Kill(entireProcessTree: true);
                }
            }
        }
        catch
        {
        }

        Automation.Dispose();
        Application?.Dispose();
    }
}

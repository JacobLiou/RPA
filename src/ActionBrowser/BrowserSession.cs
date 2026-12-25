using Microsoft.Playwright;

namespace ActionBrowser;

public sealed class BrowserSession : IAsyncDisposable
{
    public required IPlaywright Playwright { get; init; }
    public required IBrowser Browser { get; init; }
    public required IBrowserContext Context { get; init; }
    public required IPage Page { get; set; }

    public static string StateKey(string? browserKey)
    {
        if (string.IsNullOrWhiteSpace(browserKey) ||
            string.Equals(browserKey, "default", StringComparison.OrdinalIgnoreCase))
        {
            return "browser:default";
        }

        return browserKey.StartsWith("browser:", StringComparison.OrdinalIgnoreCase)
            ? browserKey
            : $"browser:{browserKey}";
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Context.CloseAsync();
        }
        catch
        {
            // Closing a crashed context should not fail the flow dispose path.
        }

        try
        {
            await Browser.CloseAsync();
        }
        catch
        {
        }

        Playwright.Dispose();
    }
}

using System.Text.Json;
using ActionSdk;
using Microsoft.Playwright;

namespace ActionBrowser;

internal static class BrowserActionSupport
{
    public static BrowserSession RequireSession(ActionRequest request)
    {
        var key = BrowserSession.StateKey(ReadString(request, "browserKey"));
        if (request.SharedState.TryGetValue(key, out var value) && value is BrowserSession session)
        {
            return session;
        }

        throw new BrowserActionException("BROWSER_NOT_OPEN", $"Browser session '{key}' is not open.");
    }

    public static string? ReadString(ActionRequest request, string name)
    {
        return request.Inputs.TryGetValue(name, out var value) ? SecretValue.RevealOrString(value) : null;
    }

    public static ILocator Locate(IPage page, BrowserSelector selector)
    {
        if (!string.IsNullOrWhiteSpace(selector.Frame))
        {
            return LocateIn(page.FrameLocator(selector.Frame), selector);
        }

        return LocateIn(page, selector);
    }

    public static async Task WaitAsync(ILocator locator, BrowserSelector selector, int fallbackTimeoutMs)
    {
        var timeout = selector.TimeoutMs ?? fallbackTimeoutMs;
        await locator.First.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Visible,
            Timeout = Math.Max(1, timeout)
        });
    }

    public static async Task<ActionResult> FailFromAsync(
        ActionRequest request,
        BrowserSession? session,
        BrowserSelector? selector,
        string errorCode,
        string errorMessage)
    {
        var diagnostics = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (selector is not null)
        {
            diagnostics["selector"] = selector.Describe();
        }

        if (session is not null)
        {
            diagnostics["location"] = session.Page.Url;
            var screenshot = await TryScreenshotAsync(session.Page, request.StepId);
            if (screenshot is not null)
            {
                diagnostics["screenshotPath"] = screenshot;
            }
        }

        return ActionResult.Fail(errorCode, errorMessage, diagnostics);
    }

    public static async Task<string?> TryScreenshotAsync(IPage page, string stepId)
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "rpa-browser-diagnostics");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"{stepId}-{Guid.NewGuid():N}.png");
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true });
            return path;
        }
        catch
        {
            return null;
        }
    }

    public static string ResolveUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp ||
             absolute.Scheme == Uri.UriSchemeHttps ||
             absolute.Scheme == Uri.UriSchemeFile))
        {
            return absolute.AbsoluteUri;
        }

        var fullPath = Path.GetFullPath(url);
        if (File.Exists(fullPath))
        {
            return new Uri(fullPath).AbsoluteUri;
        }

        return url;
    }

    private static ILocator LocateIn(IPage page, BrowserSelector selector) => selector.By.ToLowerInvariant() switch
    {
        "xpath" => page.Locator(selector.Value.StartsWith("xpath=", StringComparison.OrdinalIgnoreCase)
            ? selector.Value
            : $"xpath={selector.Value}"),
        "text" => page.GetByText(selector.Value),
        "testid" => page.GetByTestId(selector.Value),
        "role" => page.GetByRole(ParseRole(selector.Value), new PageGetByRoleOptions { Name = selector.Name }),
        _ => page.Locator(selector.Value)
    };

    private static ILocator LocateIn(IFrameLocator frame, BrowserSelector selector) => selector.By.ToLowerInvariant() switch
    {
        "xpath" => frame.Locator(selector.Value.StartsWith("xpath=", StringComparison.OrdinalIgnoreCase)
            ? selector.Value
            : $"xpath={selector.Value}"),
        "text" => frame.GetByText(selector.Value),
        "testid" => frame.GetByTestId(selector.Value),
        "role" => frame.GetByRole(ParseRole(selector.Value), new FrameLocatorGetByRoleOptions { Name = selector.Name }),
        _ => frame.Locator(selector.Value)
    };

    private static AriaRole ParseRole(string value)
    {
        return Enum.TryParse<AriaRole>(value, ignoreCase: true, out var role) ? role : AriaRole.Button;
    }
}

internal sealed class BrowserActionException : Exception
{
    public BrowserActionException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

public abstract class BrowserUiAction : IActionHandler
{
    public abstract string Name { get; }
    public abstract ActionMetadata Metadata { get; }

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        BrowserSession? session = null;
        BrowserSelector? selector = null;
        try
        {
            session = BrowserActionSupport.RequireSession(request);
            return await ExecuteCoreAsync(request, session, parsed => selector = parsed, cancellationToken);
        }
        catch (BrowserActionException ex)
        {
            return await BrowserActionSupport.FailFromAsync(request, session, selector, ex.ErrorCode, ex.Message);
        }
        catch (TimeoutException ex)
        {
            return await BrowserActionSupport.FailFromAsync(
                request,
                session,
                selector,
                "ELEMENT_NOT_FOUND",
                ex.Message);
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
        {
            return await BrowserActionSupport.FailFromAsync(
                request,
                session,
                selector,
                "ELEMENT_NOT_FOUND",
                ex.Message);
        }
        catch (Exception ex)
        {
            return await BrowserActionSupport.FailFromAsync(
                request,
                session,
                selector,
                "ACTION_FAILED",
                ex.Message);
        }
    }

    protected abstract Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken);

    protected static BrowserSelector RequireSelector(ActionRequest request, Action<BrowserSelector> captureSelector)
    {
        if (!request.Inputs.TryGetValue("selector", out var raw) || raw is null)
        {
            throw new BrowserActionException("ARG_MISSING", "selector is required.");
        }

        var selector = BrowserSelector.Parse(raw);
        if (string.IsNullOrWhiteSpace(selector.Value))
        {
            throw new BrowserActionException("ARG_MISSING", "selector.value is required.");
        }

        captureSelector(selector);
        return selector;
    }
}

[RpaAction("BrowserOpen")]
public sealed class BrowserOpenAction : IActionHandler
{
    public string Name => "BrowserOpen";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Open Browser",
        Description = "Launch a browser session into SharedState.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "headless", Type = "bool", Required = false },
            new ActionParameterDefinition { Name = "channel", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = true }]
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var key = BrowserSession.StateKey(BrowserActionSupport.ReadString(request, "browserKey"));
        if (request.SharedState.TryGetValue(key, out var existing) && existing is BrowserSession previous)
        {
            await previous.DisposeAsync();
            request.SharedState.Remove(key);
        }

        var headless = true;
        if (request.Inputs.TryGetValue("headless", out var headlessValue) && headlessValue is not null)
        {
            headless = Convert.ToBoolean(headlessValue.ToString());
        }

        var channel = BrowserActionSupport.ReadString(request, "channel");
        if (string.IsNullOrWhiteSpace(channel))
        {
            channel = "msedge";
        }

        try
        {
            var playwright = await Playwright.CreateAsync();
            var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = headless,
                Channel = channel
            });
            var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            request.SharedState[key] = new BrowserSession
            {
                Playwright = playwright,
                Browser = browser,
                Context = context,
                Page = page
            };

            return ActionResult.Ok(new Dictionary<string, object?> { ["browserKey"] = key });
        }
        catch (Exception ex)
        {
            return ActionResult.Fail("BROWSER_OPEN_FAILED", ex.Message);
        }
    }
}

[RpaAction("BrowserClose")]
public sealed class BrowserCloseAction : IActionHandler
{
    public string Name => "BrowserClose";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Close Browser",
        Description = "Close the current browser session.",
        Inputs = [new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }],
        Outputs = []
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var key = BrowserSession.StateKey(BrowserActionSupport.ReadString(request, "browserKey"));
        if (request.SharedState.TryGetValue(key, out var value) && value is BrowserSession session)
        {
            await session.DisposeAsync();
            request.SharedState.Remove(key);
        }

        return ActionResult.Ok();
    }
}

[RpaAction("WebNavigate")]
public sealed class WebNavigateAction : BrowserUiAction
{
    public override string Name => "WebNavigate";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Navigate",
        Description = "Open a URL or local HTML file.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "url", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "url", Type = "string", Required = true }]
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = captureSelector;
        _ = cancellationToken;
        var url = BrowserActionSupport.ReadString(request, "url");
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new BrowserActionException("ARG_MISSING", "url is required.");
        }

        var resolved = BrowserActionSupport.ResolveUrl(url);
        try
        {
            await session.Page.GotoAsync(resolved, new PageGotoOptions { Timeout = request.TimeoutMs });
        }
        catch (Exception ex)
        {
            throw new BrowserActionException("NAVIGATION_FAILED", ex.Message);
        }

        return ActionResult.Ok(new Dictionary<string, object?> { ["url"] = session.Page.Url });
    }
}

[RpaAction("WebClick")]
public sealed class WebClickAction : BrowserUiAction
{
    public override string Name => "WebClick";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Click",
        Description = "Click a page element.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        await locator.First.ClickAsync(new LocatorClickOptions { Timeout = selector.TimeoutMs ?? request.TimeoutMs });
        return ActionResult.Ok();
    }
}

[RpaAction("WebType")]
public sealed class WebTypeAction : BrowserUiAction
{
    public override string Name => "WebType";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Type",
        Description = "Fill text into an input.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "text", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        if (!request.Inputs.TryGetValue("text", out var textValue))
        {
            throw new BrowserActionException("ARG_MISSING", "text is required.");
        }

        var text = SecretValue.RevealOrString(textValue) ?? string.Empty;
        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        await locator.First.FillAsync(text, new LocatorFillOptions { Timeout = selector.TimeoutMs ?? request.TimeoutMs });
        return ActionResult.Ok();
    }
}

[RpaAction("WebPressKey")]
public sealed class WebPressKeyAction : BrowserUiAction
{
    public override string Name => "WebPressKey";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Press Key",
        Description = "Press a keyboard key on a located element.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "key", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        var key = BrowserActionSupport.ReadString(request, "key") ?? "Enter";
        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        await locator.First.PressAsync(key, new LocatorPressOptions { Timeout = selector.TimeoutMs ?? request.TimeoutMs });
        return ActionResult.Ok();
    }
}

[RpaAction("WebSelect")]
public sealed class WebSelectAction : BrowserUiAction
{
    public override string Name => "WebSelect";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Select",
        Description = "Select an option in a dropdown.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "value", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        var value = BrowserActionSupport.ReadString(request, "value");
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BrowserActionException("ARG_MISSING", "value is required.");
        }

        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        await locator.First.SelectOptionAsync(value, new LocatorSelectOptionOptions
        {
            Timeout = selector.TimeoutMs ?? request.TimeoutMs
        });
        return ActionResult.Ok();
    }
}

[RpaAction("WebWaitFor")]
public sealed class WebWaitForAction : BrowserUiAction
{
    public override string Name => "WebWaitFor";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Wait For Element",
        Description = "Wait until an element is visible.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        return ActionResult.Ok();
    }
}

[RpaAction("WebGetText")]
public sealed class WebGetTextAction : BrowserUiAction
{
    public override string Name => "WebGetText";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Get Text",
        Description = "Read visible text from an element.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "text", Type = "string", Required = true }]
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        var text = await locator.First.InnerTextAsync();
        return ActionResult.Ok(new Dictionary<string, object?> { ["text"] = text });
    }
}

[RpaAction("WebExtractTable")]
public sealed class WebExtractTableAction : BrowserUiAction
{
    public override string Name => "WebExtractTable";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Extract Table",
        Description = "Extract an HTML table into row dictionaries.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "rows", Type = "object", Required = true }]
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var selector = RequireSelector(request, captureSelector);
        var locator = BrowserActionSupport.Locate(session.Page, selector);
        await BrowserActionSupport.WaitAsync(locator, selector, request.TimeoutMs);
        var json = await locator.First.EvaluateAsync<string>(@"table => {
            const headerCells = [...table.querySelectorAll('thead th')];
            const headers = (headerCells.length ? headerCells : [...table.querySelectorAll('tr:first-child th, tr:first-child td')])
                .map((cell, index) => (cell.textContent || '').trim() || ('col' + index));
            const bodyRows = table.tBodies.length
                ? [...table.tBodies[0].rows]
                : [...table.rows].slice(headerCells.length ? 0 : 1);
            return JSON.stringify(bodyRows.map(row => {
                const item = {};
                [...row.cells].forEach((cell, index) => {
                    item[headers[index] || ('col' + index)] = (cell.textContent || '').trim();
                });
                return item;
            }));
        }");
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
        var payload = document.RootElement.Clone();

        var normalized = new List<object?>();
        if (payload.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in payload.EnumerateArray())
            {
                var item = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                if (row.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in row.EnumerateObject())
                    {
                        item[property.Name] = property.Value.ToString();
                    }
                }

                normalized.Add(item);
            }
        }

        return ActionResult.Ok(new Dictionary<string, object?> { ["rows"] = normalized });
    }
}

[RpaAction("WebScreenshot")]
public sealed class WebScreenshotAction : BrowserUiAction
{
    public override string Name => "WebScreenshot";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Screenshot",
        Description = "Capture the current page.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "browserKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }]
    };

    protected override async Task<ActionResult> ExecuteCoreAsync(
        ActionRequest request,
        BrowserSession session,
        Action<BrowserSelector> captureSelector,
        CancellationToken cancellationToken)
    {
        _ = captureSelector;
        _ = cancellationToken;
        var path = BrowserActionSupport.ReadString(request, "path");
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(Path.GetTempPath(), "rpa-browser-diagnostics", $"{request.StepId}-{Guid.NewGuid():N}.png");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await session.Page.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true });
        return ActionResult.Ok(new Dictionary<string, object?> { ["path"] = Path.GetFullPath(path) });
    }
}

using System.Diagnostics;
using ActionSdk;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Application = FlaUI.Core.Application;

namespace ActionDesktop;

internal sealed class DesktopActionException : Exception
{
    public DesktopActionException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

internal static class DesktopActionSupport
{
    public static string? ReadString(ActionRequest request, string name)
    {
        return request.Inputs.TryGetValue(name, out var value) ? SecretValue.RevealOrString(value) : null;
    }

    public static DesktopSession RequireSession(ActionRequest request)
    {
        var key = DesktopSession.StateKey(ReadString(request, "desktopKey"));
        if (request.SharedState.TryGetValue(key, out var value) && value is DesktopSession session)
        {
            return session;
        }

        throw new DesktopActionException("DESKTOP_NOT_ATTACHED", $"Desktop session '{key}' is not open.");
    }

    public static Window WaitForWindow(DesktopSession session, DesktopSelector selector, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1, timeoutMs));
        Exception? last = null;
        while (DateTime.UtcNow <= deadline)
        {
            try
            {
                var window = FindWindow(session, selector);
                if (window is not null)
                {
                    session.MainWindow = window;
                    return window;
                }
            }
            catch (Exception ex)
            {
                last = ex;
            }

            Thread.Sleep(150);
        }

        throw new DesktopActionException(
            "WINDOW_NOT_FOUND",
            last?.Message ?? $"Window was not found for {selector.Describe()}.");
    }

    public static AutomationElement WaitForElement(DesktopSession session, DesktopSelector selector, int fallbackTimeoutMs)
    {
        var timeout = selector.TimeoutMs ?? fallbackTimeoutMs;
        var window = WaitForWindow(session, selector, timeout);
        if (selector.Path.Count == 0)
        {
            return window;
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1, timeout));
        while (DateTime.UtcNow <= deadline)
        {
            var current = (AutomationElement)window;
            var found = true;
            foreach (var node in selector.Path)
            {
                var next = FindChild(current, node);
                if (next is null)
                {
                    found = false;
                    break;
                }

                current = next;
            }

            if (found)
            {
                return current;
            }

            Thread.Sleep(150);
        }

        throw new DesktopActionException("ELEMENT_NOT_FOUND", $"Element was not found for {selector.Describe()}.");
    }

    public static ActionResult FailFrom(
        ActionRequest request,
        DesktopSession? session,
        DesktopSelector? selector,
        string errorCode,
        string errorMessage)
    {
        var diagnostics = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (selector is not null)
        {
            diagnostics["selector"] = selector.Describe();
        }

        if (session?.MainWindow is not null)
        {
            diagnostics["location"] = session.MainWindow.Title;
            var screenshot = TryScreenshot(session.MainWindow, request.StepId);
            if (screenshot is not null)
            {
                diagnostics["screenshotPath"] = screenshot;
            }
        }
        else if (session?.Process is not null)
        {
            diagnostics["location"] = session.Process.ProcessName;
        }

        return ActionResult.Fail(errorCode, errorMessage, diagnostics);
    }

    public static string? TryScreenshot(AutomationElement element, string stepId)
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "rpa-desktop-diagnostics");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"{stepId}-{Guid.NewGuid():N}.png");
            Capture.Element(element).ToFile(path);
            return path;
        }
        catch
        {
            return null;
        }
    }

    public static string ResolvePath(string path)
    {
        return Path.GetFullPath(path);
    }

    private static Window? FindWindow(DesktopSession session, DesktopSelector selector)
    {
        if (session.Application is not null)
        {
            try
            {
                var main = session.Application.GetMainWindow(session.Automation, TimeSpan.FromMilliseconds(400));
                if (main is not null && WindowMatches(main, session, selector))
                {
                    return main;
                }
            }
            catch
            {
            }
        }

        var processId = session.Process?.Id;
        var desktop = session.Automation.GetDesktop();
        foreach (var child in desktop.FindAllChildren())
        {
            if (child.ControlType != ControlType.Window)
            {
                continue;
            }

            var window = child.AsWindow();
            if (processId is not null && window.Properties.ProcessId.ValueOrDefault != processId)
            {
                continue;
            }

            if (WindowMatches(window, session, selector))
            {
                return window;
            }
        }

        return null;
    }

    private static bool WindowMatches(Window window, DesktopSession session, DesktopSelector selector)
    {
        if (!DesktopSelector.MatchesWildcard(selector.WindowTitle, window.Title))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(selector.ProcessName))
        {
            return true;
        }

        var processName = session.Process?.ProcessName;
        if (string.IsNullOrWhiteSpace(processName))
        {
            try
            {
                processName = Process.GetProcessById(window.Properties.ProcessId.Value).ProcessName;
            }
            catch
            {
                return false;
            }
        }

        return string.Equals(
            processName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase),
            selector.ProcessName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase),
            StringComparison.OrdinalIgnoreCase);
    }

    private static AutomationElement? FindChild(AutomationElement parent, DesktopPathNode node)
    {
        var children = parent.FindAllDescendants();
        foreach (var child in children)
        {
            if (!string.IsNullOrWhiteSpace(node.AutomationId) &&
                !string.Equals(child.AutomationId, node.AutomationId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(node.Name) &&
                !string.Equals(child.Name, node.Name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(node.ControlType) &&
                !string.Equals(child.ControlType.ToString(), node.ControlType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return child;
        }

        return null;
    }
}

public abstract class DesktopUiAction : IActionHandler
{
    public abstract string Name { get; }
    public abstract ActionMetadata Metadata { get; }

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        DesktopSession? session = null;
        DesktopSelector? selector = null;
        try
        {
            session = DesktopActionSupport.RequireSession(request);
            return Task.FromResult(ExecuteCore(request, session, parsed => selector = parsed));
        }
        catch (DesktopActionException ex)
        {
            if (session is not null && session.MainWindow is null)
            {
                try
                {
                    DesktopActionSupport.WaitForWindow(session, selector ?? new DesktopSelector(), 500);
                }
                catch
                {
                }
            }

            return Task.FromResult(DesktopActionSupport.FailFrom(request, session, selector, ex.ErrorCode, ex.Message));
        }
        catch (Exception ex)
        {
            return Task.FromResult(DesktopActionSupport.FailFrom(request, session, selector, "ACTION_FAILED", ex.Message));
        }
    }

    protected abstract ActionResult ExecuteCore(
        ActionRequest request,
        DesktopSession session,
        Action<DesktopSelector> captureSelector);

    protected static DesktopSelector RequireSelector(ActionRequest request, Action<DesktopSelector> captureSelector)
    {
        if (!request.Inputs.TryGetValue("selector", out var raw) || raw is null)
        {
            throw new DesktopActionException("ARG_MISSING", "selector is required.");
        }

        var selector = DesktopSelector.Parse(raw);
        captureSelector(selector);
        return selector;
    }
}

[RpaAction("DesktopLaunch")]
public sealed class DesktopLaunchAction : IActionHandler
{
    public string Name => "DesktopLaunch";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Launch Desktop App",
        Description = "Launch a Windows client and attach a desktop session.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "fileName", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "arguments", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = true }]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var fileName = DesktopActionSupport.ReadString(request, "fileName");
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "fileName is required."));
        }

        var path = DesktopActionSupport.ResolvePath(fileName);
        if (!File.Exists(path))
        {
            return Task.FromResult(ActionResult.Fail(
                "FILE_NOT_FOUND",
                $"File '{path}' was not found.",
                new Dictionary<string, object?> { ["location"] = path }));
        }

        var key = DesktopSession.StateKey(DesktopActionSupport.ReadString(request, "desktopKey"));
        if (request.SharedState.TryGetValue(key, out var existing) && existing is DesktopSession previous)
        {
            previous.Dispose();
            request.SharedState.Remove(key);
        }

        try
        {
            var arguments = DesktopActionSupport.ReadString(request, "arguments") ?? string.Empty;
            var application = string.IsNullOrWhiteSpace(arguments)
                ? Application.Launch(path)
                : Application.Launch(path, arguments);
            var automation = new UIA3Automation();
            var process = Process.GetProcessById(application.ProcessId);
            var session = new DesktopSession
            {
                Automation = automation,
                Application = application,
                Process = process,
                OwnsProcess = true
            };
            session.MainWindow = application.GetMainWindow(automation, TimeSpan.FromSeconds(10));
            request.SharedState[key] = session;
            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?> { ["desktopKey"] = key }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionResult.Fail("DESKTOP_LAUNCH_FAILED", ex.Message));
        }
    }
}

[RpaAction("DesktopAttach")]
public sealed class DesktopAttachAction : IActionHandler
{
    public string Name => "DesktopAttach";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Attach Desktop App",
        Description = "Attach to a running Windows client.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "processName", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "title", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = true }]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var processName = DesktopActionSupport.ReadString(request, "processName");
        var title = DesktopActionSupport.ReadString(request, "title");
        if (string.IsNullOrWhiteSpace(processName) && string.IsNullOrWhiteSpace(title))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "processName or title is required."));
        }

        try
        {
            Process? process = null;
            if (!string.IsNullOrWhiteSpace(processName))
            {
                var name = processName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
                process = Process.GetProcessesByName(name).FirstOrDefault();
            }

            if (process is null)
            {
                return Task.FromResult(ActionResult.Fail(
                    "WINDOW_NOT_FOUND",
                    "No matching desktop process was found.",
                    new Dictionary<string, object?> { ["location"] = processName ?? title }));
            }

            var application = Application.Attach(process.Id);
            var automation = new UIA3Automation();
            var session = new DesktopSession
            {
                Automation = automation,
                Application = application,
                Process = process,
                OwnsProcess = false
            };
            session.MainWindow = application.GetMainWindow(automation, TimeSpan.FromSeconds(5));
            if (!string.IsNullOrWhiteSpace(title) &&
                session.MainWindow is not null &&
                !DesktopSelector.MatchesWildcard(title, session.MainWindow.Title))
            {
                session.Dispose();
                return Task.FromResult(ActionResult.Fail(
                    "WINDOW_NOT_FOUND",
                    $"Window title '{session.MainWindow.Title}' did not match '{title}'.",
                    new Dictionary<string, object?> { ["location"] = session.MainWindow.Title }));
            }

            var key = DesktopSession.StateKey(DesktopActionSupport.ReadString(request, "desktopKey"));
            request.SharedState[key] = session;
            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?> { ["desktopKey"] = key }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionResult.Fail("WINDOW_NOT_FOUND", ex.Message));
        }
    }
}

[RpaAction("DesktopWait")]
public sealed class DesktopWaitAction : DesktopUiAction
{
    public override string Name => "DesktopWait";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Wait For Desktop Element",
        Description = "Wait until a desktop window or control is available.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override ActionResult ExecuteCore(
        ActionRequest request,
        DesktopSession session,
        Action<DesktopSelector> captureSelector)
    {
        var selector = RequireSelector(request, captureSelector);
        DesktopActionSupport.WaitForElement(session, selector, request.TimeoutMs);
        return ActionResult.Ok();
    }
}

[RpaAction("DesktopClick")]
public sealed class DesktopClickAction : DesktopUiAction
{
    public override string Name => "DesktopClick";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Desktop Click",
        Description = "Click a desktop control.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override ActionResult ExecuteCore(
        ActionRequest request,
        DesktopSession session,
        Action<DesktopSelector> captureSelector)
    {
        var selector = RequireSelector(request, captureSelector);
        var element = DesktopActionSupport.WaitForElement(session, selector, request.TimeoutMs);
        if (element.Patterns.Invoke.IsSupported)
        {
            element.Patterns.Invoke.Pattern.Invoke();
        }
        else
        {
            element.Click();
        }

        return ActionResult.Ok();
    }
}

[RpaAction("DesktopType")]
public sealed class DesktopTypeAction : DesktopUiAction
{
    public override string Name => "DesktopType";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Desktop Type",
        Description = "Enter text into a desktop control.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "text", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = []
    };

    protected override ActionResult ExecuteCore(
        ActionRequest request,
        DesktopSession session,
        Action<DesktopSelector> captureSelector)
    {
        var selector = RequireSelector(request, captureSelector);
        if (!request.Inputs.TryGetValue("text", out var textValue))
        {
            throw new DesktopActionException("ARG_MISSING", "text is required.");
        }

        var text = SecretValue.RevealOrString(textValue) ?? string.Empty;
        var element = DesktopActionSupport.WaitForElement(session, selector, request.TimeoutMs);
        if (element.Patterns.Value.IsSupported)
        {
            element.Patterns.Value.Pattern.SetValue(text);
        }
        else
        {
            element.Focus();
            element.AsTextBox().Text = text;
        }

        return ActionResult.Ok();
    }
}

[RpaAction("DesktopGetText")]
public sealed class DesktopGetTextAction : DesktopUiAction
{
    public override string Name => "DesktopGetText";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Desktop Get Text",
        Description = "Read text from a desktop control.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "selector", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "text", Type = "string", Required = true }]
    };

    protected override ActionResult ExecuteCore(
        ActionRequest request,
        DesktopSession session,
        Action<DesktopSelector> captureSelector)
    {
        var selector = RequireSelector(request, captureSelector);
        var element = DesktopActionSupport.WaitForElement(session, selector, request.TimeoutMs);
        string text;
        if (element.Patterns.Value.IsSupported)
        {
            text = element.Patterns.Value.Pattern.Value;
        }
        else if (!string.IsNullOrWhiteSpace(element.Name))
        {
            text = element.Name;
        }
        else
        {
            text = element.AsLabel().Text;
        }

        return ActionResult.Ok(new Dictionary<string, object?> { ["text"] = text });
    }
}

[RpaAction("DesktopScreenshot")]
public sealed class DesktopScreenshotAction : DesktopUiAction
{
    public override string Name => "DesktopScreenshot";
    public override ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Desktop Screenshot",
        Description = "Capture the current desktop window.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "desktopKey", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }]
    };

    protected override ActionResult ExecuteCore(
        ActionRequest request,
        DesktopSession session,
        Action<DesktopSelector> captureSelector)
    {
        _ = captureSelector;
        var window = session.MainWindow ?? DesktopActionSupport.WaitForWindow(session, new DesktopSelector
        {
            ProcessName = session.Process?.ProcessName
        }, request.TimeoutMs);

        var path = DesktopActionSupport.ReadString(request, "path");
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(Path.GetTempPath(), "rpa-desktop-diagnostics", $"{request.StepId}-{Guid.NewGuid():N}.png");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        Capture.Element(window).ToFile(path);
        return ActionResult.Ok(new Dictionary<string, object?> { ["path"] = Path.GetFullPath(path) });
    }
}

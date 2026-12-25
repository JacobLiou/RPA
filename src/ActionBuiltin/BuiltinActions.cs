using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using ActionSdk;

namespace ActionBuiltin;

[RpaAction("Delay")]
public sealed class DelayAction : IActionHandler
{
    public string Name => "Delay";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Delay",
        Description = "Wait for a specific duration.",
        Inputs = [new ActionParameterDefinition { Name = "milliseconds", Type = "int", Required = true }],
        Outputs = []
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        if (!request.Inputs.TryGetValue("milliseconds", out var value))
        {
            return ActionResult.Fail("ARG_MISSING", "milliseconds is required.");
        }

        var ms = Convert.ToInt32(value?.ToString());
        await Task.Delay(ms, cancellationToken);
        return ActionResult.Ok();
    }
}

[RpaAction("SetVariable")]
public sealed class SetVariableAction : IActionHandler
{
    public string Name => "SetVariable";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Set Variable",
        Description = "Set a workflow variable (name+value) or emit value via outputs mapping.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "name", Type = "string", Required = false, Description = "Variable name to write directly." },
            new ActionParameterDefinition { Name = "value", Type = "object", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "value", Type = "object", Required = false }]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        request.Inputs.TryGetValue("value", out var value);
        var outputs = new Dictionary<string, object?> { ["value"] = value };

        // 新写法：name + value 直写变量；旧写法仅靠 outputs 映射，name 可省略。
        if (request.Inputs.TryGetValue("name", out var nameValue) &&
            !string.IsNullOrWhiteSpace(nameValue?.ToString()))
        {
            var name = nameValue.ToString()!;
            return Task.FromResult(new ActionResult
            {
                Success = true,
                Outputs = outputs,
                VariableWrites = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    [name] = value
                }
            });
        }

        return Task.FromResult(ActionResult.Ok(outputs));
    }
}

[RpaAction("Break")]
public sealed class BreakAction : IActionHandler
{
    public string Name => "Break";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Break",
        Description = "Break out of the nearest ForEach/While loop.",
        Inputs = [],
        Outputs = []
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = request;
        _ = cancellationToken;
        return Task.FromResult(new ActionResult
        {
            Success = true,
            ControlSignal = FlowControlSignal.Break
        });
    }
}

[RpaAction("Continue")]
public sealed class ContinueAction : IActionHandler
{
    public string Name => "Continue";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Continue",
        Description = "Skip remaining body steps and continue the nearest ForEach/While loop.",
        Inputs = [],
        Outputs = []
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = request;
        _ = cancellationToken;
        return Task.FromResult(new ActionResult
        {
            Success = true,
            ControlSignal = FlowControlSignal.Continue
        });
    }
}

[RpaAction("ReadFile")]
public sealed class ReadFileAction : IActionHandler
{
    public string Name => "ReadFile";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Read File",
        Description = "Read text content from file.",
        Inputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }],
        Outputs = [new ActionParameterDefinition { Name = "content", Type = "string", Required = true }]
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        if (!request.Inputs.TryGetValue("path", out var pathValue) || pathValue is null)
        {
            return ActionResult.Fail("ARG_MISSING", "path is required.");
        }

        var path = pathValue.ToString()!;
        var content = await File.ReadAllTextAsync(path, cancellationToken);
        return ActionResult.Ok(new Dictionary<string, object?> { ["content"] = content });
    }
}

[RpaAction("AssertEquals")]
public sealed class AssertEqualsAction : IActionHandler
{
    public string Name => "AssertEquals";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Assert Equals",
        Description = "Assert expected and actual values are equal.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "expected", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "actual", Type = "object", Required = true }
        ],
        Outputs = []
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        request.Inputs.TryGetValue("expected", out var expected);
        request.Inputs.TryGetValue("actual", out var actual);
        if (!Equals(expected?.ToString(), actual?.ToString()))
        {
            return Task.FromResult(ActionResult.Fail("ASSERT_NOT_EQUAL", $"Expected '{expected}', Actual '{actual}'."));
        }

        return Task.FromResult(ActionResult.Ok());
    }
}

[RpaAction("HttpRequest")]
public sealed class HttpRequestAction : IActionHandler
{
    private static readonly HttpClient HttpClient = new();

    public string Name => "HttpRequest";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Http Request",
        Description = "Send HTTP request and read body.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "url", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "method", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "headers", Type = "object", Required = false },
            new ActionParameterDefinition { Name = "body", Type = "object", Required = false }
        ],
        Outputs =
        [
            new ActionParameterDefinition { Name = "statusCode", Type = "int", Required = true },
            new ActionParameterDefinition { Name = "body", Type = "string", Required = true }
        ]
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        if (!request.Inputs.TryGetValue("url", out var urlValue) || urlValue is null)
        {
            return ActionResult.Fail("ARG_MISSING", "url is required.");
        }

        var url = urlValue.ToString()!;
        var method = request.Inputs.TryGetValue("method", out var methodValue)
            ? methodValue?.ToString() ?? "GET"
            : "GET";

        using var message = new HttpRequestMessage(new HttpMethod(method), url);
        if (request.Inputs.TryGetValue("headers", out var headersValue) &&
            headersValue is IDictionary<string, object?> headers)
        {
            foreach (var header in headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, SecretValue.RevealOrString(header.Value));
            }
        }

        if (request.Inputs.TryGetValue("body", out var bodyValue) && bodyValue is not null)
        {
            if (bodyValue is string str)
            {
                message.Content = new StringContent(str, Encoding.UTF8, "application/json");
            }
            else
            {
                message.Content = JsonContent.Create(bodyValue);
            }
        }

        var response = await HttpClient.SendAsync(message, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        return ActionResult.Ok(new Dictionary<string, object?>
        {
            ["statusCode"] = (int)response.StatusCode,
            ["body"] = responseText
        });
    }
}

[RpaAction("LaunchProcess")]
public sealed class LaunchProcessAction : IActionHandler
{
    public string Name => "LaunchProcess";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Launch Process",
        Description = "Start an external process (e.g. notepad, calc).",
        Inputs =
        [
            new ActionParameterDefinition { Name = "fileName", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "arguments", Type = "string", Required = false },
            new ActionParameterDefinition { Name = "waitForExit", Type = "bool", Required = false, Description = "Wait for the process to exit (default false)." },
            new ActionParameterDefinition { Name = "waitMs", Type = "int", Required = false, Description = "Max wait time if waitForExit is true." }
        ],
        Outputs =
        [
            new ActionParameterDefinition { Name = "exitCode", Type = "int", Required = false },
            new ActionParameterDefinition { Name = "started", Type = "bool", Required = true }
        ]
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        if (!request.Inputs.TryGetValue("fileName", out var fileNameValue) || fileNameValue is null)
        {
            return ActionResult.Fail("ARG_MISSING", "fileName is required.");
        }

        var fileName = fileNameValue.ToString()!;
        var arguments = request.Inputs.TryGetValue("arguments", out var argVal) ? argVal?.ToString() ?? "" : "";
        var waitForExit = request.Inputs.TryGetValue("waitForExit", out var waitVal) && Convert.ToBoolean(waitVal?.ToString());
        var waitMs = request.Inputs.TryGetValue("waitMs", out var waitMsVal) ? Convert.ToInt32(waitMsVal?.ToString()) : 30_000;

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true
        };

        using var process = Process.Start(psi);
        if (process is null)
        {
            return ActionResult.Fail("PROCESS_FAILED", $"Unable to start '{fileName}'.");
        }

        if (waitForExit)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(waitMs);
            await process.WaitForExitAsync(cts.Token);
            return ActionResult.Ok(new Dictionary<string, object?>
            {
                ["started"] = true,
                ["exitCode"] = process.ExitCode
            });
        }

        return ActionResult.Ok(new Dictionary<string, object?> { ["started"] = true });
    }
}

[RpaAction("WriteFile")]
public sealed class WriteFileAction : IActionHandler
{
    public string Name => "WriteFile";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Write File",
        Description = "Write text content to a file.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "content", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "append", Type = "bool", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }]
    };

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        if (!request.Inputs.TryGetValue("path", out var pathValue) || pathValue is null)
        {
            return ActionResult.Fail("ARG_MISSING", "path is required.");
        }

        if (!request.Inputs.TryGetValue("content", out var contentValue))
        {
            return ActionResult.Fail("ARG_MISSING", "content is required.");
        }

        var path = pathValue.ToString()!;
        var content = SerializeWriteContent(contentValue);
        var append = request.Inputs.TryGetValue("append", out var appendVal) && Convert.ToBoolean(appendVal?.ToString());
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (append)
        {
            await File.AppendAllTextAsync(path, content, cancellationToken);
        }
        else
        {
            await File.WriteAllTextAsync(path, content, cancellationToken);
        }

        return ActionResult.Ok(new Dictionary<string, object?> { ["path"] = path });
    }

    private static string SerializeWriteContent(object? contentValue)
    {
        if (contentValue is null or string or SecretString)
        {
            return SecretValue.RevealOrString(contentValue) ?? string.Empty;
        }

        return System.Text.Json.JsonSerializer.Serialize(
            SecretValue.RevealForRuntime(contentValue),
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }
}

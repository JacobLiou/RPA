using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ActionSdk;

public sealed class ActionMetadata
{
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string Description { get; init; }
    public IReadOnlyList<ActionParameterDefinition> Inputs { get; init; } = [];
    public IReadOnlyList<ActionParameterDefinition> Outputs { get; init; } = [];
}

public sealed class ActionParameterDefinition
{
    public required string Name { get; init; }
    public required string Type { get; init; }
    public bool Required { get; init; }
    public string? Description { get; init; }
}

public sealed class ActionRequest
{
    public required string StepId { get; init; }
    public required string StepName { get; init; }
    public int TimeoutMs { get; init; } = 30_000;
    public Dictionary<string, object?> Inputs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object?> Variables { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>跨步骤共享状态（引用传递）。键命名：&lt;领域&gt;:&lt;名称&gt;，如 browser:default</summary>
    public Dictionary<string, object?> SharedState { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public ILogger Logger { get; init; } = NullLogger.Instance;
}

public enum FlowControlSignal
{
    None,
    Break,
    Continue
}

public sealed class ActionResult
{
    public bool Success { get; init; } = true;
    public Dictionary<string, object?> Outputs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>动作成功后由引擎合并进 context.Variables（直写变量机制）。</summary>
    public Dictionary<string, object?>? VariableWrites { get; init; }
    /// <summary>循环控制信号（Break/Continue 动作使用）。</summary>
    public FlowControlSignal ControlSignal { get; init; } = FlowControlSignal.None;
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    /// <summary>失败现场：selector、location、screenshotPath 等。</summary>
    public Dictionary<string, object?> Diagnostics { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public static ActionResult Ok(Dictionary<string, object?>? outputs = null)
    {
        return new ActionResult
        {
            Success = true,
            Outputs = outputs ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
    }

    public static ActionResult Fail(
        string errorCode,
        string errorMessage,
        Dictionary<string, object?>? diagnostics = null)
    {
        return new ActionResult
        {
            Success = false,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage,
            Diagnostics = diagnostics ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
    }
}

public interface IActionHandler
{
    string Name { get; }
    ActionMetadata Metadata { get; }
    Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken);
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RpaActionAttribute : Attribute
{
    public RpaActionAttribute(string name)
    {
        Name = name;
    }

    public string Name { get; }
}

public sealed class ActionRegistry
{
    private readonly ConcurrentDictionary<string, IActionHandler> _handlers =
        new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<IActionHandler> Handlers => _handlers.Values;

    public void Register(IActionHandler handler)
    {
        if (!_handlers.TryAdd(handler.Name, handler))
        {
            throw new InvalidOperationException($"Action '{handler.Name}' already exists.");
        }
    }

    public void RegisterFromAssembly(Assembly assembly, Func<Type, object?>? activator = null)
    {
        activator ??= Activator.CreateInstance;
        var actionTypes = assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(IActionHandler).IsAssignableFrom(t));

        foreach (var type in actionTypes)
        {
            var instance = activator(type) as IActionHandler;
            if (instance is null)
            {
                continue;
            }

            Register(instance);
        }
    }

    public IActionHandler Resolve(string name)
    {
        if (_handlers.TryGetValue(name, out var handler))
        {
            return handler;
        }

        throw new KeyNotFoundException($"Action '{name}' was not found.");
    }
}

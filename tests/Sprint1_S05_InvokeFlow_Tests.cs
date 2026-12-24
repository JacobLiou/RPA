using System.Text.Json.Nodes;
using ActionBuiltin;
using ActionSdk;
using FlowEngine;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Tests;

public sealed class Sprint1_S05_InvokeFlow_Tests
{
    [Fact]
    public async Task InvokeFlow_InjectsVariables_AndMapsOutputsBack()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var flows = CreateParentChildCatalog();
        var context = new FlowExecutionContext
        {
            FlowLoader = (path, _) => Task.FromResult(Clone(flows[path]))
        };
        context.Variables["AdminUser"] = "Ada";

        var parent = new FlowDefinition
        {
            FlowId = "parent",
            Name = "parent",
            SourcePath = Path.Combine(Path.GetTempPath(), "parent.json"),
            Steps =
            [
                new FlowStep
                {
                    Id = "invoke",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child.json"),
                        ["variables"] = JsonNode.Parse("""{"UserName":"{{AdminUser}}"}""")
                    },
                    Outputs = new Dictionary<string, string> { ["Greeting"] = "FinalGreeting" }
                }
            ]
        };

        var result = await runner.RunAsync(parent, context);

        Assert.True(result.Success);
        Assert.Equal("Hello, Ada", context.Variables["FinalGreeting"]?.ToString());
    }

    [Fact]
    public async Task InvokeFlow_VariableIsolation_ChildWriteDoesNotLeak()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var child = new FlowDefinition
        {
            FlowId = "child",
            Name = "child",
            SourcePath = Path.Combine(Path.GetTempPath(), "child.json"),
            Variables = new Dictionary<string, JsonNode?> { ["SharedName"] = JsonValue.Create("child-default") },
            Steps =
            [
                new FlowStep
                {
                    Id = "overwrite",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["name"] = JsonValue.Create("SharedName"),
                        ["value"] = JsonValue.Create("from-child")
                    }
                }
            ]
        };

        var context = new FlowExecutionContext
        {
            FlowLoader = (_, _) => Task.FromResult(Clone(child))
        };
        context.Variables["SharedName"] = "from-parent";

        var parent = new FlowDefinition
        {
            FlowId = "parent",
            Name = "parent",
            SourcePath = Path.Combine(Path.GetTempPath(), "parent.json"),
            Steps =
            [
                new FlowStep
                {
                    Id = "invoke",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child.json")
                    }
                }
            ]
        };

        var result = await runner.RunAsync(parent, context);
        Assert.True(result.Success);
        Assert.Equal("from-parent", context.Variables["SharedName"]?.ToString());
    }

    [Fact]
    public async Task InvokeFlow_SharedState_IsSharedWithChild()
    {
        var registry = CreateRegistry();
        registry.Register(new SharedStateWriteAction());
        registry.Register(new SharedStateReadAction());
        var runner = new FlowRunner(registry);

        var child = new FlowDefinition
        {
            FlowId = "child",
            Name = "child",
            SourcePath = Path.Combine(Path.GetTempPath(), "child.json"),
            Steps =
            [
                new FlowStep
                {
                    Id = "read",
                    Type = "CallMethod",
                    Action = "SharedStateRead",
                    Outputs = new Dictionary<string, string> { ["value"] = "Seen" }
                }
            ]
        };

        var context = new FlowExecutionContext
        {
            FlowLoader = (_, _) => Task.FromResult(Clone(child))
        };

        var parent = new FlowDefinition
        {
            FlowId = "parent",
            Name = "parent",
            SourcePath = Path.Combine(Path.GetTempPath(), "parent.json"),
            Steps =
            [
                new FlowStep { Id = "write", Type = "CallMethod", Action = "SharedStateWrite" },
                new FlowStep
                {
                    Id = "invoke",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child.json")
                    },
                    Outputs = new Dictionary<string, string> { ["Seen"] = "ChildSeen" }
                }
            ]
        };

        var result = await runner.RunAsync(parent, context);
        Assert.True(result.Success);
        Assert.Equal("hello-shared", context.Variables["ChildSeen"]?.ToString());
    }

    [Fact]
    public async Task InvokeFlow_ChildFailure_PropagatesAsSubflowFailed()
    {
        var registry = CreateRegistry();
        registry.Register(new AlwaysFailAction());
        var runner = new FlowRunner(registry);

        var child = new FlowDefinition
        {
            FlowId = "child",
            Name = "child-fail",
            SourcePath = Path.Combine(Path.GetTempPath(), "child.json"),
            Steps =
            [
                new FlowStep
                {
                    Id = "boom",
                    Type = "CallMethod",
                    Action = "AlwaysFailAction",
                    OnError = OnErrorStrategy.Stop
                }
            ]
        };

        var context = new FlowExecutionContext
        {
            FlowLoader = (_, _) => Task.FromResult(Clone(child))
        };

        var parent = new FlowDefinition
        {
            FlowId = "parent",
            Name = "parent",
            SourcePath = Path.Combine(Path.GetTempPath(), "parent.json"),
            Steps =
            [
                new FlowStep
                {
                    Id = "invoke",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child.json")
                    },
                    OnError = OnErrorStrategy.Stop
                }
            ]
        };

        var result = await runner.RunAsync(parent, context);
        Assert.False(result.Success);
        var invoke = Assert.Single(result.Steps, s => s.StepId == "invoke");
        Assert.Equal(ErrorCodes.SubflowFailed, invoke.ErrorCode);
        Assert.Contains("boom", invoke.ErrorMessage ?? string.Empty);
    }

    [Fact]
    public async Task InvokeFlow_WithoutLoader_FailsWithLoaderNotConfigured()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext(); // no FlowLoader

        var parent = new FlowDefinition
        {
            FlowId = "parent",
            Name = "parent",
            Steps =
            [
                new FlowStep
                {
                    Id = "invoke",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child.json")
                    }
                }
            ]
        };

        var result = await runner.RunAsync(parent, context);
        Assert.False(result.Success);
        Assert.Equal(ErrorCodes.FlowLoaderNotConfigured, result.Steps[0].ErrorCode);
    }

    [Fact]
    public async Task InvokeFlow_MaxDepth_IsEnforced()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);

        FlowDefinition MakeRecursive(string id) => new()
        {
            FlowId = id,
            Name = id,
            SourcePath = Path.Combine(Path.GetTempPath(), $"{id}.json"),
            Steps =
            [
                new FlowStep
                {
                    Id = "invoke_self",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("self.json")
                    },
                    OnError = OnErrorStrategy.Stop
                }
            ]
        };

        var context = new FlowExecutionContext
        {
            FlowLoader = (_, _) => Task.FromResult(MakeRecursive("self"))
        };

        var result = await runner.RunAsync(MakeRecursive("root"), context);
        Assert.False(result.Success);
        Assert.Contains(result.Steps, s => s.ErrorCode == ErrorCodes.FlowMaxDepth);
    }

    private static ActionRegistry CreateRegistry()
    {
        var registry = new ActionRegistry();
        registry.RegisterFromAssembly(typeof(SetVariableAction).Assembly);
        return registry;
    }

    private static Dictionary<string, FlowDefinition> CreateParentChildCatalog()
    {
        var child = new FlowDefinition
        {
            FlowId = "child",
            Name = "child",
            SourcePath = Path.Combine(Path.GetTempPath(), "child.json"),
            Variables = new Dictionary<string, JsonNode?>
            {
                ["UserName"] = JsonValue.Create("guest")
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "greet",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["name"] = JsonValue.Create("Greeting"),
                        ["value"] = JsonValue.Create("= \"Hello, \" + UserName")
                    }
                }
            ]
        };

        return new Dictionary<string, FlowDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.GetFullPath(Path.Combine(Path.GetTempPath(), "child.json"))] = child,
            ["child.json"] = child
        };
    }

    private static FlowDefinition Clone(FlowDefinition source)
    {
        // 浅拷贝足够：测试里 steps 只读执行
        return new FlowDefinition
        {
            FlowId = source.FlowId,
            Name = source.Name,
            Version = source.Version,
            SourcePath = source.SourcePath,
            Variables = new Dictionary<string, JsonNode?>(source.Variables, StringComparer.OrdinalIgnoreCase),
            Steps = source.Steps
        };
    }

    private sealed class SharedStateWriteAction : IActionHandler
    {
        public string Name => "SharedStateWrite";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            request.SharedState["demo:token"] = "hello-shared";
            return Task.FromResult(ActionResult.Ok());
        }
    }

    private sealed class SharedStateReadAction : IActionHandler
    {
        public string Name => "SharedStateRead";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            request.SharedState.TryGetValue("demo:token", out var value);
            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?> { ["value"] = value }));
        }
    }

    private sealed class AlwaysFailAction : IActionHandler
    {
        public string Name => "AlwaysFailAction";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
            => Task.FromResult(ActionResult.Fail("FAIL", "always"));
    }
}

using System.Text.Json.Nodes;
using ActionBuiltin;
using ActionSdk;
using FlowEngine;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Tests;

public sealed class Sprint1_S04_Loop_Tests
{
    [Fact]
    public async Task SetVariable_WithName_WritesVariableDirectly()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Count"] = 2;

        var flow = new FlowDefinition
        {
            FlowId = "set_direct",
            Name = "set direct",
            Steps =
            [
                new FlowStep
                {
                    Id = "s1",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["name"] = JsonValue.Create("Count"),
                        ["value"] = JsonValue.Create("=Count + 1")
                    }
                },
                new FlowStep
                {
                    Id = "s2",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["name"] = JsonValue.Create("Msg"),
                        ["value"] = JsonValue.Create("=toString(Count)")
                    }
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal(3, Convert.ToInt32(context.Variables["Count"]));
        Assert.Equal("3", context.Variables["Msg"]?.ToString());
    }

    [Fact]
    public async Task SetVariable_LegacyOutputsMapping_StillWorks()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "set_legacy",
            Name = "set legacy",
            Steps =
            [
                new FlowStep
                {
                    Id = "s1",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["value"] = JsonValue.Create("legacy")
                    },
                    Outputs = new Dictionary<string, string> { ["value"] = "Result" }
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal("legacy", context.Variables["Result"]);
    }

    [Fact]
    public async Task ForEach_IndexName_EmitsZeroBasedIndexes()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "foreach_index",
            Name = "foreach index",
            Steps =
            [
                new FlowStep
                {
                    Id = "loop",
                    Type = "ForEach",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["items"] = new JsonArray("a", "b", "c"),
                        ["itemName"] = JsonValue.Create("Item"),
                        ["indexName"] = JsonValue.Create("Idx")
                    },
                    BodySteps =
                    [
                        new FlowStep
                        {
                            Id = "body",
                            Type = "CallMethod",
                            Action = "SetVariable",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["name"] = JsonValue.Create("LastIdx"),
                                ["value"] = JsonValue.Create("=Idx")
                            }
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal(2, Convert.ToInt32(context.Variables["LastIdx"]));
    }

    [Fact]
    public async Task Break_ExitsForEachEarly()
    {
        var registry = CreateRegistry();
        registry.Register(new CounterAction());
        CounterAction.Count = 0;
        var runner = new FlowRunner(registry);

        var flow = new FlowDefinition
        {
            FlowId = "break_foreach",
            Name = "break foreach",
            Steps =
            [
                new FlowStep
                {
                    Id = "loop",
                    Type = "ForEach",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["items"] = new JsonArray(1, 2, 3, 4),
                        ["itemName"] = JsonValue.Create("N")
                    },
                    BodySteps =
                    [
                        new FlowStep { Id = "count", Type = "CallMethod", Action = "CounterAction" },
                        new FlowStep
                        {
                            Id = "maybe_break",
                            Type = "If",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["condition"] = JsonValue.Create("N == 2")
                            },
                            ThenSteps =
                            [
                                new FlowStep { Id = "brk", Type = "CallMethod", Action = "Break" }
                            ]
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow);
        Assert.True(result.Success);
        Assert.Equal(2, CounterAction.Count); // items 1 and 2 only
    }

    [Fact]
    public async Task Continue_SkipsRemainingBodySteps()
    {
        var registry = CreateRegistry();
        registry.Register(new CounterAction());
        CounterAction.Count = 0;
        var runner = new FlowRunner(registry);

        var flow = new FlowDefinition
        {
            FlowId = "continue_foreach",
            Name = "continue foreach",
            Steps =
            [
                new FlowStep
                {
                    Id = "loop",
                    Type = "ForEach",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["items"] = new JsonArray(1, 2, 3),
                        ["itemName"] = JsonValue.Create("N")
                    },
                    BodySteps =
                    [
                        new FlowStep
                        {
                            Id = "maybe_continue",
                            Type = "If",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["condition"] = JsonValue.Create("N == 2")
                            },
                            ThenSteps =
                            [
                                new FlowStep { Id = "cont", Type = "CallMethod", Action = "Continue" }
                            ]
                        },
                        new FlowStep { Id = "count", Type = "CallMethod", Action = "CounterAction" }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow);
        Assert.True(result.Success);
        Assert.Equal(2, CounterAction.Count); // N=1 and N=3; N=2 skipped by Continue
    }

    [Fact]
    public async Task Break_OutsideLoop_FailsWithControlOutsideLoop()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);

        var flow = new FlowDefinition
        {
            FlowId = "break_outside",
            Name = "break outside",
            Steps =
            [
                new FlowStep { Id = "brk", Type = "CallMethod", Action = "Break", OnError = OnErrorStrategy.Stop }
            ]
        };

        var result = await runner.RunAsync(flow);
        Assert.False(result.Success);
        Assert.Equal(ErrorCodes.ControlOutsideLoop, result.Steps[0].ErrorCode);
    }

    [Fact]
    public async Task While_StopsWhenConditionFalse()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Count"] = 0;

        var flow = new FlowDefinition
        {
            FlowId = "while_basic",
            Name = "while basic",
            Steps =
            [
                new FlowStep
                {
                    Id = "w",
                    Type = "While",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["condition"] = JsonValue.Create("Count < 3"),
                        ["maxIterations"] = JsonValue.Create(100)
                    },
                    BodySteps =
                    [
                        new FlowStep
                        {
                            Id = "inc",
                            Type = "CallMethod",
                            Action = "SetVariable",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["name"] = JsonValue.Create("Count"),
                                ["value"] = JsonValue.Create("=Count + 1")
                            }
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal(3, Convert.ToInt32(context.Variables["Count"]));
    }

    [Fact]
    public async Task While_MaxIterations_Fails()
    {
        var registry = CreateRegistry();
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Always"] = true;

        var flow = new FlowDefinition
        {
            FlowId = "while_max",
            Name = "while max",
            Steps =
            [
                new FlowStep
                {
                    Id = "w",
                    Type = "While",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["condition"] = JsonValue.Create("Always == true"),
                        ["maxIterations"] = JsonValue.Create(3)
                    },
                    BodySteps =
                    [
                        new FlowStep
                        {
                            Id = "noop_set",
                            Type = "CallMethod",
                            Action = "SetVariable",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["name"] = JsonValue.Create("Tick"),
                                ["value"] = JsonValue.Create(1)
                            }
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.False(result.Success);
        var whileStep = Assert.Single(result.Steps, s => s.StepId == "w");
        Assert.Equal(StepStatus.Failed, whileStep.Status);
        Assert.Equal(ErrorCodes.MaxIterations, whileStep.ErrorCode);
        Assert.Contains(ErrorCodes.MaxIterations, whileStep.ErrorMessage ?? string.Empty);
    }

    [Fact]
    public async Task Break_InsideNestedForEach_DoesNotBreakOuterWhile()
    {
        var registry = CreateRegistry();
        registry.Register(new CounterAction());
        CounterAction.Count = 0;
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Outer"] = 0;

        var flow = new FlowDefinition
        {
            FlowId = "nested_break",
            Name = "nested break",
            Steps =
            [
                new FlowStep
                {
                    Id = "outer",
                    Type = "While",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["condition"] = JsonValue.Create("Outer < 2"),
                        ["maxIterations"] = JsonValue.Create(10)
                    },
                    BodySteps =
                    [
                        new FlowStep
                        {
                            Id = "inner",
                            Type = "ForEach",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["items"] = new JsonArray(1, 2, 3),
                                ["itemName"] = JsonValue.Create("N")
                            },
                            BodySteps =
                            [
                                new FlowStep { Id = "count", Type = "CallMethod", Action = "CounterAction" },
                                new FlowStep
                                {
                                    Id = "brk_inner",
                                    Type = "If",
                                    Inputs = new Dictionary<string, JsonNode?>
                                    {
                                        ["condition"] = JsonValue.Create("N == 1")
                                    },
                                    ThenSteps =
                                    [
                                        new FlowStep { Id = "brk", Type = "CallMethod", Action = "Break" }
                                    ]
                                }
                            ]
                        },
                        new FlowStep
                        {
                            Id = "inc_outer",
                            Type = "CallMethod",
                            Action = "SetVariable",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["name"] = JsonValue.Create("Outer"),
                                ["value"] = JsonValue.Create("=Outer + 1")
                            }
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal(2, Convert.ToInt32(context.Variables["Outer"]));
        // Each outer iteration breaks ForEach after first item => Counter incremented twice
        Assert.Equal(2, CounterAction.Count);
    }

    private static ActionRegistry CreateRegistry()
    {
        var registry = new ActionRegistry();
        registry.RegisterFromAssembly(typeof(SetVariableAction).Assembly);
        return registry;
    }

    private sealed class CounterAction : IActionHandler
    {
        public static int Count;
        public string Name => "CounterAction";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            return Task.FromResult(ActionResult.Ok());
        }
    }
}

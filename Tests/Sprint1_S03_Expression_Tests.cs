using System.Text.Json.Nodes;
using ActionBuiltin;
using ActionSdk;
using FlowEngine;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Tests;

public sealed class Sprint1_S03_Expression_Tests
{
    private readonly IExpressionEvaluator _evaluator = new DynamicExpressoEvaluator();

    [Fact]
    public void Evaluator_ComparisonAndLogic()
    {
        var vars = new Dictionary<string, object?>
        {
            ["Count"] = 5,
            ["Status"] = "ok"
        };

        Assert.Equal(true, _evaluator.Evaluate("Count > 3 && Status == \"ok\"", vars));
        Assert.Equal(false, _evaluator.Evaluate("Count < 3 || Status == \"fail\"", vars));
    }

    [Fact]
    public void Evaluator_StringFunctions()
    {
        var vars = new Dictionary<string, object?>
        {
            ["Title"] = "发生错误了",
            ["Items"] = new List<object?> { 1, 2 }
        };

        Assert.Equal(true, _evaluator.Evaluate("contains(Title, \"错误\")", vars));
        Assert.Equal(true, _evaluator.Evaluate("len(Items) >= 1", vars));
        Assert.Equal(true, _evaluator.Evaluate("startsWith(Title, \"发生\")", vars));
        Assert.Equal(true, _evaluator.Evaluate("endsWith(Title, \"了\")", vars));
    }

    [Fact]
    public void Evaluator_CaseInsensitiveVariable()
    {
        var vars = new Dictionary<string, object?> { ["OrderId"] = "A-100" };
        Assert.Equal("A-100", _evaluator.Evaluate("orderid", vars));
    }

    [Fact]
    public void Evaluator_NestedPropertyViaDictionary()
    {
        var vars = new Dictionary<string, object?>
        {
            ["User"] = new Dictionary<string, object?> { ["Name"] = "Ada" }
        };

        Assert.Equal("Ada", _evaluator.Evaluate("User.Name", vars));
    }

    [Fact]
    public void Evaluator_NullSafeHelpers()
    {
        var vars = new Dictionary<string, object?> { ["MaybeNull"] = null };

        Assert.Equal(true, _evaluator.Evaluate("isNull(MaybeNull)", vars));
        Assert.Equal("默认", _evaluator.Evaluate("coalesce(MaybeNull, \"默认\")", vars));
    }

    [Fact]
    public void Evaluator_Sandbox_RejectsNewObject()
    {
        // DefaultCaseInsensitive 未 Register 任意类型引用时，new/静态调用应失败（错误码可能是 PARSE/EVAL/VARIABLE_NOT_FOUND）
        Assert.Throws<RpaExpressionException>(() =>
            _evaluator.Evaluate("new System.IO.MemoryStream()", new Dictionary<string, object?>()));

        Assert.Throws<RpaExpressionException>(() =>
            _evaluator.Evaluate("System.IO.File.Delete(\"x.txt\")", new Dictionary<string, object?>()));
    }

    [Fact]
    public void VariableResolver_LegacyInterpolation_StillWorks()
    {
        var resolved = VariableResolver.ResolveString(
            "hello {{Name}}",
            new Dictionary<string, object?> { ["Name"] = "RPA" },
            _evaluator);
        Assert.Equal("hello RPA", resolved);
    }

    [Fact]
    public void VariableResolver_Interpolation_SupportsExpression()
    {
        var resolved = VariableResolver.ResolveString(
            "page={{Count + 1}}",
            new Dictionary<string, object?> { ["Count"] = 2 },
            _evaluator);
        Assert.Equal("page=3", resolved);
    }

    [Fact]
    public void VariableResolver_EqualsPrefix_EvaluatesExpression()
    {
        var value = VariableResolver.ResolveInputString(
            "=Count + 1",
            new Dictionary<string, object?> { ["Count"] = 4 },
            _evaluator);
        Assert.Equal(5, Convert.ToInt32(value));
    }

    [Fact]
    public void VariableResolver_DoubleEquals_EscapesToLiteralEquals()
    {
        var value = VariableResolver.ResolveInputString(
            "==abc",
            new Dictionary<string, object?>(),
            _evaluator);
        Assert.Equal("=abc", value);
    }

    [Fact]
    public async Task FlowRunner_If_UsesExpressionCondition()
    {
        var registry = new ActionRegistry();
        registry.Register(new SetVariableAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Count"] = 5;
        context.Variables["Status"] = "ok";

        var flow = new FlowDefinition
        {
            FlowId = "expr_if",
            Name = "expr if",
            Steps =
            [
                new FlowStep
                {
                    Id = "if1",
                    Type = "If",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["condition"] = JsonValue.Create("Count > 3 && Status == \"ok\"")
                    },
                    ThenSteps =
                    [
                        new FlowStep
                        {
                            Id = "then1",
                            Type = "CallMethod",
                            Action = "SetVariable",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["value"] = JsonValue.Create("hit")
                            },
                            Outputs = new Dictionary<string, string> { ["value"] = "Branch" }
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal("hit", context.Variables["Branch"]);
    }

    [Fact]
    public async Task FlowRunner_If_LegacyPlaceholderCondition_StillWorks()
    {
        var registry = new ActionRegistry();
        registry.Register(new SetVariableAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "legacy_if",
            Name = "legacy if",
            Variables = new Dictionary<string, JsonNode?>
            {
                ["IsOk"] = JsonValue.Create(true)
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "if1",
                    Type = "If",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["condition"] = JsonValue.Create("{{IsOk}}")
                    },
                    ThenSteps =
                    [
                        new FlowStep
                        {
                            Id = "then1",
                            Type = "CallMethod",
                            Action = "SetVariable",
                            Inputs = new Dictionary<string, JsonNode?>
                            {
                                ["value"] = JsonValue.Create("legacy-hit")
                            },
                            Outputs = new Dictionary<string, string> { ["value"] = "Branch" }
                        }
                    ]
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal("legacy-hit", context.Variables["Branch"]);
    }

    [Fact]
    public async Task FlowRunner_ActionInput_EqualsExpression()
    {
        var registry = new ActionRegistry();
        registry.Register(new SetVariableAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Count"] = 10;

        var flow = new FlowDefinition
        {
            FlowId = "equals_input",
            Name = "equals input",
            Steps =
            [
                new FlowStep
                {
                    Id = "s1",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["value"] = JsonValue.Create("=Count + 1")
                    },
                    Outputs = new Dictionary<string, string> { ["value"] = "Next" }
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal(11, Convert.ToInt32(context.Variables["Next"]));
    }

    [Fact]
    public void Evaluator_MissingVariable_ThrowsVariableNotFound()
    {
        var ex = Assert.Throws<RpaExpressionException>(() =>
            _evaluator.Evaluate("MissingVar + 1", new Dictionary<string, object?>()));

        Assert.Equal(ErrorCodes.VariableNotFound, ex.ErrorCode);
    }
}

using System.Collections.ObjectModel;
using FlowDesigner;
using FlowEngine;
using Persistence;
using Runtime;

namespace Tests;

public sealed class Studio_Tests
{
    [Fact]
    public async Task FlowGraphMapper_RoundtripsForEachBodyFromBf2()
    {
        var repo = CreateRepo();
        var flow = await repo.LoadAsync(SamplePath("samples/bf2/flow.json"));
        var graph = FlowGraphMapper.FromFlow(flow);
        Assert.Contains(graph.Nodes, n => n.Type.Equals("ForEach", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(graph.Edges, e => e.Kind == EdgeKind.Body);

        var rebuilt = FlowGraphMapper.ToFlow(graph.Nodes, graph.Edges, flow);
        var loop = Assert.Single(rebuilt.Steps, s => s.Type.Equals("ForEach", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(loop.BodySteps);
        Assert.Equal("trim_customer", loop.BodySteps[0].Id);
        Assert.Equal("bf2_invoice_clean", rebuilt.FlowId);
        Assert.Equal("3", rebuilt.Variables["ExpectedCount"]?.ToString());
    }

    [Theory]
    [InlineData("samples/bf1/flow.json", "bf1_web_invoice", "WebClick")]
    [InlineData("samples/bf3/flow.json", "bf3_desktop_entry", "DesktopClick")]
    public async Task FlowGraphMapper_RoundtripsBenchmarkUiFlows(string relativePath, string flowId, string action)
    {
        var flow = await CreateRepo().LoadAsync(SamplePath(relativePath));
        var graph = FlowGraphMapper.FromFlow(flow);
        var rebuilt = FlowGraphMapper.ToFlow(graph.Nodes, graph.Edges, flow);
        Assert.Equal(flowId, rebuilt.FlowId);
        Assert.Equal(flow.Steps.Count, rebuilt.Steps.Count);
        Assert.Contains(rebuilt.Steps, s => s.Action == action);
        Assert.Contains(rebuilt.Steps, s => s.Inputs.ContainsKey("selector"));
    }

    [Fact]
    public void FlowGraphMapper_RoundtripsWhileTryCatchAndInvokeFlow()
    {
        var flow = new FlowDefinition
        {
            FlowId = "studio_nested",
            Name = "nested",
            Version = "1.0.0",
            Steps =
            [
                new FlowStep
                {
                    Id = "loop",
                    Type = "While",
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["condition"] = System.Text.Json.Nodes.JsonValue.Create("false")
                    },
                    BodySteps =
                    [
                        new FlowStep { Id = "body_step", Type = "CallMethod", Action = "Delay", Inputs = new() { ["milliseconds"] = System.Text.Json.Nodes.JsonValue.Create(1) } }
                    ]
                },
                new FlowStep
                {
                    Id = "guard",
                    Type = "TryCatch",
                    TrySteps =
                    [
                        new FlowStep { Id = "try_step", Type = "CallMethod", Action = "SetVariable", Inputs = new() { ["value"] = System.Text.Json.Nodes.JsonValue.Create("ok") } }
                    ],
                    CatchSteps =
                    [
                        new FlowStep { Id = "catch_step", Type = "CallMethod", Action = "SetVariable", Inputs = new() { ["value"] = System.Text.Json.Nodes.JsonValue.Create("err") } }
                    ]
                },
                new FlowStep
                {
                    Id = "child",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["flowPath"] = System.Text.Json.Nodes.JsonValue.Create("child.json")
                    }
                }
            ]
        };

        var graph = FlowGraphMapper.FromFlow(flow);
        var rebuilt = FlowGraphMapper.ToFlow(graph.Nodes, graph.Edges, flow);
        Assert.Equal("body_step", rebuilt.Steps[0].BodySteps[0].Id);
        Assert.Equal("try_step", rebuilt.Steps[1].TrySteps[0].Id);
        Assert.Equal("catch_step", rebuilt.Steps[1].CatchSteps[0].Id);
        Assert.Equal("InvokeFlow", rebuilt.Steps[2].Type);
        Assert.Equal("child.json", rebuilt.Steps[2].Inputs["flowPath"]?.ToString());
    }

    [Fact]
    public void AutoLayoutEngine_PlacesLoadedGraphNearCanvasOrigin()
    {
        var nodes = new ObservableCollection<GraphNodeViewModel>();
        var edges = new ObservableCollection<GraphEdgeViewModel>();
        for (var i = 1; i <= 8; i++)
        {
            nodes.Add(new GraphNodeViewModel { Id = $"n{i}", Title = $"N{i}", Type = "CallMethod" });
            if (i > 1)
            {
                edges.Add(new GraphEdgeViewModel { FromId = $"n{i - 1}", ToId = $"n{i}", Kind = EdgeKind.Sequence });
            }
        }

        AutoLayoutEngine.Layout(nodes, edges);

        Assert.True(nodes.Min(n => n.Y) <= 80);
        Assert.True(nodes.Min(n => n.X) <= 80);
    }

    [Fact]
    public void ActionCatalog_GroupsRegisteredActions()
    {
        using var host = CreateHost();
        var catalog = ActionCatalog.FromHandlers(host.RegisteredActions);
        Assert.Contains(catalog, g => g.Group == "Browser" && g.Actions.Contains("WebClick"));
        Assert.Contains(catalog, g => g.Group == "Data" && g.Actions.Contains("ReadCsv"));
        Assert.Contains(catalog, g => g.Group == "Desktop" && g.Actions.Contains("DesktopLaunch"));
        Assert.Contains(catalog, g => g.Group == "File" && g.Actions.Contains("WriteFile"));
        Assert.Contains(catalog, g => g.Group == "Script" && g.Actions.Contains("RunScript"));
    }

    [Fact]
    public async Task StudioDebugSession_RunsFromSpecifiedStep()
    {
        using var host = CreateHost();
        var flow = new FlowDefinition
        {
            FlowId = "studio_start",
            Name = "start",
            Steps =
            [
                new FlowStep
                {
                    Id = "first",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new() { ["name"] = System.Text.Json.Nodes.JsonValue.Create("Value"), ["value"] = System.Text.Json.Nodes.JsonValue.Create("one") }
                },
                new FlowStep
                {
                    Id = "second",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new() { ["name"] = System.Text.Json.Nodes.JsonValue.Create("Value"), ["value"] = System.Text.Json.Nodes.JsonValue.Create("two") }
                }
            ]
        };

        var session = new StudioDebugSession(host);
        var run = await session.RunAsync(flow, new StudioDebugOptions { StartStepId = "second" });
        Assert.True(run.Result.Success);
        Assert.DoesNotContain(run.Result.Steps, s => s.StepId == "first");
        Assert.Equal("two", run.Context.Variables["Value"]?.ToString());
    }

    [Fact]
    public async Task StudioDebugSession_BreakpointPausesUntilContinue()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/flow-01-basic.json"));
        var session = new StudioDebugSession(host);
        session.ToggleBreakpoint("step_2");

        var paused = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.BreakpointHit += stepId => paused.TrySetResult(stepId);

        var runTask = session.RunAsync(flow, new StudioDebugOptions());
        var hit = await paused.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("step_2", hit);
        Assert.Equal(StudioExecutionState.Paused, session.State);

        session.Continue();
        var run = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(run.Result.Success);
        Assert.Equal(StudioExecutionState.Idle, session.State);
    }

    [Fact]
    public async Task StudioDebugSession_FailedBrowserStepExposesDiagnostics()
    {
        using var host = CreateHost();
        var siteUrl = new Uri(SamplePath("samples/bf1/site/index.html")).AbsoluteUri;
        var flow = new FlowDefinition
        {
            FlowId = "studio_fail",
            Name = "fail",
            Variables = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
            {
                ["UserName"] = System.Text.Json.Nodes.JsonValue.Create("ada")
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "open",
                    Type = "CallMethod",
                    Action = "BrowserOpen",
                    Inputs = new()
                    {
                        ["headless"] = System.Text.Json.Nodes.JsonValue.Create(true),
                        ["channel"] = System.Text.Json.Nodes.JsonValue.Create("msedge")
                    }
                },
                new FlowStep
                {
                    Id = "goto",
                    Type = "CallMethod",
                    Action = "WebNavigate",
                    Inputs = new() { ["url"] = System.Text.Json.Nodes.JsonValue.Create(siteUrl) }
                },
                new FlowStep
                {
                    Id = "click_missing",
                    Type = "CallMethod",
                    Action = "WebClick",
                    TimeoutMs = 2000,
                    Inputs = new()
                    {
                        ["selector"] = System.Text.Json.Nodes.JsonNode.Parse("""{"by":"css","value":"#missing","timeoutMs":800}""")
                    }
                }
            ]
        };

        var session = new StudioDebugSession(host);
        var run = await session.RunAsync(flow, new StudioDebugOptions());
        Assert.False(run.Result.Success);
        var failed = session.LastFailedStep;
        Assert.NotNull(failed);
        Assert.Equal("click_missing", failed!.StepId);
        Assert.True(failed.Diagnostics.ContainsKey("selector"));
        Assert.True(failed.Diagnostics.ContainsKey("screenshotPath"));
        Assert.Equal("ada", session.VariableWatch["UserName"]?.ToString());
    }

    private static RuntimeHost CreateHost()
    {
        return new RuntimeHost(new RuntimeOptions
        {
            SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
            ScriptRoot = RepoRoot(),
            PythonCommand = "python"
        });
    }

    private static FlowJsonRepository CreateRepo() =>
        new(Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"));

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

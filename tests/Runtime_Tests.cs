using System.Text.Json.Nodes;
using FlowEngine;
using Runtime;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Tests;

public sealed class Runtime_Tests
{
    [Fact]
    public void RuntimeHost_RegistersBuiltinAndScriptActions()
    {
        using var host = CreateHost();
        var names = host.RegisteredActions.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("SetVariable", names);
        Assert.Contains("Delay", names);
        Assert.Contains("RunScript", names);
    }

    [Fact]
    public async Task RuntimeHost_LoadFlow_ReadsSample()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/flow-01-basic.json"));
        Assert.Equal("flow_01_basic", flow.FlowId);
    }

    [Fact]
    public async Task RuntimeHost_RunAsync_InjectsFlowLoader_ForInvokeFlow()
    {
        using var host = CreateHost();
        var parent = await host.LoadFlowAsync(SamplePath("samples/flow-08-subflow-parent.json"));
        var run = await host.RunAsync(parent, new RuntimeRunRequest());
        Assert.True(run.Result.Success);
        Assert.Equal("Hello, Ada", run.Context.Variables["FinalGreeting"]?.ToString());
    }

    [Fact]
    public async Task RuntimeHost_RunParameters_OverrideFlowVariables()
    {
        using var host = CreateHost();
        var flow = new FlowDefinition
        {
            FlowId = "param_flow",
            Name = "param",
            Variables = new Dictionary<string, JsonNode?> { ["UserName"] = JsonValue.Create("from-flow") },
            Steps =
            [
                new FlowStep
                {
                    Id = "assert_user",
                    Type = "CallMethod",
                    Action = "AssertEquals",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["expected"] = JsonValue.Create("from-param"),
                        ["actual"] = JsonValue.Create("{{UserName}}")
                    }
                }
            ]
        };

        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?> { ["UserName"] = "from-param" }
        });

        Assert.True(run.Result.Success);
        Assert.Equal("from-param", run.Context.Variables["UserName"]?.ToString());
    }

    [Fact]
    public async Task RuntimeHost_WritesReports_WhenDirectoryProvided()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/flow-01-basic.json"));
        var reportDir = Path.Combine(Path.GetTempPath(), "rpa-runtime-tests", Guid.NewGuid().ToString("N"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest { ReportDirectory = reportDir });

        Assert.True(run.Result.Success);
        Assert.True(File.Exists(run.JsonReportPath));
        Assert.True(File.Exists(run.MarkdownReportPath));
    }

    [Fact]
    public async Task RuntimeHost_LoadPackage_LoadsEntryFlowAndAppliesParameterDefaults()
    {
        var packageDir = CreatePackageDir();
        using var host = CreateHost();
        var package = await host.LoadPackageAsync(packageDir);

        Assert.Equal("pkg_demo", package.Manifest.PackageId);
        Assert.Equal("package_flow", package.EntryFlow.FlowId);

        var run = await host.RunAsync(package.EntryFlow, new RuntimeRunRequest
        {
            Parameters = package.CreateRunParameters(new Dictionary<string, object?> { ["UserName"] = "from-operator" }),
            AllowedParameterNames = package.Manifest.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
        });

        Assert.True(run.Result.Success);
        Assert.Equal("from-operator", run.Context.Variables["UserName"]?.ToString());
    }

    private static RuntimeHost CreateHost()
    {
        return new RuntimeHost(new RuntimeOptions
        {
            SchemaPath = SchemaPath(),
            ScriptRoot = RepoRoot(),
            PythonCommand = "python"
        });
    }

    private static string CreatePackageDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-runtime-pkg", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "flows"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"), """
            {
              "packageId": "pkg_demo",
              "name": "Demo Package",
              "version": "1.0.0",
              "entryFlow": "flows/main.json",
              "requiredPacks": ["ActionBuiltin"],
              "parameters": [
                { "name": "UserName", "type": "string", "required": true, "defaultValue": "from-manifest" }
              ]
            }
            """);
        File.WriteAllText(Path.Combine(dir, "flows", "main.json"), """
            {
              "flowId": "package_flow",
              "name": "Package Flow",
              "version": "1.0.0",
              "variables": { "UserName": "from-flow" },
              "steps": [
                {
                  "id": "assert_user",
                  "type": "CallMethod",
                  "action": "AssertEquals",
                  "inputs": { "expected": "{{UserName}}", "actual": "{{UserName}}" }
                }
              ]
            }
            """);
        return dir;
    }

    private static string SchemaPath() => Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json");

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

using System.Text.Json.Nodes;
using FlowDesigner;
using FlowEngine;
using Persistence;
using Runtime;

namespace Tests;

public sealed class Package_Tests
{
    [Fact]
    public async Task Publish_WritesDirectoryPackageContract()
    {
        var outputDir = CreateTempDir("publish-layout");
        using var host = CreateHost();
        var flow = CreateHelloFlow();

        var package = await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            OutputDirectory = outputDir,
            PackageId = "pkg_hello",
            Name = "Hello Package"
        });

        Assert.True(File.Exists(Path.Combine(outputDir, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(outputDir, "flows", "main.json")));
        Assert.True(Directory.Exists(Path.Combine(outputDir, "assets")));
        Assert.True(File.Exists(Path.Combine(outputDir, "README.md")));
        Assert.Equal("pkg_hello", package.Manifest.PackageId);
        Assert.Equal("flows/main.json", package.Manifest.EntryFlow);
        Assert.Contains("ActionBuiltin", package.Manifest.RequiredPacks);
        Assert.Contains(package.Manifest.Parameters, p => p.Name == "UserName");
    }

    [Fact]
    public async Task Publish_RejectsPlaintextPassword()
    {
        var outputDir = CreateTempDir("publish-secret");
        using var host = CreateHost();
        var flow = CreateHelloFlow();
        flow.Variables["Password"] = JsonValue.Create("demo-pass");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            OutputDirectory = outputDir
        }));

        Assert.Contains("Password", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(outputDir, "manifest.json")));
    }

    [Fact]
    public async Task Publish_AllowsCredentialReference()
    {
        var outputDir = CreateTempDir("publish-credential");
        using var host = CreateHost();
        var flow = CreateHelloFlow();
        flow.Variables["Password"] = JsonValue.Create("credential:portal");

        var package = await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            OutputDirectory = outputDir
        });

        Assert.Equal("credential:portal", package.EntryFlow.Variables["Password"]?.ToString());
    }

    [Fact]
    public async Task Publish_CopiesInvokeFlowChildrenAndAssets()
    {
        var sourceDir = CreateTempDir("publish-source");
        var childPath = Path.Combine(sourceDir, "child-greet.json");
        var csvPath = Path.Combine(sourceDir, "input.csv");
        await File.WriteAllTextAsync(childPath, """
            {
              "flowId": "child_greet",
              "name": "Child Greet",
              "version": "1.0.0",
              "variables": { "UserName": "Ada" },
              "steps": [
                {
                  "id": "set_greeting",
                  "type": "CallMethod",
                  "action": "SetVariable",
                  "inputs": { "name": "Greeting", "value": "Hello, {{UserName}}" }
                }
              ]
            }
            """);
        await File.WriteAllTextAsync(csvPath, "Id,Name\n1,Ada\n");

        var parentPath = Path.Combine(sourceDir, "parent.json");
        var parent = new FlowDefinition
        {
            FlowId = "pkg_parent",
            Name = "Parent",
            Version = "1.0.0",
            SourcePath = parentPath,
            Variables = new Dictionary<string, JsonNode?>
            {
                ["UserName"] = JsonValue.Create("Ada"),
                ["InputCsv"] = JsonValue.Create("input.csv")
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "read_csv",
                    Type = "CallMethod",
                    Action = "ReadCsv",
                    Inputs = new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create("{{InputCsv}}") }
                },
                new FlowStep
                {
                    Id = "invoke_child",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child-greet.json"),
                        ["variables"] = JsonNode.Parse("""{"UserName":"{{UserName}}"}""")
                    },
                    Outputs = new Dictionary<string, string> { ["Greeting"] = "Greeting" }
                }
            ]
        };
        await CreateRepo().SaveAsync(parent, parentPath);

        var outputDir = CreateTempDir("publish-children");
        using var host = CreateHost();
        var package = await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = parent,
            SourceFlowPath = parentPath,
            OutputDirectory = outputDir
        });

        Assert.True(File.Exists(Path.Combine(outputDir, "flows", "child-greet.json")));
        Assert.True(File.Exists(Path.Combine(outputDir, "assets", "input.csv")));
        Assert.Equal("assets/input.csv", package.EntryFlow.Variables["InputCsv"]?.ToString());
        Assert.Equal("flows/child-greet.json", package.EntryFlow.Steps[1].Inputs["flowPath"]?.ToString());
    }

    [Fact]
    public async Task Runtime_RunPackage_AppliesManifestDefaultsAndRejectsUnknownParams()
    {
        var outputDir = CreateTempDir("run-package");
        using var host = CreateHost();
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = CreateHelloFlow(),
            OutputDirectory = outputDir
        });

        var run = await host.RunPackageAsync(outputDir, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?> { ["UserName"] = "from-operator" }
        });
        Assert.True(run.Result.Success);
        Assert.Equal("from-operator", run.Context.Variables["UserName"]?.ToString());
        Assert.Equal("Hello, from-operator", run.Context.Variables["Greeting"]?.ToString());

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunPackageAsync(outputDir, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?> { ["SecretInternal"] = "nope" }
        }));
        Assert.Contains("SecretInternal", rejected.Message);
    }

    [Fact]
    public async Task Runtime_RunPackage_ResolvesSubflowRelativeToPackageRoot()
    {
        var sourceDir = CreateTempDir("run-subflow-source");
        var childPath = Path.Combine(sourceDir, "child-greet.json");
        await File.WriteAllTextAsync(childPath, """
            {
              "flowId": "child_greet",
              "name": "Child Greet",
              "version": "1.0.0",
              "variables": { "UserName": "Ada" },
              "steps": [
                {
                  "id": "set_greeting",
                  "type": "CallMethod",
                  "action": "SetVariable",
                  "inputs": { "name": "Greeting", "value": "Hello, {{UserName}}" }
                }
              ]
            }
            """);
        var parentPath = Path.Combine(sourceDir, "parent.json");
        var parent = new FlowDefinition
        {
            FlowId = "pkg_parent_run",
            Name = "Parent Run",
            Version = "1.0.0",
            SourcePath = parentPath,
            Variables = new Dictionary<string, JsonNode?> { ["UserName"] = JsonValue.Create("Lin") },
            Steps =
            [
                new FlowStep
                {
                    Id = "invoke_child",
                    Type = "InvokeFlow",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["flowPath"] = JsonValue.Create("child-greet.json"),
                        ["variables"] = JsonNode.Parse("""{"UserName":"{{UserName}}"}""")
                    },
                    Outputs = new Dictionary<string, string> { ["Greeting"] = "Greeting" }
                }
            ]
        };

        var outputDir = CreateTempDir("run-subflow-pkg");
        using var host = CreateHost();
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = parent,
            SourceFlowPath = parentPath,
            OutputDirectory = outputDir
        });

        var run = await host.RunPackageAsync(outputDir, new RuntimeRunRequest());
        Assert.True(run.Result.Success, run.Result.Steps.LastOrDefault()?.ErrorMessage);
        Assert.Equal("Hello, Lin", run.Context.Variables["Greeting"]?.ToString());
    }

    [Fact]
    public async Task StudioPackagePublisher_PublishesCurrentFlow()
    {
        var outputDir = CreateTempDir("studio-publish");
        using var host = CreateHost();
        var publisher = new StudioPackagePublisher(host);
        var package = await publisher.PublishAsync(CreateHelloFlow(), outputDir, sourceFlowPath: null);

        Assert.True(File.Exists(Path.Combine(outputDir, "manifest.json")));
        Assert.Equal("hello_flow", package.Manifest.PackageId);
    }

    [Fact]
    public async Task Publish_DoesNotBundleExistingOutputFiles()
    {
        var existingOutput = Path.Combine(RepoRoot(), "demo-output", "bf2-clean.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(existingOutput)!);
        await File.WriteAllTextAsync(existingOutput, "leftover");
        await File.WriteAllTextAsync(Path.Combine(RepoRoot(), "demo-output", "bf2-clean.xlsx"), "leftover");

        var flowPath = SamplePath("samples/bf2/flow.json");
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(flowPath);
        var outputDir = CreateTempDir("bf2-output-skip");
        var package = await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            SourceFlowPath = flowPath,
            OutputDirectory = outputDir,
            AssetSearchRoots = [RepoRoot()]
        });

        Assert.Equal("demo-output/bf2-clean.csv", package.EntryFlow.Variables["OutputCsv"]?.ToString());
        Assert.False(File.Exists(Path.Combine(outputDir, "assets", "bf2-clean.csv")));
        Assert.False(File.Exists(Path.Combine(outputDir, "assets", "bf2-clean.xlsx")));
        Assert.Equal("demo-output/bf2-clean.xlsx", package.EntryFlow.Variables["OutputExcel"]?.ToString());
        Assert.True(File.Exists(Path.Combine(outputDir, "assets", "invoices.csv")));
    }

    [Fact]
    public async Task Runtime_RunPackage_Bf2Sample_SucceedsWhenPublishedWithoutSecrets()
    {
        var flowPath = SamplePath("samples/bf2/flow.json");
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(flowPath);
        var outputDir = CreateTempDir("bf2-package");
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            SourceFlowPath = flowPath,
            OutputDirectory = outputDir,
            AssetSearchRoots = [RepoRoot()]
        });

        var run = await host.RunPackageAsync(outputDir, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["OutputCsv"] = Path.Combine(outputDir, "out.csv"),
                ["OutputExcel"] = Path.Combine(outputDir, "out.xlsx")
            },
            ReportDirectory = Path.Combine(outputDir, "reports")
        });

        Assert.True(run.Result.Success, run.Result.Steps.LastOrDefault(s => s.Status != StepStatus.Success)?.ErrorMessage);
        Assert.True(File.Exists(Path.Combine(outputDir, "out.csv")));
        Assert.True(File.Exists(Path.Combine(outputDir, "assets", "invoices.csv")));
        Assert.Equal("demo-output/bf2-clean.csv", (await host.LoadPackageAsync(outputDir)).Manifest.Parameters.Single(p => p.Name == "OutputCsv").DefaultValue);
    }

    private static FlowDefinition CreateHelloFlow() => new()
    {
        FlowId = "hello_flow",
        Name = "Hello Flow",
        Version = "1.0.0",
        Variables = new Dictionary<string, JsonNode?> { ["UserName"] = JsonValue.Create("Ada") },
        Steps =
        [
            new FlowStep
            {
                Id = "set_greeting",
                Type = "CallMethod",
                Action = "SetVariable",
                Inputs = new Dictionary<string, JsonNode?>
                {
                    ["name"] = JsonValue.Create("Greeting"),
                    ["value"] = JsonValue.Create("Hello, {{UserName}}")
                }
            },
            new FlowStep
            {
                Id = "assert_greeting",
                Type = "CallMethod",
                Action = "AssertEquals",
                Inputs = new Dictionary<string, JsonNode?>
                {
                    ["expected"] = JsonValue.Create("Hello, {{UserName}}"),
                    ["actual"] = JsonValue.Create("{{Greeting}}")
                }
            }
        ]
    };

    private static RuntimeHost CreateHost() => new(new RuntimeOptions
    {
        SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
        ScriptRoot = RepoRoot(),
        PythonCommand = "python"
    });

    private static FlowJsonRepository CreateRepo() =>
        new(Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"));

    private static string CreateTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-package-tests", prefix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

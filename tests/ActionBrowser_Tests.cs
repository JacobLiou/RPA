using System.Text.Json;
using FlowEngine;
using Runtime;

namespace Tests;

public sealed class ActionBrowser_Tests
{
    [Fact]
    public void RuntimeHost_RegistersBrowserActions()
    {
        using var host = CreateHost();
        var names = host.RegisteredActions.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var action in new[]
                 {
                     "BrowserOpen", "BrowserClose", "WebNavigate", "WebClick", "WebType", "WebPressKey", "WebSelect",
                     "WebWaitFor", "WebGetText", "WebExtractTable", "WebScreenshot"
                 })
        {
            Assert.Contains(action, names);
        }
    }

    [Fact]
    public async Task RuntimeHost_LoadPackage_AcceptsRequiredActionBrowser()
    {
        var packageDir = CreateBrowserPackageDir();
        using var host = CreateHost();
        var package = await host.LoadPackageAsync(packageDir);
        Assert.Equal("pkg_bf1", package.Manifest.PackageId);
        Assert.Contains("ActionBrowser", package.Manifest.RequiredPacks);
    }

    [Fact]
    public async Task Bf1_LoginQueryExtractExport_Succeeds()
    {
        var exportPath = Path.Combine(CreateOutputDir(), "bf1-result.json");
        using var host = CreateHost();
        var run = await RunBf1Async(host, exportPath);

        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("Found 2", run.Context.Variables["ResultStatus"]?.ToString());
        Assert.True(File.Exists(exportPath));
        var json = await File.ReadAllTextAsync(exportPath);
        Assert.Contains("INV-100", json);
        Assert.Contains("INV-102", json);
        Assert.DoesNotContain("INV-101", json);
        Assert.Empty(run.Context.SharedState);
    }

    [Fact]
    public async Task Bf1_ThreeConsecutiveRuns_AllSucceed()
    {
        using var host = CreateHost();
        for (var i = 0; i < 3; i++)
        {
            var exportPath = Path.Combine(CreateOutputDir(), $"bf1-result-{i}.json");
            var run = await RunBf1Async(host, exportPath);
            Assert.True(run.Result.Success, $"Run {i + 1} failed: {FormatFailure(run.Result)}");
            Assert.True(File.Exists(exportPath));
        }
    }

    [Fact]
    public async Task WebClick_MissingElement_ReturnsSelectorAndScreenshot()
    {
        var siteUrl = new Uri(SamplePath("samples/bf1/site/index.html")).AbsoluteUri;
        using var host = CreateHost();
        var flow = new FlowDefinition
        {
            FlowId = "bf1_missing_element",
            Name = "missing",
            Steps =
            [
                new FlowStep
                {
                    Id = "open",
                    Type = "CallMethod",
                    Action = "BrowserOpen",
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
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
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["url"] = System.Text.Json.Nodes.JsonValue.Create(siteUrl)
                    }
                },
                new FlowStep
                {
                    Id = "click_missing",
                    Type = "CallMethod",
                    Action = "WebClick",
                    TimeoutMs = 2000,
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["selector"] = System.Text.Json.Nodes.JsonNode.Parse("""{"by":"css","value":"#does-not-exist","timeoutMs":1000}""")
                    }
                }
            ]
        };

        var run = await host.RunAsync(flow, new RuntimeRunRequest());
        Assert.False(run.Result.Success);
        var failed = Assert.Single(run.Result.Steps, s => s.StepId == "click_missing");
        Assert.Equal("ELEMENT_NOT_FOUND", failed.ErrorCode);
        Assert.True(failed.Diagnostics.ContainsKey("selector"));
        Assert.True(failed.Diagnostics.ContainsKey("location"));
        Assert.True(failed.Diagnostics.TryGetValue("screenshotPath", out var shot));
        Assert.False(string.IsNullOrWhiteSpace(shot?.ToString()));
        Assert.True(File.Exists(shot!.ToString()));
        Assert.Empty(run.Context.SharedState);
    }

    private static async Task<RuntimeRunResult> RunBf1Async(RuntimeHost host, string exportPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(exportPath)!);
        var flow = await host.LoadFlowAsync(SamplePath("samples/bf1/flow.json"));
        return await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["SiteUrl"] = SamplePath("samples/bf1/site/index.html"),
                ["AppUrl"] = SamplePath("samples/bf1/site/app.html"),
                ["ExportPath"] = exportPath,
                ["Headless"] = true
            }
        });
    }

    private static string FormatFailure(FlowRunResult result)
    {
        var failed = result.Steps.LastOrDefault(s => s.Status != StepStatus.Success);
        return failed is null
            ? "no failed step"
            : $"{failed.StepId} {failed.ErrorCode} {failed.ErrorMessage}";
    }

    private static RuntimeHost CreateHost()
    {
        var credentials = new TestCredentialStore();
        credentials.Set("RpaPlatform.Samples/BF1", "ada", "bf1-test-password");
        return new RuntimeHost(new RuntimeOptions
        {
            SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
            ScriptRoot = RepoRoot(),
            PythonCommand = "python",
            CredentialStore = credentials
        });
    }

    private static string CreateBrowserPackageDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-bf1-pkg", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "flows"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"), """
            {
              "packageId": "pkg_bf1",
              "name": "BF1 Package",
              "version": "1.0.0",
              "entryFlow": "flows/main.json",
              "requiredPacks": ["ActionBuiltin", "ActionBrowser"],
              "parameters": []
            }
            """);
        File.WriteAllText(Path.Combine(dir, "flows", "main.json"), """
            {
              "flowId": "package_bf1",
              "name": "Package BF1",
              "version": "1.0.0",
              "steps": [
                {
                  "id": "assert_user",
                  "type": "CallMethod",
                  "action": "AssertEquals",
                  "inputs": { "expected": "ok", "actual": "ok" }
                }
              ]
            }
            """);
        return dir;
    }

    private static string CreateOutputDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-bf1-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

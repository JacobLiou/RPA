using FlowEngine;
using Runtime;

namespace Tests;

public sealed class ActionDesktop_Tests
{
    [Fact]
    public void RuntimeHost_RegistersDesktopActions()
    {
        using var host = CreateHost();
        var names = host.RegisteredActions.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var action in new[]
                 {
                     "DesktopLaunch", "DesktopAttach", "DesktopClick", "DesktopType",
                     "DesktopGetText", "DesktopWait", "DesktopScreenshot", "ScreenCapture"
                 })
        {
            Assert.Contains(action, names);
        }
    }

    [Fact]
    public async Task ScreenCapture_CreatesFullVirtualScreenImage()
    {
        var outputDir = CreateOutputDir();
        var path = Path.Combine(outputDir, "full-screen.png");
        var action = new ScreenCaptureAction();

        var result = await action.ExecuteAsync(new ActionRequest
        {
            StepId = "capture_screen",
            StepName = "capture_screen",
            Inputs = new Dictionary<string, object?> { ["path"] = path }
        }, CancellationToken.None);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(File.Exists(path));
        Assert.True(Convert.ToInt32(result.Outputs["width"]) > 0);
        Assert.True(Convert.ToInt32(result.Outputs["height"]) > 0);
    }

    [Fact]
    public async Task RuntimeHost_LoadPackage_AcceptsRequiredActionDesktop()
    {
        var packageDir = CreateDesktopPackageDir();
        using var host = CreateHost();
        var package = await host.LoadPackageAsync(packageDir);
        Assert.Equal("pkg_bf3", package.Manifest.PackageId);
        Assert.Contains("ActionDesktop", package.Manifest.RequiredPacks);
    }

    [Fact]
    public async Task Bf3_LaunchEnterReadScreenshot_Succeeds()
    {
        var screenshot = Path.Combine(CreateOutputDir(), "bf3-result.png");
        using var host = CreateHost();
        var run = await RunBf3Async(host, screenshot);

        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("Saved: Ada 120.00", run.Context.Variables["ResultText"]?.ToString());
        Assert.True(File.Exists(screenshot));
        Assert.Empty(run.Context.SharedState);
    }

    [Fact]
    public async Task Bf3_ThreeConsecutiveRuns_AllSucceed()
    {
        using var host = CreateHost();
        for (var i = 0; i < 3; i++)
        {
            var screenshot = Path.Combine(CreateOutputDir(), $"bf3-result-{i}.png");
            var run = await RunBf3Async(host, screenshot);
            Assert.True(run.Result.Success, $"Run {i + 1} failed: {FormatFailure(run.Result)}");
            Assert.True(File.Exists(screenshot));
        }
    }

    [Fact]
    public async Task DesktopClick_MissingControl_ReturnsSelectorAndScreenshot()
    {
        using var host = CreateHost();
        var flow = new FlowDefinition
        {
            FlowId = "bf3_missing_control",
            Name = "missing control",
            Steps =
            [
                new FlowStep
                {
                    Id = "launch",
                    Type = "CallMethod",
                    Action = "DesktopLaunch",
                    TimeoutMs = 20000,
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["fileName"] = System.Text.Json.Nodes.JsonValue.Create(ClientPath())
                    }
                },
                new FlowStep
                {
                    Id = "click_missing",
                    Type = "CallMethod",
                    Action = "DesktopClick",
                    TimeoutMs = 3000,
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["selector"] = System.Text.Json.Nodes.JsonNode.Parse("""
                            {
                              "window": { "title": "BF-3 Entry Client", "processName": "Bf3Client" },
                              "path": [{ "controlType": "Button", "automationId": "btnMissing" }],
                              "timeoutMs": 1500
                            }
                            """)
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

    private static async Task<RuntimeRunResult> RunBf3Async(RuntimeHost host, string screenshotPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(screenshotPath)!);
        var flow = await host.LoadFlowAsync(SamplePath("samples/bf3/flow.json"));
        return await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["ClientPath"] = ClientPath(),
                ["ScreenshotPath"] = screenshotPath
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
        return new RuntimeHost(new RuntimeOptions
        {
            SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
            ScriptRoot = RepoRoot(),
            PythonCommand = "python"
        });
    }

    private static string CreateDesktopPackageDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-bf3-pkg", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "flows"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"), """
            {
              "packageId": "pkg_bf3",
              "name": "BF3 Package",
              "version": "1.0.0",
              "entryFlow": "flows/main.json",
              "requiredPacks": ["ActionBuiltin", "ActionDesktop"],
              "parameters": []
            }
            """);
        File.WriteAllText(Path.Combine(dir, "flows", "main.json"), """
            {
              "flowId": "package_bf3",
              "name": "Package BF3",
              "version": "1.0.0",
              "steps": [
                {
                  "id": "assert_ok",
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
        var dir = Path.Combine(Path.GetTempPath(), "rpa-bf3-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string ClientPath() =>
        Path.Combine(RepoRoot(), "samples", "bf3", "Bf3Client", "bin", "Debug", "net9.0-windows", "Bf3Client.exe");

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

using FlowEngine;
using Runtime;

namespace Tests;

public sealed class ActionData_Tests
{
    [Fact]
    public void RuntimeHost_RegistersDataActions()
    {
        using var host = CreateHost();
        var names = host.RegisteredActions.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var action in new[] { "ReadCsv", "WriteCsv", "ReadExcel", "WriteExcel" })
        {
            Assert.Contains(action, names);
        }
    }

    [Fact]
    public async Task RuntimeHost_LoadPackage_AcceptsRequiredActionData()
    {
        var packageDir = CreateDataPackageDir();
        using var host = CreateHost();
        var package = await host.LoadPackageAsync(packageDir);
        Assert.Equal("pkg_bf2", package.Manifest.PackageId);
        Assert.Contains("ActionData", package.Manifest.RequiredPacks);
    }

    [Fact]
    public async Task Bf2_ReadCleanWriteCsvAndExcel_Succeeds()
    {
        var outputDir = CreateOutputDir();
        using var host = CreateHost();
        var run = await RunBf2Async(host, outputDir);

        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal(3, Convert.ToInt32(run.Context.Variables["ExcelCount"]));

        var csv = await File.ReadAllTextAsync(Path.Combine(outputDir, "bf2-clean.csv"));
        Assert.Contains("INV-100", csv);
        Assert.Contains("INV-103", csv);
        Assert.Contains("INV-104", csv);
        Assert.DoesNotContain("INV-101", csv);
        Assert.DoesNotContain("INV-102", csv);
        Assert.True(File.Exists(Path.Combine(outputDir, "bf2-clean.xlsx")));
    }

    [Fact]
    public async Task Bf2_ThreeConsecutiveRuns_AllSucceed()
    {
        using var host = CreateHost();
        for (var i = 0; i < 3; i++)
        {
            var outputDir = CreateOutputDir();
            var run = await RunBf2Async(host, outputDir);
            Assert.True(run.Result.Success, $"Run {i + 1} failed: {FormatFailure(run.Result)}");
            Assert.True(File.Exists(Path.Combine(outputDir, "bf2-clean.xlsx")));
        }
    }

    [Fact]
    public async Task ReadCsv_MissingFile_ReturnsFileNotFoundAndPath()
    {
        using var host = CreateHost();
        var missing = Path.Combine(CreateOutputDir(), "missing.csv");
        var flow = new FlowDefinition
        {
            FlowId = "bf2_missing_csv",
            Name = "missing csv",
            Steps =
            [
                new FlowStep
                {
                    Id = "read_missing",
                    Type = "CallMethod",
                    Action = "ReadCsv",
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["path"] = System.Text.Json.Nodes.JsonValue.Create(missing)
                    }
                }
            ]
        };

        var run = await host.RunAsync(flow, new RuntimeRunRequest());
        Assert.False(run.Result.Success);
        var failed = Assert.Single(run.Result.Steps);
        Assert.Equal("FILE_NOT_FOUND", failed.ErrorCode);
        Assert.True(failed.Diagnostics.TryGetValue("location", out var location));
        Assert.Contains("missing.csv", location?.ToString());
    }

    private static async Task<RuntimeRunResult> RunBf2Async(RuntimeHost host, string outputDir)
    {
        var flow = await host.LoadFlowAsync(SamplePath("samples/bf2/flow.json"));
        return await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["InputCsv"] = SamplePath("samples/bf2/invoices.csv"),
                ["OutputCsv"] = Path.Combine(outputDir, "bf2-clean.csv"),
                ["OutputExcel"] = Path.Combine(outputDir, "bf2-clean.xlsx")
            }
        });
    }

    private static string FormatFailure(FlowRunResult result)
    {
        var failed = result.Steps.LastOrDefault(s => s.Status != StepStatus.Success);
        if (failed is not null)
        {
            return $"{failed.StepId} {failed.ErrorCode} {failed.ErrorMessage}";
        }

        var nested = result.Steps.SelectMany(Flatten).LastOrDefault(s => s.Status != StepStatus.Success);
        return nested is null ? "unknown failure" : $"{nested.StepId} {nested.ErrorCode} {nested.ErrorMessage}";
    }

    private static IEnumerable<StepExecutionResult> Flatten(StepExecutionResult step)
    {
        yield return step;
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

    private static string CreateDataPackageDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-bf2-pkg", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "flows"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"), """
            {
              "packageId": "pkg_bf2",
              "name": "BF2 Package",
              "version": "1.0.0",
              "entryFlow": "flows/main.json",
              "requiredPacks": ["ActionBuiltin", "ActionData"],
              "parameters": []
            }
            """);
        File.WriteAllText(Path.Combine(dir, "flows", "main.json"), """
            {
              "flowId": "package_bf2",
              "name": "Package BF2",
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
        var dir = Path.Combine(Path.GetTempPath(), "rpa-bf2-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

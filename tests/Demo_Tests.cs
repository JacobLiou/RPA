using FlowEngine;
using Persistence;
using Runtime;

namespace Tests;

public sealed class Demo_Tests
{
    public static IEnumerable<object[]> CatalogFlows()
    {
        yield return ["samples/bf1/flow.json"];
        yield return ["samples/bf2/flow.json"];
        yield return ["samples/bf3/flow.json"];
        yield return ["samples/demos/d01-control-flow/flow.json"];
        yield return ["samples/demos/d01-control-flow/child-greet.json"];
        yield return ["samples/demos/d02-script-summary/flow.json"];
        yield return ["samples/demos/d03-expense-reconcile/flow.json"];
        yield return ["samples/demos/d04-web-portal/flow.json"];
        yield return ["samples/demos/d05-desktop-batch/flow.json"];
        yield return ["samples/demos/d06-cross-channel/flow.json"];
        yield return ["samples/demos/d07-parameterized-query/flow.json"];
        yield return ["samples/demos/d08-failure-diagnostics/flow.json"];
        yield return ["samples/demos/d09-rich-automation/flow.json"];
        yield return ["samples/demos/d09-rich-automation/child-monitor.json"];
    }

    [Theory]
    [MemberData(nameof(CatalogFlows))]
    public async Task DemoCatalog_FlowsMatchSchema(string relativePath)
    {
        var flow = await CreateRepo().LoadAsync(SamplePath(relativePath));
        Assert.False(string.IsNullOrWhiteSpace(flow.FlowId));
        Assert.NotEmpty(flow.Steps);
    }

    [Fact]
    public async Task D01_ControlFlow_Succeeds()
    {
        using var host = CreateHost();
        var reportPath = Path.Combine(RepoRoot(), "demo-output", "d01-report.txt");
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d01-control-flow/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?> { ["ReportPath"] = reportPath },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("Hello, Ada", run.Context.Variables["Greeting"]?.ToString());
        Assert.Equal("3", run.Context.Variables["KeptCount"]?.ToString());
        Assert.True(File.Exists(reportPath));
    }

    [Fact]
    public async Task D02_ScriptSummary_Succeeds()
    {
        using var host = CreateHost();
        var summaryPath = Path.Combine(RepoRoot(), "demo-output", "d02-summary.json");
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d02-script-summary/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["InputCsv"] = SamplePath("samples/bf2/invoices.csv"),
                ["SummaryPath"] = summaryPath,
                ["ValidCsv"] = Path.Combine(RepoRoot(), "demo-output", "d02-valid.csv")
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("3", run.Context.Variables["ValidCount"]?.ToString());
        Assert.True(File.Exists(summaryPath));
    }

    [Fact]
    public async Task D03_ExpenseReconcile_Succeeds()
    {
        using var host = CreateHost();
        var matchedPath = Path.Combine(RepoRoot(), "demo-output", "d03-matched.xlsx");
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d03-expense-reconcile/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["InvoiceCsv"] = SamplePath("samples/demos/d03-expense-reconcile/invoices.csv"),
                ["PaymentCsv"] = SamplePath("samples/demos/d03-expense-reconcile/payments.csv"),
                ["MatchedExcel"] = matchedPath,
                ["ExceptionCsv"] = Path.Combine(RepoRoot(), "demo-output", "d03-exceptions.csv")
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("2", run.Context.Variables["MatchedCount"]?.ToString());
        Assert.Equal("2", run.Context.Variables["ExceptionCount"]?.ToString());
        Assert.True(File.Exists(matchedPath));
    }

    [Fact]
    public async Task D04_WebPortal_Succeeds()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d04-web-portal/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["SiteUrl"] = SamplePath("samples/demos/site/index.html"),
                ["Headless"] = true,
                ["ExportCsv"] = Path.Combine(RepoRoot(), "demo-output", "d04-open.csv"),
                ["ScreenshotPath"] = Path.Combine(RepoRoot(), "demo-output", "d04-portal.png")
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("Found 4", run.Context.Variables["ResultStatus"]?.ToString());
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "demo-output", "d04-open.csv")));
    }

    [Fact]
    public async Task D05_DesktopBatch_Succeeds()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d05-desktop-batch/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["ClientPath"] = ClientPath(),
                ["InputCsv"] = SamplePath("samples/demos/d05-desktop-batch/entries.csv"),
                ["ScreenshotPath"] = Path.Combine(RepoRoot(), "demo-output", "d05-desktop.png")
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("3", run.Context.Variables["SavedCount"]?.ToString());
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "demo-output", "d05-desktop.png")));
    }

    [Fact]
    public async Task D06_CrossChannel_Succeeds()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d06-cross-channel/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["InputCsv"] = SamplePath("samples/bf2/invoices.csv"),
                ["SiteUrl"] = SamplePath("samples/demos/site/index.html"),
                ["Headless"] = true,
                ["ReportPath"] = Path.Combine(RepoRoot(), "demo-output", "d06-cross.json")
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("3", run.Context.Variables["CleanedCount"]?.ToString());
        Assert.Equal("2", run.Context.Variables["WebOpenCount"]?.ToString());
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "demo-output", "d06-cross.json")));
    }

    [Fact]
    public async Task D07_ParameterizedQuery_UsesOverride()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d07-parameterized-query/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["SiteUrl"] = SamplePath("samples/demos/site/index.html"),
                ["Headless"] = true,
                ["Query"] = "Linus",
                ["StatusFilter"] = "paid",
                ["ExpectedStatus"] = "Found 1"
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("Found 1", run.Context.Variables["ResultStatus"]?.ToString());
    }

    [Fact]
    public async Task D09_RichAutomation_SucceedsWithOfflineFallback()
    {
        using var host = CreateHost();
        var outputDir = Path.Combine(RepoRoot(), "demo-output", "d09-test", Guid.NewGuid().ToString("N"));
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d09-rich-automation/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["GoogleUrl"] = "http://127.0.0.1:1/",
                ["FallbackUrl"] = SamplePath("samples/demos/d09-rich-automation/site/search.html"),
                ["SearchQuery"] = "RPA automation",
                ["OutputDir"] = outputDir,
                ["Headless"] = true
            },
            ReportDirectory = Path.Combine(outputDir, "reports")
        });

        Assert.True(run.Result.Success, FormatFailure(run.Result));
        Assert.Equal("offline-fallback", run.Context.Variables["BrowserMode"]?.ToString());
        Assert.Equal("yes", run.Context.Variables["SearchVerified"]?.ToString());
        Assert.Equal("yes", run.Context.Variables["NotepadVerified"]?.ToString());
        Assert.Equal("3", run.Context.Variables["MonitorCount"]?.ToString());
        Assert.Equal("6", run.Context.Variables["ReportImageCount"]?.ToString());
        var shots = ((System.Collections.IEnumerable)run.Context.Variables["MonitorShots"]!).Cast<object?>().ToList();
        Assert.Equal(6, shots.Count);
        Assert.All(shots, shot => Assert.True(File.Exists(shot?.ToString())));
        Assert.True(File.Exists(run.Context.Variables["ReportPath"]?.ToString()));
        Assert.True(File.Exists(Path.Combine(outputDir, "summary.txt")));
    }

    [Fact]
    public async Task D08_FailureDiagnostics_ExposeSelectorAndScreenshot()
    {
        using var host = CreateHost();
        var flow = await host.LoadFlowAsync(SamplePath("samples/demos/d08-failure-diagnostics/flow.json"));
        var run = await host.RunAsync(flow, new RuntimeRunRequest
        {
            Parameters = new Dictionary<string, object?>
            {
                ["SiteUrl"] = SamplePath("samples/demos/site/index.html"),
                ["Headless"] = true
            },
            ReportDirectory = Path.Combine(RepoRoot(), "demo-output", "reports")
        });
        Assert.False(run.Result.Success);
        var failed = Assert.Single(run.Result.Steps, s => s.StepId == "click_missing");
        Assert.True(failed.Diagnostics.ContainsKey("selector"));
        Assert.True(failed.Diagnostics.ContainsKey("screenshotPath"));
    }

    private static RuntimeHost CreateHost() => new(new RuntimeOptions
    {
        SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
        ScriptRoot = RepoRoot(),
        PythonCommand = "python"
    });

    private static FlowJsonRepository CreateRepo() =>
        new(Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"));

    private static string FormatFailure(FlowRunResult result)
    {
        var failed = result.Steps.LastOrDefault(s => s.Status != StepStatus.Success);
        return failed is null ? "no failed step" : $"{failed.StepId} {failed.ErrorCode} {failed.ErrorMessage}";
    }

    private static string ClientPath() =>
        Path.Combine(RepoRoot(), "samples", "bf3", "Bf3Client", "bin", "Debug", "net9.0-windows", "Bf3Client.exe");

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

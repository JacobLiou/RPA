using System.Text.Json.Nodes;
using ActionSdk;
using FlowEngine;
using FlowRunnerGUI.Services;
using Persistence;
using Runtime;

namespace Tests;

public sealed class Preflight_Tests
{
    private const string Bf1Target = "RpaPlatform.Samples/BF1";

    [Theory]
    [InlineData("bf1-web-invoice")]
    [InlineData("bf2-invoice-clean")]
    [InlineData("bf3-desktop-entry")]
    public async Task StandardPackage_PassesEnvironmentPreflight(string packageName)
    {
        var store = new TestCredentialStore();
        store.Set(Bf1Target, "ada", "preflight-secret");
        var outputRoot = CreateTempDir("standard");
        var service = new RunnerPreflightService(CreateOptions(store));

        var report = await service.CheckAsync(
            SamplePath($"samples/packages/{packageName}"),
            StandardOverrides(packageName, outputRoot));

        Assert.True(report.CanRun, report.ToDisplayText());
        Assert.Contains(".NET Desktop Runtime", report.ToDisplayText());
        Assert.Contains("输出", report.ToDisplayText());
        Assert.DoesNotContain("preflight-secret", report.ToDisplayText());
    }

    [Fact]
    public async Task Bf1WithMissingCredential_BlocksRun()
    {
        var service = new RunnerPreflightService(CreateOptions(new TestCredentialStore()));

        var report = await service.CheckAsync(
            SamplePath("samples/packages/bf1-web-invoice"),
            new Dictionary<string, object?>
            {
                ["LoginTarget"] = $"RpaPlatform.Tests/Missing/{Guid.NewGuid():N}",
                ["ExportPath"] = Path.Combine(CreateTempDir("missing-credential"), "result.json"),
                ["Headless"] = "true"
            });

        Assert.False(report.CanRun);
        Assert.Contains("CREDENTIAL_NOT_FOUND", report.ToDisplayText());
    }

    [Theory]
    [InlineData("bf2-invoice-clean", "InputCsv")]
    [InlineData("bf3-desktop-entry", "ClientPath")]
    public async Task MissingInputOrClient_BlocksRun(string packageName, string parameterName)
    {
        var outputRoot = CreateTempDir("missing-file");
        var overrides = StandardOverrides(packageName, outputRoot);
        var missingPath = Path.Combine(outputRoot, "missing-dependency");
        overrides[parameterName] = missingPath;
        var service = new RunnerPreflightService(CreateOptions(new TestCredentialStore()));

        var report = await service.CheckAsync(SamplePath($"samples/packages/{packageName}"), overrides);

        Assert.False(report.CanRun);
        Assert.Contains(missingPath, report.ToDisplayText());
    }

    [Fact]
    public async Task ScriptPackage_WithAvailableCommand_PassesPythonCheck()
    {
        var packageDir = await PublishScriptPackageAsync("python-pass");
        var service = new RunnerPreflightService(CreateOptions(new TestCredentialStore(), "dotnet"));

        var report = await service.CheckAsync(packageDir);

        Assert.True(report.CanRun, report.ToDisplayText());
        Assert.Contains("Python", report.ToDisplayText());
    }

    [Fact]
    public async Task ScriptPackage_WithBrokenCommand_BlocksRun()
    {
        var packageDir = await PublishScriptPackageAsync("python-fail");
        var brokenCommand = Path.Combine(CreateTempDir("broken-command"), "broken-python.exe");
        await File.WriteAllTextAsync(brokenCommand, "not an executable");
        var service = new RunnerPreflightService(CreateOptions(new TestCredentialStore(), brokenCommand));

        var report = await service.CheckAsync(packageDir);

        Assert.False(report.CanRun);
        Assert.Contains("Python", report.ToDisplayText());
    }

    private static Dictionary<string, object?> StandardOverrides(string packageName, string outputRoot)
    {
        var overrides = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        switch (packageName)
        {
            case "bf1-web-invoice":
                overrides["LoginTarget"] = Bf1Target;
                overrides["Headless"] = "true";
                overrides["ExportPath"] = Path.Combine(outputRoot, "result.json");
                break;
            case "bf2-invoice-clean":
                overrides["OutputCsv"] = Path.Combine(outputRoot, "result.csv");
                overrides["OutputExcel"] = Path.Combine(outputRoot, "result.xlsx");
                break;
            case "bf3-desktop-entry":
                overrides["ScreenshotPath"] = Path.Combine(outputRoot, "result.png");
                break;
        }

        return overrides;
    }

    private static async Task<string> PublishScriptPackageAsync(string prefix)
    {
        var sourceDir = CreateTempDir(prefix);
        var scriptPath = Path.Combine(sourceDir, "probe.py");
        await File.WriteAllTextAsync(scriptPath, "print('{}')");
        var flow = new FlowDefinition
        {
            FlowId = "preflight_script",
            Name = "Preflight Script",
            Variables = new Dictionary<string, JsonNode?>
            {
                ["ScriptPath"] = JsonValue.Create(scriptPath)
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "run_script",
                    Type = "CallMethod",
                    Action = "RunScript",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["scriptPath"] = JsonValue.Create("{{ScriptPath}}")
                    }
                }
            ]
        };
        var packageDir = Path.Combine(sourceDir, "package");
        using var host = new RuntimeHost(CreateOptions(new TestCredentialStore()));
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            OutputDirectory = packageDir,
            AssetSearchRoots = [sourceDir]
        });
        return packageDir;
    }

    private static RuntimeOptions CreateOptions(ICredentialStore store, string pythonCommand = "python") => new()
    {
        SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
        ManifestSchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "manifest.schema.json"),
        ScriptRoot = RepoRoot(),
        PythonCommand = pythonCommand,
        CredentialStore = store
    };

    private static string CreateTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-preflight-tests", prefix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

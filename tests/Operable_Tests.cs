using System.Diagnostics;
using System.Text.Json;
using FlowRunnerGUI.Services;
using Persistence;
using Runtime;
using ActionSdk;

namespace Tests;

public sealed class Operable_Tests
{
    private const string Bf1 = "bf1-web-invoice";
    private const string Bf2 = "bf2-invoice-clean";
    private const string Bf3 = "bf3-desktop-entry";

    [Fact]
    public async Task Catalog_ListsAllBenchmarkPackages_WithRequiredAssets()
    {
        var packages = await CreateCatalog().ListAsync(SamplePath("samples/packages"));

        Assert.Equal(3, packages.Count);
        Assert.Contains(packages, p => p.Manifest.PackageId == "bf1_web_invoice");
        Assert.Contains(packages, p => p.Manifest.PackageId == "bf2-invoice-clean");
        Assert.Contains(packages, p => p.Manifest.PackageId == "bf3_desktop_entry");
        Assert.True(File.Exists(SamplePath("samples/packages/bf1-web-invoice/assets/index.html")));
        Assert.True(File.Exists(SamplePath("samples/packages/bf1-web-invoice/assets/app.html")));
        Assert.True(File.Exists(SamplePath("samples/packages/bf2-invoice-clean/assets/invoices.csv")));
        foreach (var suffix in new[] { ".exe", ".dll", ".deps.json", ".runtimeconfig.json" })
        {
            Assert.True(File.Exists(SamplePath($"samples/packages/bf3-desktop-entry/assets/Bf3Client{suffix}")), suffix);
        }
    }

    [Theory]
    [InlineData(Bf1, 1)]
    [InlineData(Bf2, 2)]
    [InlineData(Bf3, 1)]
    public async Task Runner_StandardPackage_OperatorCompletesRunAndGetsOutputs(string packageName, int expectedOutputs)
    {
        var store = new WindowsCredentialStore();
        var credentialTarget = packageName == Bf1 ? $"RpaPlatform.Tests/Runner/{Guid.NewGuid():N}" : null;
        var outputRoot = CreateTempDir("runner-success");

        try
        {
            if (credentialTarget is not null)
            {
                store.Set(credentialTarget, "ada", $"runner-{Guid.NewGuid():N}");
            }

            var packageDir = SamplePath($"samples/packages/{packageName}");
            var packages = await CreateCatalog().ListAsync(SamplePath("samples/packages"));
            var item = Assert.Single(packages, p => PathsEqual(p.PackageDirectory, packageDir));
            var fields = PackageParameterForm.FromManifest(item.Manifest);
            if (credentialTarget is not null)
            {
                SetField(fields, "LoginTarget", credentialTarget);
                SetField(fields, "Headless", "true");
            }

            SetOutputParameters(packageName, fields, outputRoot);
            Assert.Null(PackageParameterForm.FindMissingRequired(fields));
            var overrides = PackageParameterForm.BuildOverrides(fields);

            using var service = new OperatorRunService(CreateRuntimeOptions(store));
            var outcome = await service.RunPackageAsync(
                packageDir,
                overrides,
                Path.Combine(outputRoot, "reports"));

            Assert.True(outcome.Success, outcome.OperatorMessage);
            Assert.NotNull(outcome.RunId);
            Assert.Equal(expectedOutputs, outcome.OutputFiles.Count);
            Assert.All(outcome.OutputFiles, path =>
            {
                Assert.True(File.Exists(path), path);
                Assert.StartsWith(outputRoot, path, StringComparison.OrdinalIgnoreCase);
            });
            Assert.NotNull(outcome.ReportPath);
            Assert.True(File.Exists(outcome.ReportPath));
        }
        finally
        {
            if (credentialTarget is not null)
            {
                store.Delete(credentialTarget);
            }
        }
    }

    [Theory]
    [InlineData(Bf1, "read_login_credential")]
    [InlineData(Bf2, "read_csv")]
    [InlineData(Bf3, "launch_client")]
    public async Task Runner_PackageFailure_ReturnsActionableMessageAndReport(string packageName, string expectedStepId)
    {
        var outputRoot = CreateTempDir("runner-failure");
        var packageDir = SamplePath($"samples/packages/{packageName}");
        var package = await new FlowPackageRepository(
            new FlowJsonRepository(SchemaPath()),
            ManifestSchemaPath()).LoadAsync(packageDir);
        var fields = PackageParameterForm.FromManifest(package.Manifest);
        SetOutputParameters(packageName, fields, outputRoot);

        switch (packageName)
        {
            case Bf1:
                SetField(fields, "LoginTarget", $"RpaPlatform.Tests/Missing/{Guid.NewGuid():N}");
                SetField(fields, "Headless", "true");
                break;
            case Bf2:
                SetField(fields, "InputCsv", Path.Combine(outputRoot, "missing.csv"));
                break;
            case Bf3:
                SetField(fields, "ClientPath", Path.Combine(outputRoot, "MissingClient.exe"));
                break;
        }

        using var service = new OperatorRunService(CreateRuntimeOptions(new WindowsCredentialStore()));
        var outcome = await service.RunPackageAsync(
            packageDir,
            PackageParameterForm.BuildOverrides(fields),
            Path.Combine(outputRoot, "reports"));

        Assert.False(outcome.Success);
        Assert.NotNull(outcome.OperatorMessage);
        Assert.Contains(expectedStepId, outcome.OperatorMessage);
        Assert.Contains("请联系工程师", outcome.OperatorMessage);
        Assert.NotNull(outcome.ReportPath);
        Assert.True(File.Exists(outcome.ReportPath));
    }

    [Theory]
    [InlineData(Bf1)]
    [InlineData(Bf2)]
    [InlineData(Bf3)]
    public async Task CliRunPackage_ThreeConsecutiveRuns_CreateIndependentSuccessfulReports(string packageName)
    {
        var store = new WindowsCredentialStore();
        var credentialTarget = packageName == Bf1 ? $"RpaPlatform.Tests/Cli/{Guid.NewGuid():N}" : null;
        var outputRoot = CreateTempDir("cli-three-runs");
        var reportDir = Path.Combine(outputRoot, "reports");

        try
        {
            if (credentialTarget is not null)
            {
                store.Set(credentialTarget, "ada", $"cli-{Guid.NewGuid():N}");
            }

            for (var i = 0; i < 3; i++)
            {
                var parameters = CreateCliParameters(packageName, outputRoot, i, credentialTarget);
                var result = await RunCliAsync(SamplePath($"samples/packages/{packageName}"), reportDir, parameters);
                Assert.True(result.ExitCode == 0, $"Exit={result.ExitCode}\n{result.StandardOutput}\n{result.StandardError}");
                AssertExpectedOutputs(packageName, outputRoot, i);
            }

            var jsonReports = Directory.GetFiles(reportDir, "*.json", SearchOption.TopDirectoryOnly);
            var markdownReports = Directory.GetFiles(reportDir, "*.md", SearchOption.TopDirectoryOnly);
            Assert.Equal(3, jsonReports.Length);
            Assert.Equal(3, markdownReports.Length);
            var runIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var report in jsonReports)
            {
                using var document = JsonDocument.Parse(await File.ReadAllTextAsync(report));
                Assert.True(document.RootElement.GetProperty("success").GetBoolean(), report);
                var runId = document.RootElement.GetProperty("runId").GetString();
                Assert.False(string.IsNullOrWhiteSpace(runId));
                Assert.True(runIds.Add(runId!));
                Assert.True(File.Exists(Path.ChangeExtension(report, ".md")));
            }
        }
        finally
        {
            if (credentialTarget is not null)
            {
                store.Delete(credentialTarget);
            }
        }
    }

    private static Dictionary<string, object?> CreateCliParameters(
        string packageName,
        string outputRoot,
        int runIndex,
        string? credentialTarget)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var runDir = Path.Combine(outputRoot, $"run-{runIndex}");
        switch (packageName)
        {
            case Bf1:
                parameters["LoginTarget"] = credentialTarget!;
                parameters["Headless"] = "true";
                parameters["ExportPath"] = Path.Combine(runDir, "bf1-result.json");
                break;
            case Bf2:
                parameters["OutputCsv"] = Path.Combine(runDir, "bf2-clean.csv");
                parameters["OutputExcel"] = Path.Combine(runDir, "bf2-clean.xlsx");
                break;
            case Bf3:
                parameters["ScreenshotPath"] = Path.Combine(runDir, "bf3-result.png");
                break;
        }

        return parameters;
    }

    private static void AssertExpectedOutputs(string packageName, string outputRoot, int runIndex)
    {
        var runDir = Path.Combine(outputRoot, $"run-{runIndex}");
        switch (packageName)
        {
            case Bf1:
                Assert.True(File.Exists(Path.Combine(runDir, "bf1-result.json")));
                break;
            case Bf2:
                Assert.True(File.Exists(Path.Combine(runDir, "bf2-clean.csv")));
                Assert.True(File.Exists(Path.Combine(runDir, "bf2-clean.xlsx")));
                break;
            case Bf3:
                Assert.True(File.Exists(Path.Combine(runDir, "bf3-result.png")));
                break;
        }
    }

    private static void SetOutputParameters(string packageName, List<PackageParameterField> fields, string outputRoot)
    {
        switch (packageName)
        {
            case Bf1:
                SetField(fields, "ExportPath", Path.Combine(outputRoot, "bf1-result.json"));
                break;
            case Bf2:
                SetField(fields, "OutputCsv", Path.Combine(outputRoot, "bf2-clean.csv"));
                SetField(fields, "OutputExcel", Path.Combine(outputRoot, "bf2-clean.xlsx"));
                break;
            case Bf3:
                SetField(fields, "ScreenshotPath", Path.Combine(outputRoot, "bf3-result.png"));
                break;
        }
    }

    private static void SetField(List<PackageParameterField> fields, string name, string value)
    {
        var field = fields.SingleOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(field);
        field!.Value = value;
    }

    private static async Task<CliResult> RunCliAsync(
        string packageDirectory,
        string reportDirectory,
        IReadOnlyDictionary<string, object?> parameters)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = RepoRoot(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(CliPath());
        startInfo.ArgumentList.Add("run-package");
        startInfo.ArgumentList.Add(packageDirectory);
        startInfo.ArgumentList.Add("--report-dir");
        startInfo.ArgumentList.Add(reportDirectory);
        foreach (var parameter in parameters)
        {
            startInfo.ArgumentList.Add("--param");
            startInfo.ArgumentList.Add($"{parameter.Key}={parameter.Value}");
        }

        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return new CliResult(process.ExitCode, await stdout, await stderr);
    }

    private static string CliPath()
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var path = Path.Combine(
            RepoRoot(),
            "src",
            "FlowRunnerCli",
            "bin",
            configuration,
            "net9.0-windows",
            "FlowRunnerCli.dll");
        Assert.True(File.Exists(path), path);
        return path;
    }

    private static RuntimeOptions CreateRuntimeOptions(ICredentialStore credentialStore) => new()
    {
        SchemaPath = SchemaPath(),
        ManifestSchemaPath = ManifestSchemaPath(),
        ScriptRoot = RepoRoot(),
        PythonCommand = "python",
        CredentialStore = credentialStore
    };

    private static PackageCatalog CreateCatalog() => new(new FlowPackageRepository(
        new FlowJsonRepository(SchemaPath()),
        ManifestSchemaPath()));

    private static string SchemaPath() => Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json");

    private static string ManifestSchemaPath() => Path.Combine(RepoRoot(), "src", "Persistence", "manifest.schema.json");

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static string CreateTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-operable-tests", prefix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private sealed record CliResult(int ExitCode, string StandardOutput, string StandardError);
}

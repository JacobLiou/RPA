using System.Text.Json.Nodes;
using FlowEngine;
using FlowRunnerGUI.Services;
using Persistence;
using Runtime;

namespace Tests;

public sealed class Runner_Tests
{
    [Fact]
    public async Task Catalog_ListsOnlyDirectoriesWithManifest()
    {
        var root = CreateTempDir("runner-catalog");
        using var host = CreateHost();
        var goodDir = Path.Combine(root, "hello-package");
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = CreateHelloFlow(),
            OutputDirectory = goodDir
        });

        // 原始 flow JSON（无 manifest）不得出现在操作员列表中
        var rawDir = Path.Combine(root, "raw-flow");
        Directory.CreateDirectory(rawDir);
        await CreateRepo().SaveAsync(CreateHelloFlow(), Path.Combine(rawDir, "main.json"));
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "not a package");

        var packages = await CreateCatalog().ListAsync(root);

        var item = Assert.Single(packages);
        Assert.Equal(goodDir, item.PackageDirectory);
        Assert.Equal("hello_flow", item.Manifest.PackageId);
        Assert.Equal("Hello Flow", item.Manifest.Name);
    }

    [Fact]
    public async Task Catalog_SkipsPackageWithBrokenManifest()
    {
        var root = CreateTempDir("runner-catalog-broken");
        using var host = CreateHost();
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = CreateHelloFlow(),
            OutputDirectory = Path.Combine(root, "good")
        });
        var broken = Path.Combine(root, "broken");
        Directory.CreateDirectory(broken);
        await File.WriteAllTextAsync(Path.Combine(broken, "manifest.json"), "{ not valid json");

        var packages = await CreateCatalog().ListAsync(root);

        Assert.Single(packages);
    }

    [Fact]
    public async Task Catalog_MissingRoot_ReturnsEmpty()
    {
        var missing = Path.Combine(Path.GetTempPath(), "rpa-runner-tests", "missing", Guid.NewGuid().ToString("N"));

        var packages = await CreateCatalog().ListAsync(missing);

        Assert.Empty(packages);
    }

    [Fact]
    public void ParameterForm_PrefillsDefaults_AndFlagsRequired()
    {
        var manifest = new FlowPackageManifest
        {
            PackageId = "p1",
            Name = "P1",
            Version = "1.0.0",
            EntryFlow = "flows/main.json",
            Parameters =
            [
                new FlowPackageParameter { Name = "InputCsv", DefaultValue = "assets/in.csv", Description = "输入文件" },
                new FlowPackageParameter { Name = "ApiKey", Required = true }
            ]
        };

        var fields = PackageParameterForm.FromManifest(manifest);

        Assert.Equal(2, fields.Count);
        Assert.Equal("InputCsv", fields[0].Name);
        Assert.Equal("assets/in.csv", fields[0].Value);
        Assert.False(fields[0].Required);
        Assert.Equal("输入文件", fields[0].Description);
        Assert.True(fields[1].Required);
        Assert.Null(fields[1].Value);
        Assert.Equal("ApiKey", PackageParameterForm.FindMissingRequired(fields));
    }

    [Fact]
    public void ParameterForm_BuildOverrides_OmitsEmptyOptional_KeepsEnteredValues()
    {
        var fields = new List<PackageParameterField>
        {
            new() { Name = "InputCsv", Value = "assets/in.csv" },
            new() { Name = "Optional", Value = "" },
            new() { Name = "ApiKey", Required = true, Value = "  secret  " }
        };

        var overrides = PackageParameterForm.BuildOverrides(fields);

        Assert.Equal("assets/in.csv", overrides["InputCsv"]);
        Assert.False(overrides.ContainsKey("Optional"));
        Assert.Equal("secret", overrides["ApiKey"]);
        Assert.Null(PackageParameterForm.FindMissingRequired(fields));
    }

    [Fact]
    public async Task OperatorRun_HelloPackage_Succeeds_WithReport()
    {
        var packageDir = CreateTempDir("runner-hello-pkg");
        var reportDir = CreateTempDir("runner-hello-reports");
        using var host = CreateHost();
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = CreateHelloFlow(),
            OutputDirectory = packageDir
        });

        using var service = CreateService();
        var outcome = await service.RunPackageAsync(
            packageDir,
            new Dictionary<string, object?> { ["UserName"] = "Ada" },
            reportDir);

        Assert.True(outcome.Success, outcome.OperatorMessage);
        Assert.Null(outcome.OperatorMessage);
        Assert.Equal("Hello Flow", outcome.FlowName);
        Assert.NotNull(outcome.ReportPath);
        Assert.True(File.Exists(outcome.ReportPath));
    }

    [Fact]
    public async Task OperatorRun_Bf2SamplePackage_ListsOutputFiles()
    {
        var packageDir = SamplePath("samples/packages/bf2-invoice-clean");
        var outDir = CreateTempDir("runner-bf2-out");
        var csvOut = Path.Combine(outDir, "clean.csv");
        var xlsxOut = Path.Combine(outDir, "clean.xlsx");

        using var service = CreateService();
        var outcome = await service.RunPackageAsync(
            packageDir,
            new Dictionary<string, object?>
            {
                ["OutputCsv"] = csvOut,
                ["OutputExcel"] = xlsxOut
            },
            CreateTempDir("runner-bf2-reports"));

        Assert.True(outcome.Success, outcome.OperatorMessage);
        Assert.Contains(csvOut, outcome.OutputFiles);
        Assert.Contains(xlsxOut, outcome.OutputFiles);
        Assert.All(outcome.OutputFiles, path => Assert.True(File.Exists(path)));
    }

    [Fact]
    public async Task OperatorRun_Bf2Package_DefaultOutputs_ResolveUnderPackageRoot()
    {
        // 默认输出是相对路径（demo-output/...）：必须落在包目录内，而不是进程工作目录
        var packageDir = CopyPackageToTemp(SamplePath("samples/packages/bf2-invoice-clean"));

        using var service = CreateService();
        var outcome = await service.RunPackageAsync(packageDir, null, CreateTempDir("runner-bf2-default-reports"));

        Assert.True(outcome.Success, outcome.OperatorMessage);
        Assert.Equal(2, outcome.OutputFiles.Count);
        Assert.All(outcome.OutputFiles, path =>
        {
            Assert.True(File.Exists(path));
            Assert.StartsWith(packageDir, path, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task OperatorRun_FailingFlow_ReturnsOperatorReadableMessage()
    {
        var packageDir = CreateTempDir("runner-fail-pkg");
        using var host = CreateHost();
        var flow = new FlowDefinition
        {
            FlowId = "fail_flow",
            Name = "Fail Flow",
            Version = "1.0.0",
            Steps =
            [
                new FlowStep
                {
                    Id = "check_total",
                    Type = "CallMethod",
                    Action = "AssertEquals",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["expected"] = JsonValue.Create("1"),
                        ["actual"] = JsonValue.Create("2")
                    }
                }
            ]
        };
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            OutputDirectory = packageDir
        });

        using var service = CreateService();
        var outcome = await service.RunPackageAsync(packageDir, null, CreateTempDir("runner-fail-reports"));

        Assert.False(outcome.Success);
        Assert.NotNull(outcome.OperatorMessage);
        Assert.Contains("请联系工程师", outcome.OperatorMessage);
        Assert.Contains("check_total", outcome.OperatorMessage);
        Assert.NotNull(outcome.ReportPath);
        Assert.True(File.Exists(outcome.ReportPath));
    }

    [Fact]
    public async Task OperatorRun_UnknownParameter_ReturnsOperatorMessage()
    {
        var packageDir = CreateTempDir("runner-unknown-param-pkg");
        using var host = CreateHost();
        await host.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = CreateHelloFlow(),
            OutputDirectory = packageDir
        });

        using var service = CreateService();
        var outcome = await service.RunPackageAsync(
            packageDir,
            new Dictionary<string, object?> { ["NotAParameter"] = "x" },
            CreateTempDir("runner-unknown-param-reports"));

        Assert.False(outcome.Success);
        Assert.NotNull(outcome.OperatorMessage);
        Assert.Contains("NotAParameter", outcome.OperatorMessage);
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
        SchemaPath = SchemaPath(),
        ScriptRoot = RepoRoot(),
        PythonCommand = "python"
    });

    private static PackageCatalog CreateCatalog() =>
        new(new FlowPackageRepository(CreateRepo(), ManifestSchemaPath()));

    private static OperatorRunService CreateService() => new(new RuntimeOptions
    {
        SchemaPath = SchemaPath(),
        ScriptRoot = RepoRoot(),
        PythonCommand = "python"
    });

    private static FlowJsonRepository CreateRepo() => new(SchemaPath());

    private static string SchemaPath() => Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json");

    private static string ManifestSchemaPath() => Path.Combine(RepoRoot(), "src", "Persistence", "manifest.schema.json");

    private static string CreateTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-runner-tests", prefix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string CopyPackageToTemp(string sourceDir)
    {
        var dest = CreateTempDir("runner-pkg-copy");
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(sourceDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }

        return dest;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

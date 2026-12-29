using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Persistence;
using Runtime;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .Build();

using var loggerFactory = LoggerFactory.Create(builder =>
{
    builder.SetMinimumLevel(LogLevel.Debug);
    builder.AddConsole();
    builder.AddFile(Path.Combine(AppContext.BaseDirectory, "logs", "rpa-{Date}.log"));
});

var logger = loggerFactory.CreateLogger("FlowRunnerCli");

if (args.Length == 0)
{
    PrintUsage();
    return 1;
}

var command = args[0].ToLowerInvariant();
if (command is not ("run" or "run-package" or "publish"))
{
    PrintUsage();
    return 1;
}

if (args.Length < 2)
{
    Console.WriteLine(command == "run-package" ? "Please provide package directory." : "Please provide flow path.");
    return 1;
}

if (command == "publish" && args.Length < 3)
{
    Console.WriteLine("Please provide package output directory.");
    return 1;
}

var targetPath = args[1];
var startIndex = ParseStartIndex(args);
var reportDir = ParseReportDir(args) ?? Path.Combine(Directory.GetCurrentDirectory(), "run-reports");
var parameters = ParseParameters(args);

var allowedRootDir = configuration["Script:AllowedRootDirectory"] ?? Directory.GetCurrentDirectory();
var pythonCommand = configuration["Script:PythonCommand"] ?? "python";

using var runtime = new RuntimeHost(new RuntimeOptions
{
    SchemaPath = Path.Combine(AppContext.BaseDirectory, "flow.schema.json"),
    ManifestSchemaPath = Path.Combine(AppContext.BaseDirectory, "manifest.schema.json"),
    PythonCommand = pythonCommand,
    ScriptRoot = allowedRootDir,
    LoggerFactory = loggerFactory
});

try
{
    if (command == "publish")
    {
        var flow = await runtime.LoadFlowAsync(targetPath);
        var package = await runtime.PublishPackageAsync(new FlowPackagePublishRequest
        {
            Flow = flow,
            SourceFlowPath = targetPath,
            OutputDirectory = args[2],
            AssetSearchRoots = [Directory.GetCurrentDirectory(), Path.GetDirectoryName(Path.GetFullPath(targetPath))!]
        });
        logger.LogInformation("Package published: {PackageId}, Path={PackagePath}", package.Manifest.PackageId, package.PackageDirectory);
        return 0;
    }

    RuntimeRunResult run;
    if (command == "run-package")
    {
        run = await runtime.RunPackageAsync(targetPath, new RuntimeRunRequest
        {
            StartStepIndex = startIndex,
            Parameters = parameters.Count == 0 ? null : parameters,
            ReportDirectory = reportDir
        });
    }
    else
    {
        var flow = await runtime.LoadFlowAsync(targetPath);
        run = await runtime.RunAsync(flow, new RuntimeRunRequest
        {
            StartStepIndex = startIndex,
            Parameters = parameters.Count == 0 ? null : parameters,
            ReportDirectory = reportDir
        });
    }

    logger.LogInformation("RunId: {RunId}, Success: {Success}", run.Result.RunId, run.Result.Success);
    logger.LogInformation("JSON report: {JsonPath}", run.JsonReportPath);
    logger.LogInformation("Markdown report: {MdPath}", run.MarkdownReportPath);

    return run.Result.Success ? 0 : 2;
}
catch (Exception ex)
{
    logger.LogError(ex, "CLI execution failed.");
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  publish <flowPath> <packageOutputDir>");
    Console.WriteLine("  run <flowPath> [--start-index N] [--report-dir dir] [--param key=value]");
    Console.WriteLine("  run-package <packageDir> [--start-index N] [--report-dir dir] [--param key=value]");
}

static int? ParseStartIndex(string[] args)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] == "--start-index" && int.TryParse(args[i + 1], out var value))
        {
            return value;
        }
    }

    return null;
}

static string? ParseReportDir(string[] args)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] == "--report-dir")
        {
            return args[i + 1];
        }
    }

    return null;
}

static Dictionary<string, object?> ParseParameters(string[] args)
{
    var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] != "--param")
        {
            continue;
        }

        var raw = args[i + 1];
        var separator = raw.IndexOf('=');
        if (separator <= 0)
        {
            continue;
        }

        values[raw[..separator]] = raw[(separator + 1)..];
    }

    return values;
}

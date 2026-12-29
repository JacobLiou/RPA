using System.Text.Json;
using System.Text.Json.Nodes;
using ActionSdk;
using FlowDesigner;
using FlowEngine;
using Microsoft.Extensions.Logging;
using Persistence;
using Runtime;

namespace Tests;

public sealed class Credential_Tests
{
    [Fact]
    public void WindowsCredentialStore_RoundtripAndDelete()
    {
        var store = new WindowsCredentialStore();
        var target = $"RpaPlatform.Tests/{Guid.NewGuid():N}";
        var password = $"test-secret-{Guid.NewGuid():N}";

        try
        {
            store.Set(target, "test-user", password);
            var credential = store.Get(target);

            Assert.Equal("test-user", credential.UserName);
            Assert.Equal(password, credential.Password.Reveal());
            Assert.Equal("***", credential.Password.ToString());
        }
        finally
        {
            store.Delete(target);
        }

        var ex = Assert.Throws<CredentialStoreException>(() => store.Get(target));
        Assert.Equal("CREDENTIAL_NOT_FOUND", ex.ErrorCode);
    }

    [Fact]
    public async Task GetCredential_ReturnsUserNameAndSecretPassword()
    {
        var store = new TestCredentialStore();
        store.Set("portal", "ada", "live-secret");
        var action = new GetCredentialAction(store);

        var result = await action.ExecuteAsync(new ActionRequest
        {
            StepId = "read_credential",
            StepName = "read_credential",
            Inputs = new Dictionary<string, object?> { ["target"] = "portal" }
        }, CancellationToken.None);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal("ada", result.Outputs["userName"]);
        var password = Assert.IsType<SecretString>(result.Outputs["password"]);
        Assert.Equal("live-secret", password.Reveal());
        Assert.Equal("***", password.ToString());

        store.Delete("portal");
        var missing = await action.ExecuteAsync(new ActionRequest
        {
            StepId = "read_missing_credential",
            StepName = "read_missing_credential",
            Inputs = new Dictionary<string, object?> { ["target"] = "portal" }
        }, CancellationToken.None);
        Assert.False(missing.Success);
        Assert.Equal("CREDENTIAL_NOT_FOUND", missing.ErrorCode);
    }

    [Fact]
    public void CredentialReference_WithoutStore_ReturnsExplicitError()
    {
        var ex = Assert.Throws<CredentialStoreException>(() => VariableResolver.ResolveInputString(
            "credential:portal",
            new Dictionary<string, object?>()));

        Assert.Equal("CREDENTIAL_STORE_NOT_CONFIGURED", ex.ErrorCode);
    }

    [Fact]
    public async Task Runtime_CredentialReference_ResolvesSecretAndMasksSnapshots()
    {
        var store = new TestCredentialStore();
        store.Set("portal", "ada", "reference-secret");
        using var host = CreateHost(store);
        var flow = new FlowDefinition
        {
            FlowId = "credential_reference",
            Name = "credential reference",
            Variables = new Dictionary<string, JsonNode?>
            {
                ["Password"] = JsonValue.Create("credential:portal")
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "copy_secret",
                    Type = "CallMethod",
                    Action = "SetVariable",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["name"] = JsonValue.Create("CopiedSecret"),
                        ["value"] = JsonValue.Create("{{Password}}")
                    }
                }
            ]
        };

        var run = await host.RunAsync(flow, new RuntimeRunRequest());

        Assert.True(run.Result.Success, run.Result.Steps.LastOrDefault()?.ErrorMessage);
        Assert.Contains(host.RegisteredActions, action => action.Name == "GetCredential");
        Assert.Equal("reference-secret", Assert.IsType<SecretString>(run.Context.Variables["Password"]).Reveal());
        Assert.Equal("reference-secret", Assert.IsType<SecretString>(run.Context.Variables["CopiedSecret"]).Reveal());
        var snapshots = JsonSerializer.Serialize(run.Result.Steps);
        Assert.DoesNotContain("reference-secret", snapshots);
    }

    [Fact]
    public void StudioCredentialService_SaveAndTestRead_ReturnsMaskedSecret()
    {
        var store = new TestCredentialStore();
        var service = new StudioCredentialService(store);

        service.Save("portal", "ada", "studio-secret");
        var credential = service.TestRead("portal");

        Assert.Equal("ada", credential.UserName);
        Assert.Equal("studio-secret", credential.Password.Reveal());
        Assert.Equal("***", credential.Password.ToString());
    }

    [Fact]
    public async Task StudioDebugSession_FinalVariableWatch_DoesNotExposePassword()
    {
        var store = new TestCredentialStore();
        store.Set("portal", "ada", "watch-secret");
        using var host = CreateHost(store);
        var session = new StudioDebugSession(host);
        var flow = new FlowDefinition
        {
            FlowId = "watch_secret",
            Name = "watch secret",
            Variables = new Dictionary<string, JsonNode?>
            {
                ["Password"] = JsonValue.Create("credential:portal")
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "delay",
                    Type = "CallMethod",
                    Action = "Delay",
                    Inputs = new Dictionary<string, JsonNode?> { ["milliseconds"] = JsonValue.Create(1) }
                }
            ]
        };

        var run = await session.RunAsync(flow, new StudioDebugOptions());

        Assert.True(run.Result.Success);
        Assert.Equal("***", session.VariableWatch["Password"]?.ToString());
        Assert.Equal("watch-secret", Assert.IsType<SecretString>(session.VariableWatch["Password"]).Reveal());
    }

    [Fact]
    public async Task Bf1_PackageRun_DoesNotLeakCredentialIntoPackageLogsSnapshotsOrReports()
    {
        var target = $"RpaPlatform.Tests/BF1/{Guid.NewGuid():N}";
        var password = $"bf1-secret-{Guid.NewGuid():N}";
        var store = new WindowsCredentialStore();
        var outputDir = CreateTempDir("bf1-secure-package");
        var provider = new CollectingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Debug)
            .AddProvider(provider));

        try
        {
            store.Set(target, "ada", password);
            using var host = CreateHost(store, loggerFactory);
            var flowPath = SamplePath("samples/bf1/flow.json");
            Assert.DoesNotContain("demo-pass", await File.ReadAllTextAsync(flowPath));
            var flow = await host.LoadFlowAsync(flowPath);
            await host.PublishPackageAsync(new FlowPackagePublishRequest
            {
                Flow = flow,
                SourceFlowPath = flowPath,
                OutputDirectory = outputDir,
                AssetSearchRoots = [RepoRoot()]
            });

            Assert.Equal("GetCredential", (await host.LoadPackageAsync(outputDir)).EntryFlow.Steps[0].Action);
            AssertPackageFilesDoNotContain(outputDir, password);
            AssertPackageFilesDoNotContain(outputDir, "demo-pass");

            var run = await host.RunPackageAsync(outputDir, new RuntimeRunRequest
            {
                Parameters = new Dictionary<string, object?>
                {
                    ["LoginTarget"] = target,
                    ["ExportPath"] = Path.Combine(outputDir, "out", "bf1-result.json"),
                    ["Headless"] = true
                },
                ReportDirectory = Path.Combine(outputDir, "reports")
            });

            Assert.True(run.Result.Success, FormatFailure(run.Result));
            Assert.Equal("ada", run.Context.Variables["UserName"]);
            Assert.Equal(password, Assert.IsType<SecretString>(run.Context.Variables["Password"]).Reveal());
            Assert.Equal("***", run.Context.Variables["Password"]?.ToString());
            Assert.DoesNotContain(password, JsonSerializer.Serialize(run.Result.Steps));
            Assert.DoesNotContain(password, provider.AllText);
            Assert.NotNull(run.JsonReportPath);
            Assert.NotNull(run.MarkdownReportPath);
            Assert.DoesNotContain(password, await File.ReadAllTextAsync(run.JsonReportPath!));
            Assert.DoesNotContain(password, await File.ReadAllTextAsync(run.MarkdownReportPath!));
            AssertPackageFilesDoNotContain(outputDir, password);
        }
        finally
        {
            store.Delete(target);
        }
    }

    private static RuntimeHost CreateHost(TestCredentialStore store, ILoggerFactory? loggerFactory = null) =>
        CreateHost((ICredentialStore)store, loggerFactory);

    private static RuntimeHost CreateHost(ICredentialStore store, ILoggerFactory? loggerFactory = null) => new(new RuntimeOptions
    {
        SchemaPath = Path.Combine(RepoRoot(), "src", "Persistence", "flow.schema.json"),
        ScriptRoot = RepoRoot(),
        PythonCommand = "python",
        CredentialStore = store,
        LoggerFactory = loggerFactory
    });

    private static void AssertPackageFilesDoNotContain(string packageDirectory, string secret)
    {
        foreach (var path in Directory.EnumerateFiles(packageDirectory, "*", SearchOption.AllDirectories)
                     .Where(path => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                                    path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                                    path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.DoesNotContain(secret, File.ReadAllText(path));
        }
    }

    private static string FormatFailure(FlowRunResult result)
    {
        var failed = result.Steps.LastOrDefault(s => s.Status != StepStatus.Success);
        return failed is null ? "no failed step" : $"{failed.StepId} {failed.ErrorCode} {failed.ErrorMessage}";
    }

    private static string CreateTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rpa-credential-tests", prefix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SamplePath(string relative) => Path.Combine(RepoRoot(), relative);

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
}

internal sealed class TestCredentialStore : ICredentialStore
{
    private readonly Dictionary<string, CredentialEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public CredentialEntry Get(string target)
    {
        if (!_entries.TryGetValue(target, out var entry))
        {
            throw new CredentialStoreException("CREDENTIAL_NOT_FOUND", $"Credential '{target}' was not found.");
        }

        return new CredentialEntry(entry.UserName, new SecretString(entry.Password.Reveal()));
    }

    public void Set(string target, string userName, string password)
    {
        _entries[target] = new CredentialEntry(userName, new SecretString(password));
    }

    public void Delete(string target) => _entries.Remove(target);
}

internal sealed class CollectingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _messages = [];
    private readonly object _sync = new();

    public string AllText
    {
        get
        {
            lock (_sync)
            {
                return string.Join(Environment.NewLine, _messages);
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new CollectingLogger(this);

    public void Dispose()
    {
    }

    private void Add(string message)
    {
        lock (_sync)
        {
            _messages.Add(message);
        }
    }

    private sealed class CollectingLogger : ILogger
    {
        private readonly CollectingLoggerProvider _provider;

        public CollectingLogger(CollectingLoggerProvider provider) => _provider = provider;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            _provider.Add($"{formatter(state, exception)}{exception}");
        }
    }
}

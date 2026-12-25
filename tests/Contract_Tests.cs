using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ActionBuiltin;
using ActionSdk;
using FlowEngine;
using FlowDesigner;
using Persistence;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Tests;

public sealed class Contract_Tests
{
    [Fact]
    public async Task Schema_LoadsInvokeFlowSample()
    {
        var repo = CreateRepo();
        var flow = await repo.LoadAsync(SamplePath("samples/flow-08-subflow-parent.json"));
        Assert.Equal("InvokeFlow", flow.Steps[0].Type);
        Assert.Equal("flow-08-subflow-child.json", flow.Steps[0].Inputs["flowPath"]?.ToString());
    }

    [Fact]
    public async Task Schema_AllowsSelectorObjectInInputs()
    {
        var tempDir = CreateTempDir();
        var repo = new FlowJsonRepository(CopySchemaTo(tempDir));
        var path = Path.Combine(tempDir, "selector-flow.json");
        await File.WriteAllTextAsync(path, """
            {
              "flowId": "selector_flow",
              "name": "selector",
              "version": "1.0.0",
              "steps": [
                {
                  "id": "click_login",
                  "type": "CallMethod",
                  "action": "WebClick",
                  "inputs": {
                    "selector": { "by": "css", "value": "#login", "timeoutMs": 5000 }
                  }
                }
              ]
            }
            """);

        var loaded = await repo.LoadAsync(path);
        var selector = Assert.IsType<JsonObject>(loaded.Steps[0].Inputs["selector"]);
        Assert.Equal("css", selector["by"]?.ToString());
    }

    [Fact]
    public async Task Schema_RejectsUnknownStepProperty()
    {
        var tempDir = CreateTempDir();
        var repo = new FlowJsonRepository(CopySchemaTo(tempDir));
        var path = Path.Combine(tempDir, "bad-step.json");
        await File.WriteAllTextAsync(path, """
            {
              "flowId": "bad",
              "name": "bad",
              "version": "1.0.0",
              "steps": [
                { "id": "s1", "type": "CallMethod", "unexpected": true }
              ]
            }
            """);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.LoadAsync(path));
    }

    [Fact]
    public void SecretString_HidesValueInTextAndJson()
    {
        var secret = new SecretString("s3cret-value");
        Assert.Equal("***", secret.ToString());
        Assert.Equal("s3cret-value", secret.Reveal());
        Assert.DoesNotContain("s3cret-value", JsonSerializer.Serialize(secret));
        Assert.Contains("***", JsonSerializer.Serialize(secret));
    }

    [Fact]
    public void SnapshotSanitizer_MasksSecretAndSensitiveKeys()
    {
        var sanitized = SnapshotSanitizer.Sanitize(new Dictionary<string, object?>
        {
            ["UserName"] = "Ada",
            ["Password"] = "plain-password",
            ["ApiToken"] = new SecretString("token-value"),
            ["headers"] = new Dictionary<string, object?>
            {
                ["Authorization"] = "Bearer abc",
                ["Accept"] = "application/json"
            }
        });

        Assert.Equal("Ada", sanitized["UserName"]);
        Assert.Equal("***", sanitized["Password"]);
        Assert.Equal("***", sanitized["ApiToken"]?.ToString());
        var headers = Assert.IsType<Dictionary<string, object?>>(sanitized["headers"]);
        Assert.Equal("***", headers["Authorization"]);
        Assert.Equal("application/json", headers["Accept"]);
    }

    [Fact]
    public async Task Engine_KeepsSecretForActions_ButSanitizesSnapshotsAndReports()
    {
        string? seenPassword = null;
        var registry = new ActionRegistry();
        registry.Register(new CaptureSecretAction(value => seenPassword = value));
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Variables["Password"] = new SecretString("live-password");

        var flow = new FlowDefinition
        {
            FlowId = "secret_flow",
            Name = "secret",
            Steps =
            [
                new FlowStep
                {
                    Id = "use_secret",
                    Type = "CallMethod",
                    Action = "CaptureSecret",
                    Inputs = new Dictionary<string, JsonNode?>
                    {
                        ["password"] = JsonValue.Create("{{Password}}")
                    }
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);
        Assert.True(result.Success);
        Assert.Equal("live-password", seenPassword);
        Assert.Equal("live-password", ((SecretString)context.Variables["Password"]!).Reveal());

        var snapshotJson = JsonSerializer.Serialize(result.Steps[0].VariableSnapshot);
        var inputJson = JsonSerializer.Serialize(result.Steps[0].InputSnapshot);
        Assert.DoesNotContain("live-password", snapshotJson);
        Assert.DoesNotContain("live-password", inputJson);

        var reportDir = CreateTempDir();
        var writer = new RunReportWriter();
        var jsonPath = await writer.WriteJsonAsync(result, reportDir);
        var mdPath = await writer.WriteMarkdownAsync(result, reportDir);
        Assert.DoesNotContain("live-password", await File.ReadAllTextAsync(jsonPath));
        Assert.DoesNotContain("live-password", await File.ReadAllTextAsync(mdPath));
    }

    [Fact]
    public async Task HttpRequest_SendsRevealedSecretHeader()
    {
        var prefix = $"http://127.0.0.1:{GetFreePort()}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        var server = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var auth = ctx.Request.Headers["Authorization"];
            var buffer = Encoding.UTF8.GetBytes(auth ?? string.Empty);
            ctx.Response.StatusCode = 200;
            await ctx.Response.OutputStream.WriteAsync(buffer);
            ctx.Response.Close();
        });

        var action = new HttpRequestAction();
        var result = await action.ExecuteAsync(new ActionRequest
        {
            StepId = "http",
            StepName = "http",
            Inputs = new Dictionary<string, object?>
            {
                ["url"] = prefix,
                ["headers"] = new Dictionary<string, object?>
                {
                    ["Authorization"] = new SecretString("Bearer live-token")
                }
            }
        }, CancellationToken.None);

        await server;
        listener.Stop();

        Assert.True(result.Success);
        Assert.Equal("Bearer live-token", result.Outputs["body"]?.ToString());
    }

    [Fact]
    public void FlowDocumentMapper_PreservesIdentityAndVariables()
    {
        var loaded = new FlowDefinition
        {
            FlowId = "flow_03_foreach",
            Name = "ForEach Flow",
            Version = "1.2.3",
            Variables = new Dictionary<string, JsonNode?>
            {
                ["Items"] = JsonNode.Parse("""["A","B"]""")
            },
            Steps = [new FlowStep { Id = "step_loop", Type = "ForEach" }]
        };

        var rebuilt = new FlowDefinition
        {
            FlowId = "designer_flow",
            Name = "Designer Flow",
            Version = "1.0.0",
            Variables = new Dictionary<string, JsonNode?>(),
            Steps = [new FlowStep { Id = "step_loop", Type = "ForEach" }]
        };

        var saved = FlowDocumentMapper.PreserveIdentity(rebuilt, loaded);
        Assert.Equal("flow_03_foreach", saved.FlowId);
        Assert.Equal("ForEach Flow", saved.Name);
        Assert.Equal("1.2.3", saved.Version);
        Assert.Equal("""["A","B"]""", saved.Variables["Items"]?.ToJsonString());
        Assert.Equal("step_loop", saved.Steps[0].Id);
    }

    private static FlowJsonRepository CreateRepo()
    {
        var schema = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "Persistence", "flow.schema.json"));
        return new FlowJsonRepository(schema);
    }

    private static string SamplePath(string relative)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        return Path.Combine(root, relative);
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "rpa-contract-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CopySchemaTo(string targetDir)
    {
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "Persistence", "flow.schema.json"));
        var destination = Path.Combine(targetDir, "flow.schema.json");
        File.Copy(source, destination, true);
        return destination;
    }

    private static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class CaptureSecretAction : IActionHandler
    {
        private readonly Action<string?> _capture;
        public CaptureSecretAction(Action<string?> capture) => _capture = capture;
        public string Name => "CaptureSecret";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            var value = request.Inputs["password"];
            _capture(value is SecretString secret ? secret.Reveal() : value?.ToString());
            return Task.FromResult(ActionResult.Ok());
        }
    }
}

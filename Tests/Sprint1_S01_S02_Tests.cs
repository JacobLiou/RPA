using ActionSdk;
using FlowEngine;
using FlowExecutionContext = FlowEngine.ExecutionContext;

namespace Tests;

/// <summary>S1-01 SharedState + S1-02 IExecutionListener</summary>
public sealed class Sprint1_S01_S02_Tests
{
    #region S1-01 SharedState

    [Fact]
    public async Task SharedState_WrittenByAction_IsVisibleToLaterAction()
    {
        var registry = new ActionRegistry();
        registry.Register(new SharedStateWriteAction());
        registry.Register(new SharedStateReadAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "shared_state_rw",
            Name = "shared state",
            Steps =
            [
                new FlowStep { Id = "write", Type = "CallMethod", Action = "SharedStateWrite" },
                new FlowStep
                {
                    Id = "read",
                    Type = "CallMethod",
                    Action = "SharedStateRead",
                    Outputs = new Dictionary<string, string> { ["value"] = "SharedSeen" }
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);

        Assert.True(result.Success);
        // Value was visible to the later action (mapped via outputs); SharedState is cleared after run.
        Assert.Equal("hello-shared", context.Variables["SharedSeen"]);
        Assert.Empty(context.SharedState);
    }

    [Fact]
    public async Task SharedState_Disposable_IsDisposedOnSuccessPath()
    {
        var disposable = new TrackingDisposable();
        var registry = new ActionRegistry();
        registry.Register(new SharedStatePutDisposableAction(disposable));
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "dispose_ok",
            Name = "dispose ok",
            Steps =
            [
                new FlowStep { Id = "put", Type = "CallMethod", Action = "SharedStatePutDisposable" }
            ]
        };

        var result = await runner.RunAsync(flow, context);

        Assert.True(result.Success);
        Assert.Equal(1, disposable.DisposeCount);
        Assert.Empty(context.SharedState);
    }

    [Fact]
    public async Task SharedState_Disposable_IsDisposedOnFailureStopPath()
    {
        var disposable = new TrackingDisposable();
        var registry = new ActionRegistry();
        registry.Register(new SharedStatePutDisposableAction(disposable));
        registry.Register(new AlwaysFailAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "dispose_fail",
            Name = "dispose fail",
            Steps =
            [
                new FlowStep { Id = "put", Type = "CallMethod", Action = "SharedStatePutDisposable" },
                new FlowStep
                {
                    Id = "fail",
                    Type = "CallMethod",
                    Action = "AlwaysFailAction",
                    OnError = OnErrorStrategy.Stop
                }
            ]
        };

        var result = await runner.RunAsync(flow, context);

        Assert.False(result.Success);
        Assert.Equal(1, disposable.DisposeCount);
        Assert.Empty(context.SharedState);
    }

    [Fact]
    public async Task SharedState_Disposable_IsDisposedOnRequestStopPath()
    {
        var disposable = new TrackingDisposable();
        var registry = new ActionRegistry();
        registry.Register(new SharedStatePutDisposableAction(disposable));
        registry.Register(new NoOpAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.OnStepCompleted = r =>
        {
            if (r.StepId == "put")
            {
                context.RequestStop();
            }
        };

        var flow = new FlowDefinition
        {
            FlowId = "dispose_stop",
            Name = "dispose stop",
            Steps =
            [
                new FlowStep { Id = "put", Type = "CallMethod", Action = "SharedStatePutDisposable" },
                new FlowStep { Id = "never", Type = "CallMethod", Action = "NoOp" }
            ]
        };

        await runner.RunAsync(flow, context);

        Assert.Equal(1, disposable.DisposeCount);
        Assert.Empty(context.SharedState);
        Assert.Single(context.StepResults); // second step never ran
    }

    [Fact]
    public async Task SharedState_PassedByReference_SameInstanceAsContext()
    {
        var registry = new ActionRegistry();
        registry.Register(new SharedStateCaptureRefAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();

        var flow = new FlowDefinition
        {
            FlowId = "shared_ref",
            Name = "shared ref",
            Steps =
            [
                new FlowStep { Id = "capture", Type = "CallMethod", Action = "SharedStateCaptureRef" }
            ]
        };

        await runner.RunAsync(flow, context);

        Assert.Same(context.SharedState, SharedStateCaptureRefAction.Captured);
    }

    #endregion

    #region S1-02 IExecutionListener

    [Fact]
    public async Task Listener_ReceivesOrderedEvents_ForSingleStepFlow()
    {
        var listener = new RecordingListener();
        var registry = new ActionRegistry();
        registry.Register(new NoOpAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Listeners.Add(listener);

        var flow = new FlowDefinition
        {
            FlowId = "listener_order",
            Name = "listener order",
            Steps = [new FlowStep { Id = "s1", Type = "CallMethod", Action = "NoOp", Name = "Step One" }]
        };

        await runner.RunAsync(flow, context);

        Assert.Equal(
            ["FlowStart", "BeforeStep:s1", "AfterStep:s1", "FlowEnd"],
            listener.Events);
    }

    [Fact]
    public async Task Listener_TwoListeners_BothReceiveAllEvents()
    {
        var a = new RecordingListener();
        var b = new RecordingListener();
        var registry = new ActionRegistry();
        registry.Register(new NoOpAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Listeners.Add(a);
        context.Listeners.Add(b);

        var flow = new FlowDefinition
        {
            FlowId = "two_listeners",
            Name = "two listeners",
            Steps = [new FlowStep { Id = "s1", Type = "CallMethod", Action = "NoOp" }]
        };

        await runner.RunAsync(flow, context);

        Assert.Equal(a.Events, b.Events);
        Assert.Contains("FlowStart", a.Events);
        Assert.Contains("FlowEnd", a.Events);
    }

    [Fact]
    public async Task Listener_ThrowingListener_DoesNotBreakFlowOrOtherListeners()
    {
        var good = new RecordingListener();
        var registry = new ActionRegistry();
        registry.Register(new NoOpAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Listeners.Add(new ThrowingListener());
        context.Listeners.Add(good);

        var flow = new FlowDefinition
        {
            FlowId = "throwing_listener",
            Name = "throwing listener",
            Steps = [new FlowStep { Id = "s1", Type = "CallMethod", Action = "NoOp" }]
        };

        var result = await runner.RunAsync(flow, context);

        Assert.True(result.Success);
        Assert.Equal(["FlowStart", "BeforeStep:s1", "AfterStep:s1", "FlowEnd"], good.Events);
    }

    [Fact]
    public async Task Listener_NestedIfChildSteps_AlsoFireBeforeAfter()
    {
        var listener = new RecordingListener();
        var registry = new ActionRegistry();
        registry.Register(new NoOpAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext();
        context.Listeners.Add(listener);

        var flow = new FlowDefinition
        {
            FlowId = "nested_listener",
            Name = "nested listener",
            Variables = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
            {
                ["Flag"] = System.Text.Json.Nodes.JsonValue.Create(true)
            },
            Steps =
            [
                new FlowStep
                {
                    Id = "if1",
                    Type = "If",
                    Inputs = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        ["condition"] = System.Text.Json.Nodes.JsonValue.Create("{{Flag}}")
                    },
                    ThenSteps =
                    [
                        new FlowStep { Id = "then1", Type = "CallMethod", Action = "NoOp" }
                    ]
                }
            ]
        };

        await runner.RunAsync(flow, context);

        Assert.Contains("BeforeStep:if1", listener.Events);
        Assert.Contains("AfterStep:if1", listener.Events);
        Assert.Contains("BeforeStep:then1", listener.Events);
        Assert.Contains("AfterStep:then1", listener.Events);
    }

    [Fact]
    public async Task Legacy_OnStepCompleted_StillFires_AlongsideListeners()
    {
        var listener = new RecordingListener();
        StepExecutionResult? legacyResult = null;
        var registry = new ActionRegistry();
        registry.Register(new NoOpAction());
        var runner = new FlowRunner(registry);
        var context = new FlowExecutionContext
        {
            OnStepCompleted = r => legacyResult = r
        };
        context.Listeners.Add(listener);

        var flow = new FlowDefinition
        {
            FlowId = "legacy_callback",
            Name = "legacy",
            Steps = [new FlowStep { Id = "s1", Type = "CallMethod", Action = "NoOp" }]
        };

        await runner.RunAsync(flow, context);

        Assert.NotNull(legacyResult);
        Assert.Equal("s1", legacyResult!.StepId);
        Assert.Contains("AfterStep:s1", listener.Events);
    }

    #endregion

    #region Test doubles

    private sealed class TrackingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class SharedStateWriteAction : IActionHandler
    {
        public string Name => "SharedStateWrite";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            request.SharedState["demo:token"] = "hello-shared";
            return Task.FromResult(ActionResult.Ok());
        }
    }

    private sealed class SharedStateReadAction : IActionHandler
    {
        public string Name => "SharedStateRead";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            if (!request.SharedState.TryGetValue("demo:token", out var value))
            {
                return Task.FromResult(ActionResult.Fail("MISSING", "shared key not found"));
            }

            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?>
            {
                ["value"] = value
            }));
        }
    }

    private sealed class SharedStatePutDisposableAction(TrackingDisposable disposable) : IActionHandler
    {
        public string Name => "SharedStatePutDisposable";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            request.SharedState["demo:resource"] = disposable;
            return Task.FromResult(ActionResult.Ok());
        }
    }

    private sealed class SharedStateCaptureRefAction : IActionHandler
    {
        public static Dictionary<string, object?>? Captured;
        public string Name => "SharedStateCaptureRef";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
        {
            Captured = request.SharedState;
            return Task.FromResult(ActionResult.Ok());
        }
    }

    private sealed class AlwaysFailAction : IActionHandler
    {
        public string Name => "AlwaysFailAction";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
            => Task.FromResult(ActionResult.Fail("FAIL", "always"));
    }

    private sealed class NoOpAction : IActionHandler
    {
        public string Name => "NoOp";
        public ActionMetadata Metadata => new() { Name = Name, DisplayName = Name, Description = Name };

        public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
            => Task.FromResult(ActionResult.Ok());
    }

    private sealed class RecordingListener : IExecutionListener
    {
        public List<string> Events { get; } = [];

        public Task OnFlowStartAsync(FlowDefinition flow, FlowExecutionContext context, CancellationToken ct)
        {
            Events.Add("FlowStart");
            return Task.CompletedTask;
        }

        public Task OnBeforeStepAsync(FlowStep step, FlowExecutionContext context, CancellationToken ct)
        {
            Events.Add($"BeforeStep:{step.Id}");
            return Task.CompletedTask;
        }

        public Task OnAfterStepAsync(FlowStep step, StepExecutionResult result, FlowExecutionContext context, CancellationToken ct)
        {
            Events.Add($"AfterStep:{step.Id}");
            return Task.CompletedTask;
        }

        public Task OnFlowEndAsync(FlowRunResult result, FlowExecutionContext context, CancellationToken ct)
        {
            Events.Add("FlowEnd");
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingListener : IExecutionListener
    {
        public Task OnFlowStartAsync(FlowDefinition flow, FlowExecutionContext context, CancellationToken ct)
            => throw new InvalidOperationException("boom-start");

        public Task OnBeforeStepAsync(FlowStep step, FlowExecutionContext context, CancellationToken ct)
            => throw new InvalidOperationException("boom-before");

        public Task OnAfterStepAsync(FlowStep step, StepExecutionResult result, FlowExecutionContext context, CancellationToken ct)
            => throw new InvalidOperationException("boom-after");

        public Task OnFlowEndAsync(FlowRunResult result, FlowExecutionContext context, CancellationToken ct)
            => throw new InvalidOperationException("boom-end");
    }

    #endregion
}

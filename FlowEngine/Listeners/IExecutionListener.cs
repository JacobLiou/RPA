namespace FlowEngine;

/// <summary>
/// 流程执行监听器。默认接口实现：监听器只覆盖关心的事件即可。
/// 单个 listener 异常由引擎隔离捕获，不影响流程与其他 listener。
/// </summary>
public interface IExecutionListener
{
    Task OnFlowStartAsync(FlowDefinition flow, ExecutionContext context, CancellationToken ct)
        => Task.CompletedTask;

    Task OnBeforeStepAsync(FlowStep step, ExecutionContext context, CancellationToken ct)
        => Task.CompletedTask;

    Task OnAfterStepAsync(FlowStep step, StepExecutionResult result, ExecutionContext context, CancellationToken ct)
        => Task.CompletedTask;

    Task OnFlowEndAsync(FlowRunResult result, ExecutionContext context, CancellationToken ct)
        => Task.CompletedTask;
}

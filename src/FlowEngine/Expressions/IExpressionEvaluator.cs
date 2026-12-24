namespace FlowEngine;

public interface IExpressionEvaluator
{
    object? Evaluate(string expression, IReadOnlyDictionary<string, object?> variables);
}

public sealed class RpaExpressionException : Exception
{
    public string ErrorCode { get; }

    public RpaExpressionException(string errorCode, string message, Exception? inner = null)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }
}

using System.Dynamic;
using System.Globalization;
using DynamicExpresso;
using DynamicExpresso.Exceptions;

namespace FlowEngine;

public sealed class DynamicExpressoEvaluator : IExpressionEvaluator
{
    public object? Evaluate(string expression, IReadOnlyDictionary<string, object?> variables)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new RpaExpressionException(ErrorCodes.ExprParseError, "Expression is empty.");
        }

        try
        {
            var interpreter = new Interpreter(InterpreterOptions.DefaultCaseInsensitive);
            RegisterFunctions(interpreter);

            foreach (var kv in variables)
            {
                var value = ToExpressoValue(kv.Value);
                // DynamicExpresso rejects null typed as object without type hint; use object? via SetVariable overload.
                if (value is null)
                {
                    interpreter.SetVariable(kv.Key, null, typeof(object));
                }
                else
                {
                    interpreter.SetVariable(kv.Key, value);
                }
            }

            return interpreter.Eval(expression.Trim());
        }
        catch (RpaExpressionException)
        {
            throw;
        }
        catch (UnknownIdentifierException ex)
        {
            throw new RpaExpressionException(
                ErrorCodes.VariableNotFound,
                $"{ErrorCodes.VariableNotFound}:{ex.Identifier}",
                ex);
        }
        catch (ParseException ex)
        {
            throw new RpaExpressionException(
                ErrorCodes.ExprParseError,
                $"Failed to parse expression '{expression}': {ex.Message}",
                ex);
        }
        catch (Exception ex)
        {
            throw new RpaExpressionException(
                ErrorCodes.ExprEvalError,
                $"Failed to evaluate expression '{expression}': {ex.Message}",
                ex);
        }
    }

    private static void RegisterFunctions(Interpreter interpreter)
    {
        interpreter.SetFunction("len", (Func<object?, int>)(x => x switch
        {
            null => 0,
            string s => s.Length,
            System.Collections.ICollection c => c.Count,
            System.Collections.IEnumerable e => e.Cast<object?>().Count(),
            _ => x.ToString()?.Length ?? 0
        }));

        interpreter.SetFunction("contains", (Func<object?, object?, bool>)((haystack, needle) =>
        {
            if (haystack is null || needle is null)
            {
                return false;
            }

            return haystack.ToString()!.Contains(needle.ToString()!, StringComparison.OrdinalIgnoreCase);
        }));

        interpreter.SetFunction("startsWith", (Func<object?, object?, bool>)((s, prefix) =>
            s?.ToString()?.StartsWith(prefix?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase) == true));

        interpreter.SetFunction("endsWith", (Func<object?, object?, bool>)((s, suffix) =>
            s?.ToString()?.EndsWith(suffix?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase) == true));

        interpreter.SetFunction("toInt", (Func<object?, int>)(x =>
            Convert.ToInt32(x, CultureInfo.InvariantCulture)));

        interpreter.SetFunction("toDouble", (Func<object?, double>)(x =>
            Convert.ToDouble(x, CultureInfo.InvariantCulture)));

        interpreter.SetFunction("toString", (Func<object?, string>)(x => x?.ToString() ?? string.Empty));

        interpreter.SetFunction("now", (Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));

        interpreter.SetFunction("isNull", (Func<object?, bool>)(x => x is null));

        interpreter.SetFunction("coalesce", (Func<object?, object?, object?>)((a, b) => a ?? b));

        interpreter.SetFunction("isNumber", (Func<object?, bool>)(x =>
            double.TryParse(x?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out _)));

        interpreter.SetFunction("append", (Func<object?, object?, object?>)Append);
    }

    private static object? Append(object? list, object? item)
    {
        if (list is System.Collections.IList mutable)
        {
            mutable.Add(item);
            return list;
        }

        var created = new List<object?>();
        if (list is System.Collections.IEnumerable enumerable and not string)
        {
            foreach (var existing in enumerable)
            {
                created.Add(existing);
            }
        }

        created.Add(item);
        return created;
    }

    private static object? ToExpressoValue(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value is System.Text.Json.JsonElement jsonElement)
        {
            value = VariableResolver.UnwrapJsonElement(jsonElement);
            if (value is null)
            {
                return null;
            }
        }

        if (value is IDictionary<string, object?> dict)
        {
            return ToExpando(dict);
        }

        if (value is IDictionary<string, object> dict2)
        {
            var mapped = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in dict2)
            {
                mapped[kv.Key] = kv.Value;
            }

            return ToExpando(mapped);
        }

        return value;
    }

    private static ExpandoObject ToExpando(IDictionary<string, object?> source)
    {
        var expando = new ExpandoObject();
        var bag = (IDictionary<string, object?>)expando;
        foreach (var kv in source)
        {
            bag[kv.Key] = ToExpressoValue(kv.Value);
        }

        return expando;
    }
}

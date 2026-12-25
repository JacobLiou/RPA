using System.Globalization;
using ActionSdk;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;

namespace ActionData;

internal static class TableActionSupport
{
    public static string? ReadPath(ActionRequest request)
    {
        return request.Inputs.TryGetValue("path", out var value) ? value?.ToString() : null;
    }

    public static ActionResult MissingFile(string path)
    {
        return ActionResult.Fail(
            "FILE_NOT_FOUND",
            $"File '{path}' was not found.",
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["location"] = path
            });
    }

    public static List<Dictionary<string, object?>> ReadRows(object? raw)
    {
        var rows = new List<Dictionary<string, object?>>();
        if (raw is null)
        {
            return rows;
        }

        if (raw is IEnumerable<object?> objects)
        {
            foreach (var item in objects)
            {
                rows.Add(ToRow(item));
            }

            return rows;
        }

        if (raw is System.Collections.IEnumerable enumerable && raw is not string)
        {
            foreach (var item in enumerable)
            {
                rows.Add(ToRow(item));
            }
        }

        return rows;
    }

    public static List<object?> ToObjectList(IEnumerable<Dictionary<string, object?>> rows)
    {
        return rows.Cast<object?>().ToList();
    }

    public static IReadOnlyList<string> CollectHeaders(IReadOnlyList<Dictionary<string, object?>> rows)
    {
        var headers = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            foreach (var key in row.Keys)
            {
                if (seen.Add(key))
                {
                    headers.Add(key);
                }
            }
        }

        return headers;
    }

    public static void EnsureDirectory(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static Dictionary<string, object?> ToRow(object? item)
    {
        if (item is Dictionary<string, object?> dict)
        {
            return new Dictionary<string, object?>(dict, StringComparer.OrdinalIgnoreCase);
        }

        if (item is IDictionary<string, object?> generic)
        {
            return new Dictionary<string, object?>(generic, StringComparer.OrdinalIgnoreCase);
        }

        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["value"] = item
        };
    }
}

[RpaAction("ReadCsv")]
public sealed class ReadCsvAction : IActionHandler
{
    public string Name => "ReadCsv";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Read CSV",
        Description = "Read a CSV file into row dictionaries.",
        Inputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }],
        Outputs =
        [
            new ActionParameterDefinition { Name = "rows", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "rowCount", Type = "int", Required = true }
        ]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var path = TableActionSupport.ReadPath(request);
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "path is required."));
        }

        if (!File.Exists(path))
        {
            return Task.FromResult(TableActionSupport.MissingFile(path));
        }

        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            MissingFieldFound = null,
            HeaderValidated = null,
            TrimOptions = TrimOptions.Trim
        };

        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, config);
        csv.Read();
        csv.ReadHeader();
        var headers = csv.HeaderRecord ?? [];
        var rows = new List<Dictionary<string, object?>>();
        while (csv.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in headers)
            {
                row[header] = csv.GetField(header);
            }

            rows.Add(row);
        }

        return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?>
        {
            ["rows"] = TableActionSupport.ToObjectList(rows),
            ["rowCount"] = rows.Count
        }));
    }
}

[RpaAction("WriteCsv")]
public sealed class WriteCsvAction : IActionHandler
{
    public string Name => "WriteCsv";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Write CSV",
        Description = "Write row dictionaries to a CSV file.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "rows", Type = "object", Required = true }
        ],
        Outputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var path = TableActionSupport.ReadPath(request);
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "path is required."));
        }

        request.Inputs.TryGetValue("rows", out var rawRows);
        var rows = TableActionSupport.ReadRows(rawRows);
        var headers = TableActionSupport.CollectHeaders(rows);
        TableActionSupport.EnsureDirectory(path);

        using var writer = new StreamWriter(path);
        using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        foreach (var header in headers)
        {
            csv.WriteField(header);
        }

        csv.NextRecord();
        foreach (var row in rows)
        {
            foreach (var header in headers)
            {
                row.TryGetValue(header, out var value);
                csv.WriteField(value?.ToString() ?? string.Empty);
            }

            csv.NextRecord();
        }

        return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?> { ["path"] = Path.GetFullPath(path) }));
    }
}

[RpaAction("ReadExcel")]
public sealed class ReadExcelAction : IActionHandler
{
    public string Name => "ReadExcel";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Read Excel",
        Description = "Read an Excel worksheet into row dictionaries.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "sheet", Type = "string", Required = false }
        ],
        Outputs =
        [
            new ActionParameterDefinition { Name = "rows", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "rowCount", Type = "int", Required = true }
        ]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var path = TableActionSupport.ReadPath(request);
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "path is required."));
        }

        if (!File.Exists(path))
        {
            return Task.FromResult(TableActionSupport.MissingFile(path));
        }

        request.Inputs.TryGetValue("sheet", out var sheetValue);
        using var workbook = new XLWorkbook(path);
        var worksheet = string.IsNullOrWhiteSpace(sheetValue?.ToString())
            ? workbook.Worksheet(1)
            : workbook.Worksheet(sheetValue!.ToString());

        var used = worksheet.RangeUsed();
        var rows = new List<Dictionary<string, object?>>();
        if (used is null)
        {
            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?>
            {
                ["rows"] = TableActionSupport.ToObjectList(rows),
                ["rowCount"] = 0
            }));
        }

        var firstRow = used.FirstRow().RowNumber();
        var lastRow = used.LastRow().RowNumber();
        var firstCol = used.FirstColumn().ColumnNumber();
        var lastCol = used.LastColumn().ColumnNumber();
        var headers = new List<string>();
        for (var col = firstCol; col <= lastCol; col++)
        {
            var header = worksheet.Cell(firstRow, col).GetString();
            headers.Add(string.IsNullOrWhiteSpace(header) ? $"col{col}" : header);
        }

        for (var rowNumber = firstRow + 1; rowNumber <= lastRow; rowNumber++)
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var col = firstCol; col <= lastCol; col++)
            {
                row[headers[col - firstCol]] = worksheet.Cell(rowNumber, col).GetFormattedString();
            }

            rows.Add(row);
        }

        return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?>
        {
            ["rows"] = TableActionSupport.ToObjectList(rows),
            ["rowCount"] = rows.Count
        }));
    }
}

[RpaAction("WriteExcel")]
public sealed class WriteExcelAction : IActionHandler
{
    public string Name => "WriteExcel";
    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Write Excel",
        Description = "Write row dictionaries to an Excel worksheet.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "rows", Type = "object", Required = true },
            new ActionParameterDefinition { Name = "sheet", Type = "string", Required = false }
        ],
        Outputs = [new ActionParameterDefinition { Name = "path", Type = "string", Required = true }]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var path = TableActionSupport.ReadPath(request);
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "path is required."));
        }

        request.Inputs.TryGetValue("rows", out var rawRows);
        request.Inputs.TryGetValue("sheet", out var sheetValue);
        var rows = TableActionSupport.ReadRows(rawRows);
        var headers = TableActionSupport.CollectHeaders(rows);
        var sheet = string.IsNullOrWhiteSpace(sheetValue?.ToString()) ? "Sheet1" : sheetValue!.ToString()!;
        TableActionSupport.EnsureDirectory(path);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add(sheet);
        for (var col = 0; col < headers.Count; col++)
        {
            worksheet.Cell(1, col + 1).Value = headers[col];
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            for (var col = 0; col < headers.Count; col++)
            {
                rows[rowIndex].TryGetValue(headers[col], out var value);
                worksheet.Cell(rowIndex + 2, col + 1).Value = value?.ToString() ?? string.Empty;
            }
        }

        workbook.SaveAs(path);
        return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?> { ["path"] = Path.GetFullPath(path) }));
    }
}

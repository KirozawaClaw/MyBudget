using Microsoft.VisualBasic.FileIO;

namespace BudgetPlan.Web.Services;

public record CsvRow(long Line, Dictionary<string, string> Fields);
public record CsvReadResult(List<CsvRow> Rows, string? Error = null, long ErrorLine = 0);

public static class TransactionCsv
{
    public const int MaxBytes = 1_000_000;
    public const int MaxRows = 1_000;

    public static CsvReadResult Read(string text, bool expenses)
    {
        var required = expenses
            ? new[] { "Date", "Amount", "Currency", "Description", "Category", "PaymentMethod" }
            : new[] { "Date", "Amount", "Currency", "Description", "Type", "Received" };
        var allowed = required.Concat(expenses ? ["BankAccount", "CreditCard"] : ["BankAccount"])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = new List<CsvRow>();
        using var parser = new TextFieldParser(new StringReader(text.TrimStart('\uFEFF')))
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        var firstLine = text.Split('\n', 2)[0];
        parser.SetDelimiters(firstLine.Contains('\t') ? "\t" : ",");

        try
        {
            if (parser.EndOfData) return new(rows, "The import is empty.");
            var headers = parser.ReadFields()!.Select(h => h.Trim()).ToArray();
            if (headers.Any(h => !allowed.Contains(h))
                || headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length
                || required.Any(h => !headers.Contains(h, StringComparer.OrdinalIgnoreCase)))
                return new(rows, "The CSV headers do not match the template.");

            while (!parser.EndOfData)
            {
                var line = parser.LineNumber;
                var values = parser.ReadFields()!;
                if (values.Length != headers.Length)
                    return new(rows, "Row {0}: the number of fields does not match the headers.", line);
                if (rows.Count == MaxRows)
                    return new(rows, "An import can contain at most 1,000 transactions.");
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < headers.Length; i++) fields.Add(headers[i], values[i].Trim());
                rows.Add(new CsvRow(line, fields));
            }
        }
        catch (MalformedLineException ex)
        {
            return new(rows, "Row {0}: the CSV contains malformed quoted fields.", ex.LineNumber);
        }

        return rows.Count == 0 ? new(rows, "The import contains no transactions.") : new(rows);
    }
}

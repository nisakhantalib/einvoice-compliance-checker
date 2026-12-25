using System.Globalization;
using System.Text;

namespace Semak.Core;

/// <summary>Thrown when a file cannot be read at all. The code is shown to the user and listed in the Help page.</summary>
public class InvoiceFileException : Exception
{
    public string Code { get; }

    public InvoiceFileException(string code, string message) : base(message)
    {
        Code = code;
    }
}

/// <summary>
/// Reads the invoice file: comma-separated, one row per invoice line, with the invoice details repeated on each row.
/// Rows that sit next to each other with the same invoice number and a rising line number form one invoice.
/// </summary>
public static class CsvInvoiceParser
{
    public const int MaxRows = 20000;

    public static readonly string[] RequiredColumns =
    {
        "InvoiceNumber", "TypeCode", "IssuedAtUtc", "SupplierTin", "BuyerTin", "Currency",
        "LineNumber", "Classification", "Subtotal", "TaxType", "TaxAmount"
    };

    public static List<Invoice> Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvoiceFileException("FILE-03", "The file is empty.");
        }

        var rows = ReadRows(text);
        if (rows.Count < 2)
        {
            throw new InvoiceFileException("FILE-03", "The file has a header row but no invoices.");
        }
        if (rows.Count - 1 > MaxRows)
        {
            throw new InvoiceFileException("FILE-02", $"The file has {rows.Count - 1:N0} rows. The limit is {MaxRows:N0}. Split it into smaller files.");
        }

        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var header = rows[0];
        for (var i = 0; i < header.Length; i++)
        {
            var name = header[i].Trim();
            if (name.Length > 0 && !columns.ContainsKey(name))
            {
                columns[name] = i;
            }
        }

        var missing = RequiredColumns.Where(c => !columns.ContainsKey(c)).ToList();
        if (missing.Count > 0)
        {
            throw new InvoiceFileException("FILE-01", "The file is missing these columns: " + string.Join(", ", missing) + ".");
        }

        var invoices = new List<Invoice>();
        Invoice? current = null;
        var lastLineNumber = 0;

        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            string Get(string column)
            {
                return columns.TryGetValue(column, out var index) && index < row.Length ? row[index].Trim() : "";
            }

            var number = Get("InvoiceNumber");
            var lineNumber = ParseInt(Get("LineNumber")) ?? 1;
            var startsNew = current is null
                            || !string.Equals(current.InvoiceNumber, Clip(number, 50), StringComparison.Ordinal)
                            || lineNumber <= lastLineNumber;

            if (startsNew)
            {
                current = new Invoice
                {
                    Sequence = invoices.Count + 1,
                    SourceRow = r + 1,
                    InvoiceNumber = Clip(number, 50),
                    TypeCode = Clip(Get("TypeCode"), 10),
                    IssuedAtUtc = ParseUtc(Get("IssuedAtUtc")),
                    SubmittedAtUtc = ParseUtc(Get("SubmittedAtUtc")),
                    Status = ParseStatus(Get("Status")),
                    SupplierTin = Clip(Get("SupplierTin").ToUpperInvariant(), 30),
                    SupplierName = Clip(Get("SupplierName"), 300),
                    SupplierMsic = NullIfEmpty(Clip(Get("SupplierMsic"), 10)),
                    SupplierState = NullIfEmpty(Clip(Get("SupplierState"), 50)),
                    BuyerTin = Clip(Get("BuyerTin").ToUpperInvariant(), 30),
                    BuyerName = Clip(Get("BuyerName"), 300),
                    Currency = Clip(Get("Currency").ToUpperInvariant(), 10),
                    ExchangeRate = ParseDecimal(Get("ExchangeRate")),
                    OriginalInvoiceRef = NullIfEmpty(Clip(Get("OriginalInvoiceRef"), 100)),
                    TotalExcludingTax = ParseDecimal(Get("TotalExcludingTax")),
                    TotalTax = ParseDecimal(Get("TotalTax")),
                    TotalIncludingTax = ParseDecimal(Get("TotalIncludingTax"))
                };
                invoices.Add(current);
            }

            current!.Lines.Add(new InvoiceLine
            {
                LineNumber = lineNumber,
                Classification = Clip(Get("Classification"), 10),
                Description = Clip(Get("Description"), 300),
                Quantity = ParseDecimal(Get("Quantity")),
                UnitPrice = ParseDecimal(Get("UnitPrice")),
                Subtotal = ParseDecimal(Get("Subtotal")),
                TaxType = Clip(Get("TaxType").ToUpperInvariant(), 10),
                TaxRate = ParseDecimal(Get("TaxRate")),
                TaxAmount = ParseDecimal(Get("TaxAmount")),
                TaxExemptionReason = NullIfEmpty(Clip(Get("TaxExemptionReason"), 300))
            });
            lastLineNumber = lineNumber;
        }

        return invoices;
    }

    /// <summary>Splits text into rows and cells. Handles quoted cells, doubled quotes and both kinds of line ending.</summary>
    public static List<string[]> ReadRows(string text)
    {
        var rows = new List<string[]>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;
        var start = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;

        void EndRow()
        {
            cells.Add(cell.ToString());
            cell.Clear();
            if (cells.Count > 1 || cells[0].Trim().Length > 0)
            {
                rows.Add(cells.ToArray());
            }
            cells.Clear();
        }

        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    cell.Append(c);
                }
                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    cells.Add(cell.ToString());
                    cell.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    EndRow();
                    break;
                default:
                    cell.Append(c);
                    break;
            }
        }

        if (cell.Length > 0 || cells.Count > 0)
        {
            EndRow();
        }

        return rows;
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    /// <summary>Real exports hold over-long values. Cut them to the column size so one bad cell cannot fail the whole save.</summary>
    private static string Clip(string value, int max) => value.Length <= max ? value : value.Substring(0, max);

    private static int? ParseInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static decimal? ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static DateTime? ParseUtc(string value)
    {
        if (value.Length == 0) return null;
        return DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;
    }

    private static InvoiceStatus ParseStatus(string value) =>
        Enum.TryParse<InvoiceStatus>(value, ignoreCase: true, out var status) && Enum.IsDefined(status)
            ? status
            : InvoiceStatus.Unknown;
}

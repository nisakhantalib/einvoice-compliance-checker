using System.Globalization;

namespace Semak.Core;

/// <summary>Settings that a team may tune. Bound from the "Rules" section of the configuration.</summary>
public class RuleOptions
{
    public decimal MoneyTolerance { get; set; } = 0.01m;
    public int LateSubmissionHours { get; set; } = 72;
    public int ConsolidatedDeadlineDays { get; set; } = 7;
    public string ConsolidatedClassification { get; set; } = "004";
    public decimal IndividualInvoiceThreshold { get; set; } = 10000m;
    public DateTime IndividualInvoiceEffectiveFrom { get; set; } = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public decimal CancellationRatioThreshold { get; set; } = 0.05m;
    public int CancellationRatioMinInvoices { get; set; } = 20;
    public int RepeatThreshold { get; set; } = 10;
    public decimal ExchangeRateTolerancePercent { get; set; } = 5m;
    public int ExchangeRateMaxLookups { get; set; } = 40;

    /// <summary>Rates this tool treats as usual, by tax type code. Not a statement of law: keep it current.</summary>
    public Dictionary<string, decimal[]> AllowedRates { get; set; } = new()
    {
        ["01"] = new[] { 5m, 10m },
        ["02"] = new[] { 6m, 8m }
    };
}

/// <summary>Malaysia has one time zone, UTC+8, with no daylight saving. Calendar-day rules use it.</summary>
public static class MalaysiaTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static DateTime FromUtc(DateTime utc) => utc + Offset;
}

public sealed class RuleContext
{
    public RuleOptions Options { get; }
    public DateTime NowUtc { get; }

    public RuleContext(RuleOptions options, DateTime nowUtc)
    {
        Options = options;
        NowUtc = nowUtc;
    }

    public Finding Make(string code, Invoice? invoice, string message, string? field = null,
        string? actual = null, string? expected = null, int? line = null)
    {
        return new Finding
        {
            RuleCode = code,
            Severity = RuleCatalog.Get(code).Severity,
            Invoice = invoice,
            LineNumber = line,
            Message = Clip(message, 600)!,
            Field = field,
            ActualValue = Clip(actual, 300),
            ExpectedValue = Clip(expected, 300),
            Status = CaseStatus.Open,
            CreatedAtUtc = NowUtc,
            UpdatedAtUtc = NowUtc
        };
    }

    private static string? Clip(string? value, int max) =>
        value is null || value.Length <= max ? value : value.Substring(0, max);

    public static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    public static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>A check that looks at one invoice on its own.</summary>
public interface IInvoiceRule
{
    IEnumerable<Finding> Check(Invoice invoice, RuleContext context);
}

/// <summary>A check that needs the whole batch, such as duplicates.</summary>
public interface IBatchRule
{
    IEnumerable<Finding> Check(Batch batch, IReadOnlyList<Finding> findingsSoFar, RuleContext context);
}

// ---------------------------------------------------------------- Fields and codes

public sealed class RequiredFieldsRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        var missing = new List<(string Field, string Label)>();
        if (string.IsNullOrWhiteSpace(invoice.InvoiceNumber)) missing.Add((Fields.InvoiceNumber, "invoice number"));
        if (string.IsNullOrWhiteSpace(invoice.TypeCode)) missing.Add((Fields.TypeCode, "e-Invoice type code"));
        if (invoice.IssuedAtUtc is null) missing.Add((Fields.IssuedAt, "invoice date and time"));
        if (string.IsNullOrWhiteSpace(invoice.SupplierTin)) missing.Add((Fields.SupplierTin, "supplier tax identification number"));
        if (string.IsNullOrWhiteSpace(invoice.SupplierName)) missing.Add((Fields.SupplierName, "supplier name"));
        if (string.IsNullOrWhiteSpace(invoice.BuyerTin)) missing.Add((Fields.BuyerTin, "buyer tax identification number"));
        if (string.IsNullOrWhiteSpace(invoice.BuyerName)) missing.Add((Fields.BuyerName, "buyer name"));
        if (string.IsNullOrWhiteSpace(invoice.Currency)) missing.Add((Fields.Currency, "currency code"));
        if (invoice.TotalExcludingTax is null) missing.Add((Fields.TotalExcludingTax, "total excluding tax"));
        if (invoice.TotalTax is null) missing.Add((Fields.TotalTax, "total tax amount"));
        if (invoice.TotalIncludingTax is null) missing.Add((Fields.TotalIncludingTax, "total including tax"));

        foreach (var (field, label) in missing)
        {
            yield return context.Make("FIELD-01", invoice, $"The {label} is empty or could not be read.", field);
        }

        foreach (var line in invoice.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Classification))
                yield return context.Make("FIELD-01", invoice, "The classification code is empty.", Fields.Classification, line: line.LineNumber);
            if (string.IsNullOrWhiteSpace(line.Description))
                yield return context.Make("FIELD-01", invoice, "The line description is empty.", Fields.Description, line: line.LineNumber);
            if (line.Subtotal is null)
                yield return context.Make("FIELD-01", invoice, "The line subtotal is empty or could not be read.", Fields.Subtotal, line: line.LineNumber);
            if (string.IsNullOrWhiteSpace(line.TaxType))
                yield return context.Make("FIELD-01", invoice, "The tax type is empty.", Fields.TaxType, line: line.LineNumber);
            if (line.TaxAmount is null)
                yield return context.Make("FIELD-01", invoice, "The tax amount is empty or could not be read.", Fields.TaxAmount, line: line.LineNumber);
        }
    }
}

public sealed class CodeTableRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        if (!string.IsNullOrWhiteSpace(invoice.TypeCode) && !CodeTables.InvoiceTypes.ContainsKey(invoice.TypeCode))
        {
            yield return context.Make("CODE-01", invoice, $"Type code \"{invoice.TypeCode}\" is not one of the eight LHDN type codes.",
                Fields.TypeCode, invoice.TypeCode, "01, 02, 03, 04, 11, 12, 13 or 14");
        }

        if (!string.IsNullOrWhiteSpace(invoice.SupplierState) && !CodeTables.States.ContainsKey(invoice.SupplierState))
        {
            yield return context.Make("CODE-04", invoice, $"State \"{invoice.SupplierState}\" is not a state code.",
                Fields.SupplierState, invoice.SupplierState, "01 to 17");
        }

        if (!string.IsNullOrWhiteSpace(invoice.SupplierMsic) && !CodeTables.IsMsic(invoice.SupplierMsic))
        {
            yield return context.Make("CODE-05", invoice, $"Business activity code \"{invoice.SupplierMsic}\" is not five digits.",
                Fields.SupplierMsic, invoice.SupplierMsic, "five digits");
        }

        foreach (var line in invoice.Lines)
        {
            if (!string.IsNullOrWhiteSpace(line.TaxType) && !CodeTables.TaxTypes.ContainsKey(line.TaxType))
            {
                yield return context.Make("CODE-02", invoice, $"Tax type \"{line.TaxType}\" is not one of the seven LHDN tax types.",
                    Fields.TaxType, line.TaxType, "01 to 06, or E", line.LineNumber);
            }

            if (!string.IsNullOrWhiteSpace(line.Classification) && !CodeTables.IsValidClassification(line.Classification))
            {
                yield return context.Make("CODE-03", invoice, $"Classification \"{line.Classification}\" is not a code from 001 to 045.",
                    Fields.Classification, line.Classification, "001 to 045", line.LineNumber);
            }
        }
    }
}

public sealed class TinFormatRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        if (!string.IsNullOrWhiteSpace(invoice.SupplierTin) && !CodeTables.IsValidTin(invoice.SupplierTin))
        {
            yield return context.Make("TIN-01", invoice, $"Supplier number \"{invoice.SupplierTin}\" does not follow the LHDN format.",
                Fields.SupplierTin, invoice.SupplierTin);
        }

        if (!string.IsNullOrWhiteSpace(invoice.BuyerTin) && !CodeTables.IsValidTin(invoice.BuyerTin))
        {
            yield return context.Make("TIN-01", invoice, $"Buyer number \"{invoice.BuyerTin}\" does not follow the LHDN format.",
                Fields.BuyerTin, invoice.BuyerTin);
        }
    }
}

public sealed class ExchangeRatePresentRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        if (string.IsNullOrWhiteSpace(invoice.Currency) || invoice.Currency == "MYR") yield break;
        if (invoice.ExchangeRate is null || invoice.ExchangeRate <= 0)
        {
            yield return context.Make("CURR-01", invoice, $"The invoice is in {invoice.Currency} but has no exchange rate.",
                Fields.ExchangeRate, invoice.ExchangeRate is null ? "(empty)" : RuleContext.Number(invoice.ExchangeRate.Value));
        }
    }
}

public sealed class ExemptionReasonRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        foreach (var line in invoice.Lines)
        {
            if (line.TaxType == CodeTables.TaxExempt && string.IsNullOrWhiteSpace(line.TaxExemptionReason))
            {
                yield return context.Make("EXEMPT-01", invoice, "The line claims a tax exemption but gives no exemption details.",
                    Fields.TaxExemptionReason, "(empty)", line: line.LineNumber);
            }
        }
    }
}

public sealed class OriginalReferenceRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        if (CodeTables.AdjustmentTypes.Contains(invoice.TypeCode) && string.IsNullOrWhiteSpace(invoice.OriginalInvoiceRef))
        {
            yield return context.Make("REF-01", invoice,
                $"This is a {CodeTables.DescribeInvoiceType(invoice.TypeCode)} but it does not say which e-Invoice it adjusts.",
                Fields.OriginalInvoiceRef, "(empty)");
        }
    }
}

// ---------------------------------------------------------------- Arithmetic and tax

public sealed class LineTaxRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        foreach (var line in invoice.Lines)
        {
            if (line.Subtotal is null || line.TaxAmount is null) continue;
            var subtotal = line.Subtotal.Value;
            var tax = line.TaxAmount.Value;

            if (line.TaxType == CodeTables.TaxNotApplicable || line.TaxType == CodeTables.TaxExempt)
            {
                if (Math.Abs(tax) > context.Options.MoneyTolerance)
                {
                    yield return context.Make("CALC-03", invoice,
                        $"Tax type is {CodeTables.DescribeTaxType(line.TaxType)}, but the line carries {RuleContext.Money(tax)} of tax.",
                        Fields.TaxAmount, RuleContext.Money(tax), "0.00", line.LineNumber);
                }
                continue;
            }

            if (line.TaxRate is null) continue;
            var rate = line.TaxRate.Value;
            var expected = Math.Round(subtotal * rate / 100m, 2, MidpointRounding.AwayFromZero);
            if (Math.Abs(expected - tax) > context.Options.MoneyTolerance)
            {
                yield return context.Make("CALC-01", invoice,
                    $"{RuleContext.Money(subtotal)} at {RuleContext.Number(rate)}% is {RuleContext.Money(expected)}, but the file says {RuleContext.Money(tax)}.",
                    Fields.TaxAmount, RuleContext.Money(tax), RuleContext.Money(expected), line.LineNumber);
            }

            if (context.Options.AllowedRates.TryGetValue(line.TaxType, out var usual) && usual.Length > 0 && !usual.Contains(rate))
            {
                yield return context.Make("CALC-04", invoice,
                    $"{RuleContext.Number(rate)}% is not a usual rate for {CodeTables.DescribeTaxType(line.TaxType)}.",
                    Fields.TaxRate, RuleContext.Number(rate) + "%",
                    string.Join(" or ", usual.Select(u => RuleContext.Number(u) + "%")), line.LineNumber);
            }
        }
    }
}

public sealed class TotalsRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        var tolerance = context.Options.MoneyTolerance;
        var linesComplete = invoice.Lines.Count > 0 && invoice.Lines.All(l => l.Subtotal is not null && l.TaxAmount is not null);

        if (linesComplete && invoice.TotalExcludingTax is not null)
        {
            var sum = invoice.Lines.Sum(l => l.Subtotal!.Value);
            if (Math.Abs(sum - invoice.TotalExcludingTax.Value) > tolerance)
            {
                yield return context.Make("CALC-02", invoice,
                    $"The lines add up to {RuleContext.Money(sum)}, but total excluding tax says {RuleContext.Money(invoice.TotalExcludingTax.Value)}.",
                    Fields.TotalExcludingTax, RuleContext.Money(invoice.TotalExcludingTax.Value), RuleContext.Money(sum));
            }
        }

        if (linesComplete && invoice.TotalTax is not null)
        {
            var sum = invoice.Lines.Sum(l => l.TaxAmount!.Value);
            if (Math.Abs(sum - invoice.TotalTax.Value) > tolerance)
            {
                yield return context.Make("CALC-02", invoice,
                    $"Tax on the lines adds up to {RuleContext.Money(sum)}, but total tax says {RuleContext.Money(invoice.TotalTax.Value)}.",
                    Fields.TotalTax, RuleContext.Money(invoice.TotalTax.Value), RuleContext.Money(sum));
            }
        }

        if (invoice.TotalExcludingTax is not null && invoice.TotalTax is not null && invoice.TotalIncludingTax is not null)
        {
            var expected = invoice.TotalExcludingTax.Value + invoice.TotalTax.Value;
            if (Math.Abs(expected - invoice.TotalIncludingTax.Value) > tolerance)
            {
                yield return context.Make("CALC-02", invoice,
                    $"{RuleContext.Money(invoice.TotalExcludingTax.Value)} plus {RuleContext.Money(invoice.TotalTax.Value)} tax is {RuleContext.Money(expected)}, but total including tax says {RuleContext.Money(invoice.TotalIncludingTax.Value)}.",
                    Fields.TotalIncludingTax, RuleContext.Money(invoice.TotalIncludingTax.Value), RuleContext.Money(expected));
            }
        }
    }
}

// ---------------------------------------------------------------- Timing

public sealed class SubmissionTimingRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        if (invoice.IssuedAtUtc is null || invoice.SubmittedAtUtc is null) yield break;
        var issued = invoice.IssuedAtUtc.Value;
        var submitted = invoice.SubmittedAtUtc.Value;

        if (issued > submitted)
        {
            yield return context.Make("TIME-02", invoice,
                $"The invoice is dated {Stamp(issued)} UTC, after it was submitted at {Stamp(submitted)} UTC.",
                Fields.IssuedAt, Stamp(issued), "on or before " + Stamp(submitted));
            yield break;
        }

        if (IsConsolidated(invoice, context.Options))
        {
            // Due within N calendar days after the month of the receipts ends, counted in Malaysia time.
            var issuedLocal = MalaysiaTime.FromUtc(issued);
            var firstOfNextMonth = new DateTime(issuedLocal.Year, issuedLocal.Month, 1).AddMonths(1);
            var deadlineLocal = firstOfNextMonth.AddDays(context.Options.ConsolidatedDeadlineDays);
            var submittedLocal = MalaysiaTime.FromUtc(submitted);
            if (submittedLocal >= deadlineLocal)
            {
                var lastDay = deadlineLocal.AddDays(-1);
                yield return context.Make("TIME-03", invoice,
                    $"This consolidated e-Invoice for {issuedLocal:MMMM yyyy} was submitted on {submittedLocal:d MMM yyyy}. It was due by {lastDay:d MMM yyyy}.",
                    Fields.SubmittedAt, submittedLocal.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
                    "by " + lastDay.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            }
            yield break;
        }

        var hours = (submitted - issued).TotalHours;
        if (hours > context.Options.LateSubmissionHours)
        {
            yield return context.Make("TIME-01", invoice,
                $"Submitted {Math.Floor(hours):0} hours after the invoice date. The limit is {context.Options.LateSubmissionHours} hours.",
                Fields.SubmittedAt, Stamp(submitted), "within " + context.Options.LateSubmissionHours + " hours of " + Stamp(issued));
        }
    }

    public static bool IsConsolidated(Invoice invoice, RuleOptions options) =>
        invoice.Lines.Any(l => l.Classification == options.ConsolidatedClassification);

    private static string Stamp(DateTime utc) => utc.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}

public sealed class ConsolidatedThresholdRule : IInvoiceRule
{
    public IEnumerable<Finding> Check(Invoice invoice, RuleContext context)
    {
        if (!SubmissionTimingRule.IsConsolidated(invoice, context.Options)) yield break;
        if (invoice.IssuedAtUtc is null || invoice.IssuedAtUtc.Value < context.Options.IndividualInvoiceEffectiveFrom) yield break;
        if (!string.IsNullOrEmpty(invoice.Currency) && invoice.Currency != "MYR") yield break;

        foreach (var line in invoice.Lines)
        {
            if (line.Subtotal is null) continue;
            var amount = line.Subtotal.Value + (line.TaxAmount ?? 0m);
            if (amount > context.Options.IndividualInvoiceThreshold)
            {
                yield return context.Make("CONS-01", invoice,
                    $"Line {line.LineNumber} is RM {RuleContext.Money(amount)}, above the RM {RuleContext.Money(context.Options.IndividualInvoiceThreshold)} limit for consolidating one transaction.",
                    Fields.Subtotal, RuleContext.Money(amount), "RM " + RuleContext.Money(context.Options.IndividualInvoiceThreshold) + " or less", line.LineNumber);
            }
        }
    }
}

// ---------------------------------------------------------------- Across the batch

public sealed class DuplicateInvoiceRule : IBatchRule
{
    public IEnumerable<Finding> Check(Batch batch, IReadOnlyList<Finding> findingsSoFar, RuleContext context)
    {
        var groups = batch.Invoices
            .Where(i => !string.IsNullOrWhiteSpace(i.InvoiceNumber) && i.Status != InvoiceStatus.Cancelled)
            .GroupBy(i => (i.SupplierTin, i.TypeCode, i.InvoiceNumber))
            .Where(g => g.Count() > 1);

        foreach (var group in groups)
        {
            var first = group.OrderBy(i => i.Sequence).First();
            foreach (var copy in group.OrderBy(i => i.Sequence).Skip(1))
            {
                yield return context.Make("DUP-01", copy,
                    $"Invoice number {copy.InvoiceNumber} from the same supplier also appears at row {first.SourceRow} of the file.",
                    Fields.InvoiceNumber, copy.InvoiceNumber);
            }
        }
    }
}

public sealed class CancellationRatioRule : IBatchRule
{
    public IEnumerable<Finding> Check(Batch batch, IReadOnlyList<Finding> findingsSoFar, RuleContext context)
    {
        var total = batch.Invoices.Count;
        if (total < context.Options.CancellationRatioMinInvoices) yield break;
        var cancelled = batch.Invoices.Count(i => i.Status == InvoiceStatus.Cancelled);
        var ratio = (decimal)cancelled / total;
        if (ratio > context.Options.CancellationRatioThreshold)
        {
            yield return context.Make("PATTERN-01", null,
                $"{cancelled} of {total} e-Invoices in this file were cancelled ({ratio:P1}). The alert level is {context.Options.CancellationRatioThreshold:P0}.",
                Fields.Status, ratio.ToString("P1", CultureInfo.InvariantCulture),
                "at most " + context.Options.CancellationRatioThreshold.ToString("P0", CultureInfo.InvariantCulture));
        }
    }
}

public sealed class RepeatedValueRule : IBatchRule
{
    public IEnumerable<Finding> Check(Batch batch, IReadOnlyList<Finding> findingsSoFar, RuleContext context)
    {
        var repeats = findingsSoFar
            .Where(f => f.Invoice is not null && !string.IsNullOrEmpty(f.Field) && !string.IsNullOrEmpty(f.ActualValue) && f.ActualValue != "(empty)")
            .Where(f => RuleCatalog.Get(f.RuleCode).Category == RuleCatalog.CategoryFormat)
            .GroupBy(f => (f.RuleCode, f.Field, f.ActualValue))
            .Select(g => new { g.Key, Invoices = g.Select(f => f.Invoice).Distinct().Count() })
            .Where(g => g.Invoices >= context.Options.RepeatThreshold)
            .OrderByDescending(g => g.Invoices);

        foreach (var repeat in repeats)
        {
            var rule = RuleCatalog.Get(repeat.Key.RuleCode);
            yield return context.Make("PATTERN-02", null,
                $"The value \"{repeat.Key.ActualValue}\" fails rule {rule.Code} ({rule.Title}) on {repeat.Invoices} invoices. This looks like one set-up mistake.",
                repeat.Key.Field, repeat.Key.ActualValue);
        }
    }
}

// ---------------------------------------------------------------- Engine

public sealed class RuleEngine
{
    private readonly IReadOnlyList<IInvoiceRule> _invoiceRules;
    private readonly IReadOnlyList<IBatchRule> _batchRules;
    private readonly RuleOptions _options;

    public RuleEngine(IEnumerable<IInvoiceRule> invoiceRules, IEnumerable<IBatchRule> batchRules, RuleOptions options)
    {
        _invoiceRules = invoiceRules.ToList();
        _batchRules = batchRules.ToList();
        _options = options;
    }

    public static RuleEngine CreateDefault(RuleOptions? options = null)
    {
        return new RuleEngine(
            new IInvoiceRule[]
            {
                new RequiredFieldsRule(), new CodeTableRule(), new TinFormatRule(), new ExchangeRatePresentRule(),
                new ExemptionReasonRule(), new OriginalReferenceRule(), new LineTaxRule(), new TotalsRule(),
                new SubmissionTimingRule(), new ConsolidatedThresholdRule()
            },
            new IBatchRule[] { new DuplicateInvoiceRule(), new CancellationRatioRule(), new RepeatedValueRule() },
            options ?? new RuleOptions());
    }

    public RuleOptions Options => _options;

    /// <summary>Runs every rule, attaches the findings to the batch, and fills in the summary counts.</summary>
    public IReadOnlyList<Finding> Evaluate(Batch batch, DateTime nowUtc)
    {
        var context = new RuleContext(_options, nowUtc);
        var findings = new List<Finding>();

        foreach (var invoice in batch.Invoices)
        {
            foreach (var rule in _invoiceRules)
            {
                findings.AddRange(rule.Check(invoice, context));
            }
        }

        foreach (var rule in _batchRules)
        {
            findings.AddRange(rule.Check(batch, findings.ToList(), context).ToList());
        }

        batch.Findings.Clear();
        batch.Findings.AddRange(findings);
        Summarise(batch);
        return findings;
    }

    /// <summary>Recomputes the counts kept on the batch and its invoices from the findings attached to it.</summary>
    public static void Summarise(Batch batch)
    {
        foreach (var invoice in batch.Invoices)
        {
            invoice.WorstSeverity = null;
            invoice.FindingCount = 0;
        }

        foreach (var finding in batch.Findings)
        {
            var invoice = finding.Invoice;
            if (invoice is null) continue;
            invoice.FindingCount++;
            if (invoice.WorstSeverity is null || finding.Severity > invoice.WorstSeverity.Value)
            {
                invoice.WorstSeverity = finding.Severity;
            }
        }

        batch.InvoiceCount = batch.Invoices.Count;
        batch.ErrorInvoiceCount = batch.Invoices.Count(i => i.WorstSeverity == Severity.Error);
        batch.WarningInvoiceCount = batch.Invoices.Count(i => i.WorstSeverity == Severity.Warning);
        batch.CancelledCount = batch.Invoices.Count(i => i.Status == InvoiceStatus.Cancelled);
        batch.FindingCount = batch.Findings.Count;
    }
}

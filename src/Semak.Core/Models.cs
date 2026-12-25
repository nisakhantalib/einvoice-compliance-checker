namespace Semak.Core;

public enum Severity
{
    Info = 0,
    Warning = 1,
    Error = 2
}

public enum CaseStatus
{
    Open = 0,
    InReview = 1,
    Resolved = 2,
    Dismissed = 3
}

/// <summary>Document status as MyInvois reports it (Submitted = 1, Valid = 2, Invalid = 3, Cancelled = 4).</summary>
public enum InvoiceStatus
{
    Unknown = 0,
    Submitted = 1,
    Valid = 2,
    Invalid = 3,
    Cancelled = 4
}

/// <summary>One uploaded file and the result of checking it.</summary>
public class Batch
{
    public int Id { get; set; }
    public string FileName { get; set; } = "";
    public string? RawDocumentId { get; set; }
    public DateTime UploadedAtUtc { get; set; }
    public string UploadedBy { get; set; } = "";
    public int InvoiceCount { get; set; }
    public int ErrorInvoiceCount { get; set; }
    public int WarningInvoiceCount { get; set; }
    public int CancelledCount { get; set; }
    public int FindingCount { get; set; }

    public List<Invoice> Invoices { get; set; } = new();
    public List<Finding> Findings { get; set; } = new();

    public int AttentionCount => ErrorInvoiceCount + WarningInvoiceCount;
}

public class Invoice
{
    public int Id { get; set; }
    public int BatchId { get; set; }
    public Batch? Batch { get; set; }

    /// <summary>Position in the uploaded file, starting at 1. Drives the order of the compliance strip.</summary>
    public int Sequence { get; set; }
    public int SourceRow { get; set; }

    public string InvoiceNumber { get; set; } = "";
    public string TypeCode { get; set; } = "";
    public DateTime? IssuedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public InvoiceStatus Status { get; set; }

    public string SupplierTin { get; set; } = "";
    public string SupplierName { get; set; } = "";
    public string? SupplierMsic { get; set; }
    public string? SupplierState { get; set; }
    public string BuyerTin { get; set; } = "";
    public string BuyerName { get; set; } = "";

    public string Currency { get; set; } = "";
    public decimal? ExchangeRate { get; set; }
    public string? OriginalInvoiceRef { get; set; }

    public decimal? TotalExcludingTax { get; set; }
    public decimal? TotalTax { get; set; }
    public decimal? TotalIncludingTax { get; set; }

    /// <summary>Null means no findings.</summary>
    public Severity? WorstSeverity { get; set; }
    public int FindingCount { get; set; }

    public List<InvoiceLine> Lines { get; set; } = new();
}

public class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public int LineNumber { get; set; }
    public string Classification { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? Subtotal { get; set; }
    public string TaxType { get; set; } = "";
    public decimal? TaxRate { get; set; }
    public decimal? TaxAmount { get; set; }
    public string? TaxExemptionReason { get; set; }
}

/// <summary>
/// One problem found by one rule. The screens call this an "exception":
/// it has a status that a reviewer moves from Open to Resolved.
/// </summary>
public class Finding
{
    public int Id { get; set; }
    public int BatchId { get; set; }
    public Batch? Batch { get; set; }

    /// <summary>Null for findings about the whole batch, such as the cancellation ratio.</summary>
    public int? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public int? LineNumber { get; set; }

    public string RuleCode { get; set; } = "";
    public Severity Severity { get; set; }
    public string Message { get; set; } = "";
    public string? Field { get; set; }
    public string? ActualValue { get; set; }
    public string? ExpectedValue { get; set; }

    public CaseStatus Status { get; set; } = CaseStatus.Open;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<FindingEvent> Events { get; set; } = new();

    public string Reference => "EX-" + Id.ToString("D6");
}

public class FindingEvent
{
    public int Id { get; set; }
    public int FindingId { get; set; }
    public DateTime AtUtc { get; set; }
    public string Actor { get; set; } = "";
    public CaseStatus FromStatus { get; set; }
    public CaseStatus ToStatus { get; set; }
    public string? Note { get; set; }
}

/// <summary>A Bank Negara Malaysia middle rate kept locally so the same day is not fetched twice.</summary>
public class ExchangeRateRecord
{
    public int Id { get; set; }
    public string Currency { get; set; } = "";
    public DateTime RateDate { get; set; }
    /// <summary>Ringgit for one unit of the foreign currency.</summary>
    public decimal RinggitPerUnit { get; set; }
    public DateTime FetchedAtUtc { get; set; }
}

/// <summary>Names of invoice fields, used to mark which value a finding is about.</summary>
public static class Fields
{
    public const string InvoiceNumber = "InvoiceNumber";
    public const string TypeCode = "TypeCode";
    public const string IssuedAt = "IssuedAtUtc";
    public const string SubmittedAt = "SubmittedAtUtc";
    public const string Status = "Status";
    public const string SupplierTin = "SupplierTin";
    public const string SupplierName = "SupplierName";
    public const string SupplierMsic = "SupplierMsic";
    public const string SupplierState = "SupplierState";
    public const string BuyerTin = "BuyerTin";
    public const string BuyerName = "BuyerName";
    public const string Currency = "Currency";
    public const string ExchangeRate = "ExchangeRate";
    public const string OriginalInvoiceRef = "OriginalInvoiceRef";
    public const string TotalExcludingTax = "TotalExcludingTax";
    public const string TotalTax = "TotalTax";
    public const string TotalIncludingTax = "TotalIncludingTax";
    public const string Classification = "Classification";
    public const string Description = "Description";
    public const string Subtotal = "Subtotal";
    public const string TaxType = "TaxType";
    public const string TaxRate = "TaxRate";
    public const string TaxAmount = "TaxAmount";
    public const string TaxExemptionReason = "TaxExemptionReason";
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize)
{
    public int PageCount => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < PageCount;
}

namespace Semak.Core;

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>One mark on the compliance strip.</summary>
public sealed record InvoiceTick(int InvoiceId, int Sequence, string InvoiceNumber, Severity? WorstSeverity);

public sealed record RuleCount(string RuleCode, Severity Severity, int Findings, int Invoices);

public sealed class FindingQuery
{
    public int? BatchId { get; set; }
    public int? InvoiceId { get; set; }
    public CaseStatus? Status { get; set; }
    public Severity? Severity { get; set; }
    public string? RuleCode { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public interface IBatchRepository
{
    Task AddAsync(Batch batch, CancellationToken cancellationToken = default);
    Task<Batch?> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<Batch?> GetLatestAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Batch>> ListAsync(int take, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InvoiceTick>> GetTicksAsync(int batchId, CancellationToken cancellationToken = default);
    Task<PagedResult<Invoice>> GetInvoicesAsync(int batchId, bool onlyWithFindings, string? search, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<bool> CanConnectAsync(CancellationToken cancellationToken = default);
}

public interface IFindingRepository
{
    /// <summary>Loads one finding with its invoice, invoice lines, batch and history.</summary>
    Task<Finding?> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<PagedResult<Finding>> SearchAsync(FindingQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RuleCount>> CountByRuleAsync(int? batchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<CaseStatus, int>> CountByStatusAsync(int? batchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Finding>> GetBatchLevelAsync(int batchId, CancellationToken cancellationToken = default);
    Task<int> CountOpenAsync(CancellationToken cancellationToken = default);
    Task SaveStatusChangeAsync(Finding finding, FindingEvent change, CancellationToken cancellationToken = default);
}

public sealed record StoredFile(string Id, string FileName, string Content, DateTime UploadedAtUtc, string UploadedBy);

public sealed record AuditEntry(DateTime AtUtc, string Actor, string Action, string Subject, IReadOnlyDictionary<string, string> Details);

/// <summary>
/// Keeps things that do not fit rows and columns: the uploaded file exactly as received, and the audit trail.
/// MongoDB in the full set-up, plain files in the quick-start set-up.
/// </summary>
public interface IDocumentStore
{
    string Name { get; }
    Task<string> SaveFileAsync(string fileName, string content, string uploadedBy, DateTime uploadedAtUtc, CancellationToken cancellationToken = default);
    Task<StoredFile?> GetFileAsync(string id, CancellationToken cancellationToken = default);
    Task AppendAuditAsync(AuditEntry entry, CancellationToken cancellationToken = default);
    Task<bool> PingAsync(CancellationToken cancellationToken = default);
}

/// <summary>Ringgit for one unit of a foreign currency on a date. Returns null when no rate is available.</summary>
public interface IExchangeRateProvider
{
    Task<decimal?> GetRinggitPerUnitAsync(string currency, DateTime date, CancellationToken cancellationToken = default);
}

public sealed record OperationResult(bool Succeeded, string? Error = null)
{
    public static OperationResult Ok() => new(true);
    public static OperationResult Fail(string error) => new(false, error);
}

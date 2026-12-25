using Microsoft.Extensions.Logging.Abstractions;
using Semak.Core;

namespace Semak.Tests;

/// <summary>Builds invoices that pass every rule, so each test changes one thing and sees one result.</summary>
public static class TestData
{
    public static readonly DateTime Issued = new(2026, 11, 14, 3, 20, 0, DateTimeKind.Utc);

    public static Invoice CleanInvoice(string number = "INV-1", int sequence = 1)
    {
        return new Invoice
        {
            Sequence = sequence,
            SourceRow = sequence + 1,
            InvoiceNumber = number,
            TypeCode = "01",
            IssuedAtUtc = Issued,
            SubmittedAtUtc = Issued.AddHours(5),
            Status = InvoiceStatus.Valid,
            SupplierTin = "C25845632020",
            SupplierName = "Seri Jati Furniture Works Sdn Bhd",
            SupplierMsic = "31001",
            SupplierState = "13",
            BuyerTin = "C30011223340",
            BuyerName = "Hartamas Interiors Sdn Bhd",
            Currency = "MYR",
            TotalExcludingTax = 4800m,
            TotalTax = 480m,
            TotalIncludingTax = 5280m,
            Lines =
            {
                new InvoiceLine
                {
                    LineNumber = 1, Classification = "022", Description = "Teak dining table, 8 seater", Quantity = 1,
                    UnitPrice = 4800m, Subtotal = 4800m, TaxType = "01", TaxRate = 10m, TaxAmount = 480m
                }
            }
        };
    }

    public static Batch BatchOf(params Invoice[] invoices)
    {
        var batch = new Batch { FileName = "test.csv", UploadedAtUtc = Issued, UploadedBy = "tester" };
        batch.Invoices.AddRange(invoices);
        return batch;
    }

    public static List<Finding> Run(IInvoiceRule rule, Invoice invoice, RuleOptions? options = null) =>
        rule.Check(invoice, new RuleContext(options ?? new RuleOptions(), Issued)).ToList();

    public static List<Finding> RunAll(Batch batch, RuleOptions? options = null) =>
        RuleEngine.CreateDefault(options).Evaluate(batch, Issued).ToList();

    public static string SamplePath(string name) => Path.Combine(AppContext.BaseDirectory, name);
}

public sealed class FixedClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 24, 2, 0, 0, DateTimeKind.Utc);
}

public sealed class FakeDocumentStore : IDocumentStore
{
    public List<StoredFile> Files { get; } = new();
    public List<AuditEntry> Audit { get; } = new();
    public bool FailAudit { get; set; }

    public string Name => "Fake";

    public Task<string> SaveFileAsync(string fileName, string content, string uploadedBy, DateTime uploadedAtUtc, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid().ToString("N");
        Files.Add(new StoredFile(id, fileName, content, uploadedAtUtc, uploadedBy));
        return Task.FromResult(id);
    }

    public Task<StoredFile?> GetFileAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Files.FirstOrDefault(f => f.Id == id));

    public Task AppendAuditAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        if (FailAudit) throw new InvalidOperationException("audit store is down");
        Audit.Add(entry);
        return Task.CompletedTask;
    }

    public Task<bool> PingAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
}

public sealed class FakeBatchRepository : IBatchRepository
{
    public List<Batch> Saved { get; } = new();

    public Task AddAsync(Batch batch, CancellationToken cancellationToken = default)
    {
        batch.Id = Saved.Count + 1;
        Saved.Add(batch);
        return Task.CompletedTask;
    }

    public Task<Batch?> GetAsync(int id, CancellationToken cancellationToken = default) => Task.FromResult(Saved.FirstOrDefault(b => b.Id == id));
    public Task<Batch?> GetLatestAsync(CancellationToken cancellationToken = default) => Task.FromResult(Saved.LastOrDefault());
    public Task<IReadOnlyList<Batch>> ListAsync(int take, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Batch>>(Saved);
    public Task<IReadOnlyList<InvoiceTick>> GetTicksAsync(int batchId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<PagedResult<Invoice>> GetInvoicesAsync(int batchId, bool onlyWithFindings, string? search, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<bool> CanConnectAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
}

public sealed class FakeFindingRepository : IFindingRepository
{
    public List<Finding> Items { get; } = new();
    public List<FindingEvent> Events { get; } = new();

    public Task<Finding?> GetAsync(int id, CancellationToken cancellationToken = default) => Task.FromResult(Items.FirstOrDefault(f => f.Id == id));

    public Task SaveStatusChangeAsync(Finding finding, FindingEvent change, CancellationToken cancellationToken = default)
    {
        Events.Add(change);
        finding.Events.Add(change);
        return Task.CompletedTask;
    }

    public Task<int> CountOpenAsync(CancellationToken cancellationToken = default) => Task.FromResult(Items.Count(f => f.Status == CaseStatus.Open));
    public Task<PagedResult<Finding>> SearchAsync(FindingQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<RuleCount>> CountByRuleAsync(int? batchId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlyDictionary<CaseStatus, int>> CountByStatusAsync(int? batchId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<Finding>> GetBatchLevelAsync(int batchId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

public sealed class FakeRates : IExchangeRateProvider
{
    public Dictionary<string, decimal> Rates { get; } = new();
    public bool Throw { get; set; }
    public int Calls { get; private set; }

    public Task<decimal?> GetRinggitPerUnitAsync(string currency, DateTime date, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Throw) throw new HttpRequestException("network is down");
        return Task.FromResult(Rates.TryGetValue(currency, out var rate) ? rate : (decimal?)null);
    }
}

public static class Services
{
    public static (BatchService Service, FakeBatchRepository Batches, FakeDocumentStore Documents, FakeRates Rates) Batch()
    {
        var batches = new FakeBatchRepository();
        var documents = new FakeDocumentStore();
        var rates = new FakeRates();
        var service = new BatchService(batches, documents, rates, RuleEngine.CreateDefault(), new FixedClock(), NullLogger<BatchService>.Instance);
        return (service, batches, documents, rates);
    }
}

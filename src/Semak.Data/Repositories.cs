using Microsoft.EntityFrameworkCore;
using Semak.Core;

namespace Semak.Data;

public class BatchRepository : IBatchRepository
{
    private readonly SemakDbContext _db;

    public BatchRepository(SemakDbContext db)
    {
        _db = db;
    }

    public async Task AddAsync(Batch batch, CancellationToken cancellationToken = default)
    {
        _db.Batches.Add(batch);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public Task<Batch?> GetAsync(int id, CancellationToken cancellationToken = default) =>
        _db.Batches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public Task<Batch?> GetLatestAsync(CancellationToken cancellationToken = default) =>
        _db.Batches.AsNoTracking().OrderByDescending(b => b.Id).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Batch>> ListAsync(int take, CancellationToken cancellationToken = default) =>
        await _db.Batches.AsNoTracking().OrderByDescending(b => b.Id).Take(take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<InvoiceTick>> GetTicksAsync(int batchId, CancellationToken cancellationToken = default) =>
        await _db.Invoices.AsNoTracking()
            .Where(i => i.BatchId == batchId)
            .OrderBy(i => i.Sequence)
            .Select(i => new InvoiceTick(i.Id, i.Sequence, i.InvoiceNumber, i.WorstSeverity))
            .ToListAsync(cancellationToken);

    public async Task<PagedResult<Invoice>> GetInvoicesAsync(int batchId, bool onlyWithFindings, string? search, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.Invoices.AsNoTracking().Where(i => i.BatchId == batchId);
        if (onlyWithFindings)
        {
            query = query.Where(i => i.FindingCount > 0);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(i => i.InvoiceNumber.Contains(term) || i.BuyerName.Contains(term) || i.SupplierName.Contains(term));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(i => i.Sequence).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<Invoice>(items, total, page, pageSize);
    }

    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _db.Database.CanConnectAsync(cancellationToken);
        }
        catch
        {
            return false;
        }
    }
}

public class FindingRepository : IFindingRepository
{
    private readonly SemakDbContext _db;

    public FindingRepository(SemakDbContext db)
    {
        _db = db;
    }

    public Task<Finding?> GetAsync(int id, CancellationToken cancellationToken = default) =>
        _db.Findings
            .Include(f => f.Batch)
            .Include(f => f.Invoice!).ThenInclude(i => i.Lines)
            .Include(f => f.Events)
            .AsSplitQuery()
            .FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

    public async Task<PagedResult<Finding>> SearchAsync(FindingQuery query, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        IQueryable<Finding> findings = _db.Findings.AsNoTracking();
        if (query.BatchId is not null) findings = findings.Where(f => f.BatchId == query.BatchId);
        if (query.InvoiceId is not null) findings = findings.Where(f => f.InvoiceId == query.InvoiceId);
        if (query.Status is not null) findings = findings.Where(f => f.Status == query.Status);
        if (query.Severity is not null) findings = findings.Where(f => f.Severity == query.Severity);
        if (!string.IsNullOrWhiteSpace(query.RuleCode))
        {
            var code = query.RuleCode.Trim().ToUpper();
            findings = findings.Where(f => f.RuleCode == code);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            findings = findings.Where(f => f.Message.Contains(term) || (f.Invoice != null && f.Invoice.InvoiceNumber.Contains(term)));
        }

        var total = await findings.CountAsync(cancellationToken);
        var items = await findings
            .Include(f => f.Invoice)
            .Include(f => f.Batch)
            .OrderByDescending(f => f.Severity).ThenBy(f => f.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<Finding>(items, total, page, pageSize);
    }

    public async Task<IReadOnlyList<RuleCount>> CountByRuleAsync(int? batchId, CancellationToken cancellationToken = default)
    {
        IQueryable<Finding> findings = _db.Findings.AsNoTracking().Where(f => f.InvoiceId != null);
        if (batchId is not null) findings = findings.Where(f => f.BatchId == batchId);

        var rows = await findings
            .GroupBy(f => new { f.RuleCode, f.Severity })
            .Select(g => new
            {
                g.Key.RuleCode,
                g.Key.Severity,
                Findings = g.Count(),
                Invoices = g.Select(f => f.InvoiceId).Distinct().Count()
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new RuleCount(r.RuleCode, r.Severity, r.Findings, r.Invoices))
            .OrderByDescending(r => r.Invoices).ThenBy(r => r.RuleCode)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<CaseStatus, int>> CountByStatusAsync(int? batchId, CancellationToken cancellationToken = default)
    {
        IQueryable<Finding> findings = _db.Findings.AsNoTracking();
        if (batchId is not null) findings = findings.Where(f => f.BatchId == batchId);

        var rows = await findings
            .GroupBy(f => f.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var result = Enum.GetValues<CaseStatus>().ToDictionary(s => s, _ => 0);
        foreach (var row in rows)
        {
            result[row.Status] = row.Count;
        }
        return result;
    }

    public async Task<IReadOnlyList<Finding>> GetBatchLevelAsync(int batchId, CancellationToken cancellationToken = default) =>
        await _db.Findings.AsNoTracking()
            .Where(f => f.BatchId == batchId && f.InvoiceId == null)
            .OrderByDescending(f => f.Severity).ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

    public Task<int> CountOpenAsync(CancellationToken cancellationToken = default) =>
        _db.Findings.CountAsync(f => f.Status == CaseStatus.Open, cancellationToken);

    public async Task SaveStatusChangeAsync(Finding finding, FindingEvent change, CancellationToken cancellationToken = default)
    {
        _db.FindingEvents.Add(change);
        if (_db.Entry(finding).State == EntityState.Detached)
        {
            _db.Findings.Attach(finding);
            _db.Entry(finding).Property(f => f.Status).IsModified = true;
            _db.Entry(finding).Property(f => f.UpdatedAtUtc).IsModified = true;
        }
        await _db.SaveChangesAsync(cancellationToken);
    }
}

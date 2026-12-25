using Microsoft.Extensions.Logging;

namespace Semak.Core;

/// <summary>Takes an uploaded file through the whole check: keep the original, read it, run the rules, save the result.</summary>
public class BatchService
{
    private readonly IBatchRepository _batches;
    private readonly IDocumentStore _documents;
    private readonly IExchangeRateProvider _rates;
    private readonly RuleEngine _engine;
    private readonly IClock _clock;
    private readonly ILogger<BatchService> _logger;

    public BatchService(IBatchRepository batches, IDocumentStore documents, IExchangeRateProvider rates,
        RuleEngine engine, IClock clock, ILogger<BatchService> logger)
    {
        _batches = batches;
        _documents = documents;
        _rates = rates;
        _engine = engine;
        _clock = clock;
        _logger = logger;
    }

    public async Task<Batch> ImportAsync(string fileName, string content, string uploadedBy, CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var safeName = SafeFileName(fileName);

        // Read first: a file that cannot be read is refused before anything is stored.
        var invoices = CsvInvoiceParser.Parse(content);

        var batch = new Batch
        {
            FileName = safeName,
            UploadedAtUtc = now,
            UploadedBy = uploadedBy
        };
        batch.Invoices.AddRange(invoices);

        _engine.Evaluate(batch, now);
        await AddExchangeRateFindingsAsync(batch, now, cancellationToken);
        RuleEngine.Summarise(batch);

        batch.RawDocumentId = await _documents.SaveFileAsync(safeName, content, uploadedBy, now, cancellationToken);
        await _batches.AddAsync(batch, cancellationToken);

        await TryAuditAsync(new AuditEntry(now, uploadedBy, "batch.checked", "batch:" + batch.Id,
            new Dictionary<string, string>
            {
                ["fileName"] = safeName,
                ["invoices"] = batch.InvoiceCount.ToString(),
                ["findings"] = batch.FindingCount.ToString()
            }), cancellationToken);

        _logger.LogInformation("Checked {FileName}: {Invoices} invoices, {Findings} findings, batch {BatchId}",
            safeName, batch.InvoiceCount, batch.FindingCount, batch.Id);
        return batch;
    }

    /// <summary>Keeps only the file name. Browsers on Windows may send a full path, and the server may run on Linux.</summary>
    public static string SafeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return "upload.csv";
        var name = fileName.Trim();
        var cut = name.LastIndexOfAny(new[] { '/', '\\' });
        if (cut >= 0) name = name.Substring(cut + 1);
        if (name.Length == 0) return "upload.csv";
        return name.Length <= 200 ? name : name.Substring(name.Length - 200);
    }

    /// <summary>
    /// Compares the rate on each foreign-currency invoice with Bank Negara's middle rate for the same day.
    /// If the rate service cannot be reached, the check is skipped and the batch still completes.
    /// </summary>
    private async Task AddExchangeRateFindingsAsync(Batch batch, DateTime now, CancellationToken cancellationToken)
    {
        var options = _engine.Options;
        var context = new RuleContext(options, now);
        var candidates = batch.Invoices
            .Where(i => !string.IsNullOrEmpty(i.Currency) && i.Currency != "MYR" && i.ExchangeRate > 0 && i.IssuedAtUtc is not null)
            .ToList();
        if (candidates.Count == 0) return;

        var lookups = new Dictionary<(string Currency, DateTime Date), decimal?>();
        foreach (var invoice in candidates)
        {
            var key = (invoice.Currency, MalaysiaTime.FromUtc(invoice.IssuedAtUtc!.Value).Date);
            if (!lookups.TryGetValue(key, out var published))
            {
                if (lookups.Count >= options.ExchangeRateMaxLookups) continue;
                try
                {
                    published = await _rates.GetRinggitPerUnitAsync(key.Item1, key.Item2, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Exchange rate lookup failed for {Currency} on {Date}", key.Item1, key.Item2);
                    published = null;
                }
                lookups[key] = published;
            }

            if (published is null || published.Value <= 0) continue;
            var onInvoice = invoice.ExchangeRate!.Value;
            var differencePercent = Math.Abs(onInvoice - published.Value) / published.Value * 100m;
            if (differencePercent > options.ExchangeRateTolerancePercent)
            {
                batch.Findings.Add(context.Make("CURR-02", invoice,
                    $"The invoice uses {RuleContext.Number(onInvoice)} ringgit per {invoice.Currency}. Bank Negara's middle rate for {key.Item2:d MMM yyyy} was {RuleContext.Number(published.Value)}, a difference of {differencePercent:0.0}%.",
                    Fields.ExchangeRate, RuleContext.Number(onInvoice), RuleContext.Number(published.Value)));
            }
        }
    }

    private async Task TryAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await _documents.AppendAuditAsync(entry, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The check itself succeeded. A failed audit write is logged for support, not shown as a failed upload.
            _logger.LogError(ex, "Could not write audit entry {Action} for {Subject}", entry.Action, entry.Subject);
        }
    }
}

/// <summary>Moves an exception through Open, In review, Resolved and Dismissed, and records who did it and why.</summary>
public class ExceptionService
{
    public const int MaxNoteLength = 1000;

    private readonly IFindingRepository _findings;
    private readonly IDocumentStore _documents;
    private readonly IClock _clock;
    private readonly ILogger<ExceptionService> _logger;

    public ExceptionService(IFindingRepository findings, IDocumentStore documents, IClock clock, ILogger<ExceptionService> logger)
    {
        _findings = findings;
        _documents = documents;
        _clock = clock;
        _logger = logger;
    }

    public async Task<OperationResult> ChangeStatusAsync(int findingId, CaseStatus newStatus, string? note, string actor,
        CancellationToken cancellationToken = default)
    {
        var finding = await _findings.GetAsync(findingId, cancellationToken);
        if (finding is null)
        {
            return OperationResult.Fail("That exception no longer exists.");
        }

        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleanNote is not null && cleanNote.Length > MaxNoteLength)
        {
            return OperationResult.Fail($"Keep the note under {MaxNoteLength} characters.");
        }
        if ((newStatus == CaseStatus.Resolved || newStatus == CaseStatus.Dismissed) && cleanNote is null)
        {
            return OperationResult.Fail("Add a note that says what was done, or why this can be dismissed.");
        }
        if (newStatus == finding.Status && cleanNote is null)
        {
            return OperationResult.Fail("Nothing to save. Change the status or add a note.");
        }

        var now = _clock.UtcNow;
        var change = new FindingEvent
        {
            FindingId = finding.Id,
            AtUtc = now,
            Actor = string.IsNullOrWhiteSpace(actor) ? "reviewer" : actor,
            FromStatus = finding.Status,
            ToStatus = newStatus,
            Note = cleanNote
        };
        finding.Status = newStatus;
        finding.UpdatedAtUtc = now;

        await _findings.SaveStatusChangeAsync(finding, change, cancellationToken);

        try
        {
            await _documents.AppendAuditAsync(new AuditEntry(now, change.Actor, "exception.updated", "exception:" + finding.Id,
                new Dictionary<string, string>
                {
                    ["from"] = change.FromStatus.ToString(),
                    ["to"] = change.ToStatus.ToString(),
                    ["rule"] = finding.RuleCode
                }), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not write audit entry for exception {FindingId}", finding.Id);
        }

        return OperationResult.Ok();
    }
}

using System.Text;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Semak.Core;

namespace Semak.Web.Controllers;

public class HomeController : Controller
{
    private readonly IBatchRepository _batches;
    private readonly IFindingRepository _findings;

    public HomeController(IBatchRepository batches, IFindingRepository findings)
    {
        _batches = batches;
        _findings = findings;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new OverviewViewModel
        {
            Latest = await _batches.GetLatestAsync(cancellationToken),
            Recent = await _batches.ListAsync(5, cancellationToken)
        };

        if (model.Latest is not null)
        {
            var id = model.Latest.Id;
            model.Ticks = await _batches.GetTicksAsync(id, cancellationToken);
            model.StatusCounts = await _findings.CountByStatusAsync(id, cancellationToken);
            model.RuleCounts = await _findings.CountByRuleAsync(id, cancellationToken);
            model.Patterns = await _findings.GetBatchLevelAsync(id, cancellationToken);
        }

        return View(model);
    }
}

public class BatchesController : Controller
{
    public const string SampleFileName = "sample_invoices.csv";

    private readonly IBatchRepository _batches;
    private readonly IFindingRepository _findings;
    private readonly IDocumentStore _documents;
    private readonly BatchService _service;
    private readonly IConfiguration _configuration;
    private readonly ILogger<BatchesController> _logger;

    public BatchesController(IBatchRepository batches, IFindingRepository findings, IDocumentStore documents,
        BatchService service, IConfiguration configuration, ILogger<BatchesController> logger)
    {
        _batches = batches;
        _findings = findings;
        _documents = documents;
        _service = service;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        return View(new BatchListViewModel { Batches = await _batches.ListAsync(50, cancellationToken) });
    }

    [HttpPost]
    [RequestSizeLimit(8_000_000)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken cancellationToken)
    {
        var (content, error, code) = await UploadReader.ReadAsync(file, _configuration, cancellationToken);
        if (error is null)
        {
            try
            {
                var batch = await _service.ImportAsync(file!.FileName, content!, Actor(), cancellationToken);
                TempData["Notice"] = $"Checked {Ui.Plural(batch.InvoiceCount, "invoice", "invoices")} from {batch.FileName}.";
                return RedirectToAction(nameof(Details), new { id = batch.Id });
            }
            catch (InvoiceFileException ex)
            {
                _logger.LogInformation("Upload refused with {Code}: {Message}", ex.Code, ex.Message);
                error = ex.Message;
                code = ex.Code;
            }
        }

        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View(nameof(Index), new BatchListViewModel
        {
            Batches = await _batches.ListAsync(50, cancellationToken),
            Error = error,
            ErrorCode = code
        });
    }

    public async Task<IActionResult> Details(int id, bool onlyWithFindings = false, string? search = null, int p = 1,
        CancellationToken cancellationToken = default)
    {
        var batch = await _batches.GetAsync(id, cancellationToken);
        if (batch is null) return NotFound();

        return View(new BatchDetailViewModel
        {
            Batch = batch,
            Ticks = await _batches.GetTicksAsync(id, cancellationToken),
            StatusCounts = await _findings.CountByStatusAsync(id, cancellationToken),
            RuleCounts = await _findings.CountByRuleAsync(id, cancellationToken),
            Patterns = await _findings.GetBatchLevelAsync(id, cancellationToken),
            Invoices = await _batches.GetInvoicesAsync(id, onlyWithFindings, search, p, 25, cancellationToken),
            OnlyWithFindings = onlyWithFindings,
            Search = search
        });
    }

    /// <summary>Returns the file exactly as it was uploaded.</summary>
    public async Task<IActionResult> Original(int id, CancellationToken cancellationToken)
    {
        var batch = await _batches.GetAsync(id, cancellationToken);
        if (batch?.RawDocumentId is null) return NotFound();
        var stored = await _documents.GetFileAsync(batch.RawDocumentId, cancellationToken);
        if (stored is null) return NotFound();
        return File(Encoding.UTF8.GetBytes(stored.Content), "text/csv", stored.FileName);
    }

    private string Actor() => User.Identity?.Name ?? "reviewer";
}

public class ExceptionsController : Controller
{
    private readonly IFindingRepository _findings;
    private readonly IBatchRepository _batches;
    private readonly ExceptionService _service;

    public ExceptionsController(IFindingRepository findings, IBatchRepository batches, ExceptionService service)
    {
        _findings = findings;
        _batches = batches;
        _service = service;
    }

    public async Task<IActionResult> Index(int? batchId, int? invoiceId, CaseStatus? status, Severity? severity, string? rule,
        string? search, int p = 1, CancellationToken cancellationToken = default)
    {
        var query = new FindingQuery
        {
            BatchId = batchId,
            InvoiceId = invoiceId,
            Status = status,
            Severity = severity,
            RuleCode = rule,
            Search = search,
            Page = p,
            PageSize = 25
        };

        return View(new ExceptionListViewModel
        {
            Query = query,
            Results = await _findings.SearchAsync(query, cancellationToken),
            Batch = batchId is null ? null : await _batches.GetAsync(batchId.Value, cancellationToken)
        });
    }

    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var model = await BuildAsync(id, cancellationToken);
        if (model is null) return NotFound();
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Update(int id, CaseStatus status, string? note, CancellationToken cancellationToken)
    {
        var result = await _service.ChangeStatusAsync(id, status, note, User.Identity?.Name ?? "reviewer", cancellationToken);
        if (result.Succeeded)
        {
            TempData["Notice"] = "Saved. The exception is now " + Ui.StatusLabel(status).ToLowerInvariant() + ".";
            return RedirectToAction(nameof(Details), new { id });
        }

        var model = await BuildAsync(id, cancellationToken);
        if (model is null) return NotFound();
        model.Error = result.Error;
        model.DraftNote = note;
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View(nameof(Details), model);
    }

    private async Task<ExceptionDetailViewModel?> BuildAsync(int id, CancellationToken cancellationToken)
    {
        var finding = await _findings.GetAsync(id, cancellationToken);
        if (finding is null) return null;
        return new ExceptionDetailViewModel
        {
            Finding = finding,
            Rule = RuleCatalog.Get(finding.RuleCode),
            Line = finding.LineNumber is null
                ? null
                : finding.Invoice?.Lines.FirstOrDefault(l => l.LineNumber == finding.LineNumber)
        };
    }
}

public class RulesController : Controller
{
    public IActionResult Index() => View(RuleCatalog.All);
}

public class HelpController : Controller
{
    public IActionResult Index() => View(HelpArticles.All);
}

/// <summary>
/// One place for every failure. Pages get a plain screen with a reference code.
/// API callers get the same information as a problem-details JSON document.
/// </summary>
[IgnoreAntiforgeryToken]
[ApiExplorerSettings(IgnoreApi = true)]
public class ErrorController : Controller
{
    private readonly ILogger<ErrorController> _logger;

    public ErrorController(ILogger<ErrorController> logger)
    {
        _logger = logger;
    }

    [Route("error")]
    [Route("error/{code:int}")]
    public IActionResult Index(int? code)
    {
        var reference = CorrelationIdMiddleware.Get(HttpContext);
        var failure = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        var reExecute = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var originalPath = failure?.Path ?? reExecute?.OriginalPath ?? HttpContext.Request.Path.Value ?? "";

        var status = code ?? StatusCodes.Status500InternalServerError;
        if (failure?.Error is not null)
        {
            status = StatusCodes.Status500InternalServerError;
            _logger.LogError(failure.Error, "Unhandled error on {Path}, reference {Reference}", originalPath, reference);
        }

        var (title, detail) = status switch
        {
            404 => ("That page does not exist", "The address may be mistyped, or the item was removed."),
            400 => ("That request could not be read", "Go back and try again. If you were sending a form, reload the page first."),
            413 => ("That file is too large", "Files can be up to 5 MB. Split the export into smaller files."),
            _ => ("Something went wrong", "Nothing was lost. Try again, and if it keeps happening give the reference code to support.")
        };

        if (originalPath.StartsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
            problem.Extensions["reference"] = reference;
            return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
        }

        Response.StatusCode = status;
        return View("Error", new ErrorViewModel { StatusCode = status, Title = title, Detail = detail, Reference = reference });
    }
}

/// <summary>Shared by the page and the API so both refuse the same files for the same reasons.</summary>
public static class UploadReader
{
    public static async Task<(string? Content, string? Error, string? Code)> ReadAsync(IFormFile? file, IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var maxBytes = configuration.GetValue<long?>("Upload:MaxBytes") ?? 5_242_880;

        if (file is null || file.Length == 0)
        {
            return (null, "Choose a file first.", "FILE-03");
        }
        if (file.Length > maxBytes)
        {
            return (null, $"The file is {file.Length / 1_048_576.0:0.0} MB. The limit is {maxBytes / 1_048_576.0:0.#} MB. Split it into smaller files.", "FILE-02");
        }
        if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Only comma-separated files (.csv) are accepted. Save the export as CSV and try again.", "FILE-01");
        }

        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var content = await reader.ReadToEndAsync(cancellationToken);
        return (content, null, null);
    }
}

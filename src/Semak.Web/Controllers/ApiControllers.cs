using Microsoft.AspNetCore.Mvc;
using Semak.Core;

namespace Semak.Web.Controllers;

public sealed record RuleDto(string Code, string Title, Severity Severity, string Category, string Why, string HowToFix, string Source, string? SourceUrl);

public sealed record BatchDto(int Id, string FileName, DateTime UploadedAtUtc, string UploadedBy, int Invoices,
    int InvoicesToFix, int InvoicesToCheck, int Cancelled, int Findings);

public sealed record ExceptionDto(int Id, string Reference, int BatchId, int? InvoiceId, string? InvoiceNumber, int? LineNumber,
    string RuleCode, string RuleTitle, Severity Severity, CaseStatus Status, string Message, string? Field,
    string? ActualValue, string? ExpectedValue, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);

public sealed record PageDto<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize, int PageCount);

public sealed class ExceptionUpdateRequest
{
    public CaseStatus Status { get; set; }
    public string? Note { get; set; }
}

internal static class Dto
{
    public static BatchDto From(Batch b) => new(b.Id, b.FileName, b.UploadedAtUtc, b.UploadedBy, b.InvoiceCount,
        b.ErrorInvoiceCount, b.WarningInvoiceCount, b.CancelledCount, b.FindingCount);

    public static ExceptionDto From(Finding f) => new(f.Id, f.Reference, f.BatchId, f.InvoiceId, f.Invoice?.InvoiceNumber, f.LineNumber,
        f.RuleCode, RuleCatalog.Get(f.RuleCode).Title, f.Severity, f.Status, f.Message, f.Field,
        f.ActualValue, f.ExpectedValue, f.CreatedAtUtc, f.UpdatedAtUtc);
}

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/v1/rules")]
[Produces("application/json")]
public class RulesApiController : ControllerBase
{
    /// <summary>Every rule this tool checks, with its reason and source.</summary>
    [HttpGet]
    public ActionResult<IReadOnlyList<RuleDto>> List() =>
        Ok(RuleCatalog.All.Select(r => new RuleDto(r.Code, r.Title, r.Severity, r.Category, r.Why, r.HowToFix, r.Source, r.SourceUrl)).ToList());
}

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/v1/batches")]
[Produces("application/json")]
public class BatchesApiController : ControllerBase
{
    private readonly IBatchRepository _batches;
    private readonly BatchService _service;
    private readonly IConfiguration _configuration;

    public BatchesApiController(IBatchRepository batches, BatchService service, IConfiguration configuration)
    {
        _batches = batches;
        _service = service;
        _configuration = configuration;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BatchDto>>> List([FromQuery] int take = 20, CancellationToken cancellationToken = default)
    {
        var batches = await _batches.ListAsync(Math.Clamp(take, 1, 100), cancellationToken);
        return Ok(batches.Select(b => Dto.From(b)).ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<BatchDto>> Get(int id, CancellationToken cancellationToken)
    {
        var batch = await _batches.GetAsync(id, cancellationToken);
        if (batch is null) return NotFound();
        return Ok(Dto.From(batch));
    }

    /// <summary>Checks a CSV file. Send it as multipart form data in a field named "file".</summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(8_000_000)]
    public async Task<ActionResult<BatchDto>> Create(IFormFile? file, CancellationToken cancellationToken)
    {
        var (content, error, code) = await UploadReader.ReadAsync(file, _configuration, cancellationToken);
        if (error is not null)
        {
            return Refuse(error, code);
        }

        try
        {
            var batch = await _service.ImportAsync(file!.FileName, content!, User.Identity?.Name ?? "api", cancellationToken);
            return CreatedAtAction(nameof(Get), new { id = batch.Id }, Dto.From(batch));
        }
        catch (InvoiceFileException ex)
        {
            return Refuse(ex.Message, ex.Code);
        }
    }

    private ObjectResult Refuse(string message, string? code)
    {
        var problem = new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "The file was refused", Detail = message };
        problem.Extensions["code"] = code;
        problem.Extensions["reference"] = CorrelationIdMiddleware.Get(HttpContext);
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }
}

[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/v1/exceptions")]
[Produces("application/json")]
public class ExceptionsApiController : ControllerBase
{
    private readonly IFindingRepository _findings;
    private readonly ExceptionService _service;

    public ExceptionsApiController(IFindingRepository findings, ExceptionService service)
    {
        _findings = findings;
        _service = service;
    }

    [HttpGet]
    public async Task<ActionResult<PageDto<ExceptionDto>>> Search([FromQuery] int? batchId, [FromQuery] CaseStatus? status,
        [FromQuery] Severity? severity, [FromQuery] string? rule, [FromQuery] string? search,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var result = await _findings.SearchAsync(new FindingQuery
        {
            BatchId = batchId,
            Status = status,
            Severity = severity,
            RuleCode = rule,
            Search = search,
            Page = pageNumber,
            PageSize = pageSize
        }, cancellationToken);

        return Ok(new PageDto<ExceptionDto>(result.Items.Select(f => Dto.From(f)).ToList(), result.Total, result.Page, result.PageSize, result.PageCount));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ExceptionDto>> Get(int id, CancellationToken cancellationToken)
    {
        var finding = await _findings.GetAsync(id, cancellationToken);
        if (finding is null) return NotFound();
        return Ok(Dto.From(finding));
    }

    /// <summary>Changes the status of an exception. A note is required to resolve or dismiss.</summary>
    [HttpPatch("{id:int}")]
    public async Task<ActionResult<ExceptionDto>> Update(int id, [FromBody] ExceptionUpdateRequest request, CancellationToken cancellationToken)
    {
        var existing = await _findings.GetAsync(id, cancellationToken);
        if (existing is null) return NotFound();

        var result = await _service.ChangeStatusAsync(id, request.Status, request.Note, User.Identity?.Name ?? "api", cancellationToken);
        if (!result.Succeeded)
        {
            return Problem(detail: result.Error, statusCode: StatusCodes.Status400BadRequest, title: "The update was refused");
        }

        var updated = await _findings.GetAsync(id, cancellationToken);
        return Ok(Dto.From(updated!));
    }
}

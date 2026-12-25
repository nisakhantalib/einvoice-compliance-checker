using Semak.Core;

namespace Semak.Web;

public class OverviewViewModel
{
    public Batch? Latest { get; set; }
    public IReadOnlyList<InvoiceTick> Ticks { get; set; } = Array.Empty<InvoiceTick>();
    public IReadOnlyDictionary<CaseStatus, int> StatusCounts { get; set; } = new Dictionary<CaseStatus, int>();
    public IReadOnlyList<RuleCount> RuleCounts { get; set; } = Array.Empty<RuleCount>();
    public IReadOnlyList<Finding> Patterns { get; set; } = Array.Empty<Finding>();
    public IReadOnlyList<Batch> Recent { get; set; } = Array.Empty<Batch>();

    public int Count(CaseStatus status) => StatusCounts.TryGetValue(status, out var count) ? count : 0;
}

public class BatchListViewModel
{
    public IReadOnlyList<Batch> Batches { get; set; } = Array.Empty<Batch>();
    public string? Error { get; set; }
    public string? ErrorCode { get; set; }
}

public class BatchDetailViewModel
{
    public Batch Batch { get; set; } = new();
    public IReadOnlyList<InvoiceTick> Ticks { get; set; } = Array.Empty<InvoiceTick>();
    public IReadOnlyDictionary<CaseStatus, int> StatusCounts { get; set; } = new Dictionary<CaseStatus, int>();
    public IReadOnlyList<RuleCount> RuleCounts { get; set; } = Array.Empty<RuleCount>();
    public IReadOnlyList<Finding> Patterns { get; set; } = Array.Empty<Finding>();
    public PagedResult<Invoice> Invoices { get; set; } = new(Array.Empty<Invoice>(), 0, 1, 25);
    public bool OnlyWithFindings { get; set; }
    public string? Search { get; set; }

    public int Count(CaseStatus status) => StatusCounts.TryGetValue(status, out var count) ? count : 0;
}

public class ExceptionListViewModel
{
    public PagedResult<Finding> Results { get; set; } = new(Array.Empty<Finding>(), 0, 1, 25);
    public FindingQuery Query { get; set; } = new();
    public Batch? Batch { get; set; }
}

public class ExceptionDetailViewModel
{
    public Finding Finding { get; set; } = new();
    public RuleDefinition Rule { get; set; } = RuleCatalog.Get("");
    public InvoiceLine? Line { get; set; }
    public string? Error { get; set; }
    public string? DraftNote { get; set; }
}

public class RuleTableModel
{
    public IReadOnlyList<RuleCount> Rules { get; set; } = Array.Empty<RuleCount>();
    public Batch Batch { get; set; } = new();
}

public class ErrorViewModel
{
    public int StatusCode { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Reference { get; set; } = "";
}

public sealed record HelpArticle(string Title, string Level, string Symptom, IReadOnlyList<string> Steps);

public static class HelpArticles
{
    public static readonly IReadOnlyList<HelpArticle> All = new List<HelpArticle>
    {
        new("The upload says columns are missing (FILE-01)", "Level 1",
            "The file was refused with a list of column names.",
            new[]
            {
                "Open the file in a spreadsheet and compare its first row with the sample file on the Batches page.",
                "Column names must match exactly. Order does not matter, and extra columns are ignored.",
                "Export again from the source system with the missing columns switched on, then upload the new file."
            }),
        new("The upload says the file is too large (FILE-02)", "Level 1",
            "The file is over 5 MB or over 20,000 rows.",
            new[]
            {
                "Split the export by date range, for example one file per week.",
                "Upload each part. Each becomes its own batch."
            }),
        new("The upload says the file is empty (FILE-03)", "Level 1",
            "The file has no rows under the header, or it is not a comma-separated file.",
            new[]
            {
                "Check the file was saved as CSV (comma delimited), not as an Excel workbook.",
                "Open it in a text editor. The first line should start with InvoiceNumber."
            }),
        new("A page shows 'Something went wrong' with a reference code", "Level 2",
            "An unexpected error. The reference code links the screen to the server logs.",
            new[]
            {
                "Ask the user for the reference code on the page. It is also in the X-Correlation-Id response header.",
                "Search the application logs for that code. Every log line of the failed request carries it as CorrelationId.",
                "Open /health. If 'database' or 'document-store' is Unhealthy, fix that first and ask the user to retry.",
                "If both are healthy, pass the log lines and the reference code to Level 3."
            }),
        new("The health page reports the database or document store as Unhealthy", "Level 2",
            "/health returns status Unhealthy and uploads fail.",
            new[]
            {
                "For local set-ups, run 'docker compose ps' in the project folder. Both sqlserver and mongo should be 'running'.",
                "If a container stopped, run 'docker compose up -d' and reload /health.",
                "Check the connection strings in the environment match the running services.",
                "If the services are up and the check still fails, escalate with the health output and the last 50 log lines."
            }),
        new("No exchange-rate findings appear for foreign-currency invoices", "Level 2",
            "Rule CURR-02 produced nothing even though the file has invoices in other currencies.",
            new[]
            {
                "This is expected when Bank Negara publishes no rate for that day (weekends and public holidays).",
                "Check the logs for 'Exchange rate lookup failed' or 'Bank Negara API answered'. A network block or timeout skips the check without failing the upload.",
                "Confirm ExchangeRates:Enabled is true in the settings."
            }),
        new("A rule gives wrong results after LHDN changes a code table", "Level 3",
            "Valid codes are flagged, or new codes are not recognised.",
            new[]
            {
                "Compare the table in src/Semak.Core/CodeTables.cs with the current table on the LHDN SDK site.",
                "Change the table in that one file and add or update a test in tests/Semak.Tests/RuleTests.cs.",
                "Run 'dotnet test'. The pipeline blocks the merge if any test fails.",
                "Batches checked before the change keep their old findings. Upload the file again to re-check it."
            })
    };
}

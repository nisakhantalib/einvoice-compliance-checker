using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Semak.Core;
using Semak.Data;

namespace Semak.Tests;

public class SampleFileTests
{
    /// <summary>
    /// The sample file was built with planted mistakes, and the expected counts were written by a separate script.
    /// If a rule changes what it catches, this test says exactly which rule.
    /// </summary>
    [Fact]
    public async Task The_sample_file_produces_exactly_the_planted_findings()
    {
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(TestData.SamplePath("sample_manifest.json")));
        var expected = manifest.RootElement;
        var (service, batches, documents, _) = Services.Batch();

        var batch = await service.ImportAsync("sample_invoices.csv", await File.ReadAllTextAsync(TestData.SamplePath("sample_invoices.csv")), "tester");

        Assert.Equal(expected.GetProperty("invoices").GetInt32(), batch.InvoiceCount);
        Assert.Equal(expected.GetProperty("cancelled").GetInt32(), batch.CancelledCount);

        var actualByRule = batch.Findings.Where(f => f.Invoice is not null)
            .GroupBy(f => f.RuleCode).ToDictionary(g => g.Key, g => g.Count());
        foreach (var rule in expected.GetProperty("invoiceFindingsByRule").EnumerateObject())
        {
            Assert.True(actualByRule.TryGetValue(rule.Name, out var count), $"Rule {rule.Name} found nothing.");
            Assert.True(rule.Value.GetInt32() == count, $"Rule {rule.Name}: expected {rule.Value.GetInt32()} findings, got {count}.");
        }
        Assert.Equal(expected.GetProperty("invoiceFindingsByRule").EnumerateObject().Count(), actualByRule.Count);

        Assert.Equal(expected.GetProperty("errorInvoices").GetInt32(), batch.ErrorInvoiceCount);
        Assert.Equal(expected.GetProperty("warningInvoices").GetInt32(), batch.WarningInvoiceCount);

        var pattern = Assert.Single(batch.Findings, f => f.Invoice is null);
        Assert.Equal("PATTERN-02", pattern.RuleCode);
        Assert.Contains("45A", pattern.Message);

        foreach (var example in expected.GetProperty("examples").EnumerateObject())
        {
            Assert.Contains(batch.Findings, f => f.RuleCode == example.Name && f.Invoice?.InvoiceNumber == example.Value.GetString());
        }

        Assert.Same(batch, Assert.Single(batches.Saved));
        Assert.Equal(batch.RawDocumentId, Assert.Single(documents.Files).Id);
    }
}

public class BatchServiceTests
{
    private const string Header =
        "InvoiceNumber,TypeCode,IssuedAtUtc,SubmittedAtUtc,Status,SupplierTin,SupplierName,BuyerTin,BuyerName,Currency,ExchangeRate,TotalExcludingTax,TotalTax,TotalIncludingTax,LineNumber,Classification,Description,Subtotal,TaxType,TaxRate,TaxAmount";

    private static string UsdRow(string rate) =>
        $"A-1,01,2026-11-14T03:20:00Z,2026-11-14T08:00:00Z,Valid,C25845632020,Supplier,C30011223340,Buyer,USD,{rate},100.00,10.00,110.00,1,022,Chair,100.00,01,10,10.00";

    [Fact]
    public async Task The_original_file_is_kept_unchanged_and_the_check_is_audited()
    {
        var (service, _, documents, _) = Services.Batch();
        var text = Header + "\n" + UsdRow("4.2");

        var batch = await service.ImportAsync(@"C:\exports\november.csv", text, "nisa");

        Assert.Equal("november.csv", batch.FileName);
        Assert.Equal(text, Assert.Single(documents.Files).Content);
        var audit = Assert.Single(documents.Audit);
        Assert.Equal("batch.checked", audit.Action);
        Assert.Equal("nisa", audit.Actor);
    }

    [Fact]
    public async Task An_unreadable_file_is_refused_and_nothing_is_stored()
    {
        var (service, batches, documents, _) = Services.Batch();

        await Assert.ThrowsAsync<InvoiceFileException>(() => service.ImportAsync("bad.csv", "just,some,text\n1,2,3", "nisa"));

        Assert.Empty(batches.Saved);
        Assert.Empty(documents.Files);
    }

    [Fact]
    public async Task A_rate_far_from_the_published_rate_is_a_warning()
    {
        var (service, _, _, rates) = Services.Batch();
        rates.Rates["USD"] = 4.20m;

        var batch = await service.ImportAsync("a.csv", Header + "\n" + UsdRow("0.2381"), "nisa");

        var finding = Assert.Single(batch.Findings);
        Assert.Equal("CURR-02", finding.RuleCode);
        Assert.Equal(Severity.Warning, finding.Severity);
        Assert.Equal(1, batch.WarningInvoiceCount);
    }

    [Fact]
    public async Task A_rate_within_five_percent_of_the_published_rate_passes()
    {
        var (service, _, _, rates) = Services.Batch();
        rates.Rates["USD"] = 4.20m;

        var batch = await service.ImportAsync("a.csv", Header + "\n" + UsdRow("4.30"), "nisa");

        Assert.Empty(batch.Findings);
    }

    [Fact]
    public async Task When_the_rate_service_is_down_the_file_is_still_checked()
    {
        var (service, batches, _, rates) = Services.Batch();
        rates.Throw = true;

        var batch = await service.ImportAsync("a.csv", Header + "\n" + UsdRow("0.2381"), "nisa");

        Assert.Empty(batch.Findings);
        Assert.Single(batches.Saved);
    }

    [Fact]
    public async Task A_failed_audit_write_does_not_fail_the_upload()
    {
        var (service, batches, documents, _) = Services.Batch();
        documents.FailAudit = true;

        await service.ImportAsync("a.csv", Header + "\n" + UsdRow("4.2"), "nisa");

        Assert.Single(batches.Saved);
    }
}

public class ExceptionServiceTests
{
    private static (ExceptionService Service, FakeFindingRepository Findings, Finding Finding) Create()
    {
        var findings = new FakeFindingRepository();
        var finding = new Finding { Id = 128, RuleCode = "CALC-01", Severity = Severity.Error, Status = CaseStatus.Open };
        findings.Items.Add(finding);
        var service = new ExceptionService(findings, new FakeDocumentStore(), new FixedClock(), NullLogger<ExceptionService>.Instance);
        return (service, findings, finding);
    }

    [Fact]
    public async Task Moving_to_in_review_needs_no_note_and_is_recorded()
    {
        var (service, findings, finding) = Create();

        var result = await service.ChangeStatusAsync(128, CaseStatus.InReview, null, "nisa");

        Assert.True(result.Succeeded);
        Assert.Equal(CaseStatus.InReview, finding.Status);
        var change = Assert.Single(findings.Events);
        Assert.Equal(CaseStatus.Open, change.FromStatus);
        Assert.Equal(CaseStatus.InReview, change.ToStatus);
        Assert.Equal("nisa", change.Actor);
    }

    [Theory]
    [InlineData(CaseStatus.Resolved)]
    [InlineData(CaseStatus.Dismissed)]
    public async Task Resolving_or_dismissing_without_a_note_is_refused(CaseStatus status)
    {
        var (service, findings, finding) = Create();

        var result = await service.ChangeStatusAsync(128, status, "   ", "nisa");

        Assert.False(result.Succeeded);
        Assert.Contains("note", result.Error);
        Assert.Equal(CaseStatus.Open, finding.Status);
        Assert.Empty(findings.Events);
    }

    [Fact]
    public async Task Resolving_with_a_note_keeps_the_note_in_the_history()
    {
        var (service, _, finding) = Create();

        var result = await service.ChangeStatusAsync(128, CaseStatus.Resolved, "  Credit note CN-14 issued.  ", "nisa");

        Assert.True(result.Succeeded);
        Assert.Equal(CaseStatus.Resolved, finding.Status);
        Assert.Equal("Credit note CN-14 issued.", Assert.Single(finding.Events).Note);
    }

    [Fact]
    public async Task Saving_with_no_change_and_no_note_is_refused()
    {
        var (service, _, _) = Create();

        var result = await service.ChangeStatusAsync(128, CaseStatus.Open, null, "nisa");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_note_longer_than_the_limit_is_refused()
    {
        var (service, _, _) = Create();

        var result = await service.ChangeStatusAsync(128, CaseStatus.Resolved, new string('x', ExceptionService.MaxNoteLength + 1), "nisa");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task An_unknown_exception_is_refused()
    {
        var (service, _, _) = Create();

        var result = await service.ChangeStatusAsync(999, CaseStatus.Resolved, "done", "nisa");

        Assert.False(result.Succeeded);
    }
}

public class BankNegaraResponseTests
{
    [Fact]
    public void The_middle_rate_is_read_from_the_documented_shape()
    {
        const string json = """{"data":{"currency_code":"USD","unit":1,"rate":{"date":"2026-11-13","buying_rate":4.19,"selling_rate":4.21,"middle_rate":4.2}},"meta":{"quote":"rm","session":"1200"}}""";

        Assert.Equal(4.2m, BnmExchangeRateClient.ParseRinggitPerUnit(json));
    }

    [Fact]
    public void A_rate_quoted_per_100_units_is_divided_by_the_unit()
    {
        const string json = """{"data":{"currency_code":"JPY","unit":100,"rate":{"middle_rate":2.85}}}""";

        Assert.Equal(0.0285m, BnmExchangeRateClient.ParseRinggitPerUnit(json));
    }

    [Theory]
    [InlineData("""{"message":"No records found"}""")]
    [InlineData("""{"data":[]}""")]
    [InlineData("""{"data":{"rate":{"middle_rate":null}}}""")]
    [InlineData("not json at all")]
    public void Any_other_answer_gives_no_rate_instead_of_an_error(string json)
    {
        Assert.Null(BnmExchangeRateClient.ParseRinggitPerUnit(json));
    }
}

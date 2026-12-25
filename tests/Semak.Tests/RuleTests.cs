using Semak.Core;

namespace Semak.Tests;

public class RuleTests
{
    private static List<string> Codes(IEnumerable<Finding> findings) => findings.Select(f => f.RuleCode).ToList();

    [Fact]
    public void A_clean_invoice_passes_every_rule()
    {
        var batch = TestData.BatchOf(TestData.CleanInvoice());

        var findings = TestData.RunAll(batch);

        Assert.Empty(findings);
        Assert.Null(batch.Invoices[0].WorstSeverity);
        Assert.Equal(0, batch.AttentionCount);
    }

    // ---------------------------------------------------------------- Fields and codes

    [Fact]
    public void An_empty_buyer_name_is_a_missing_required_field()
    {
        var invoice = TestData.CleanInvoice();
        invoice.BuyerName = "";

        var finding = Assert.Single(TestData.Run(new RequiredFieldsRule(), invoice));

        Assert.Equal("FIELD-01", finding.RuleCode);
        Assert.Equal(Fields.BuyerName, finding.Field);
        Assert.Equal(Severity.Error, finding.Severity);
    }

    [Fact]
    public void An_unreadable_line_amount_is_reported_with_its_line_number()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].TaxAmount = null;

        var finding = Assert.Single(TestData.Run(new RequiredFieldsRule(), invoice));

        Assert.Equal(Fields.TaxAmount, finding.Field);
        Assert.Equal(1, finding.LineNumber);
    }

    [Theory]
    [InlineData("01", true)]
    [InlineData("14", true)]
    [InlineData("05", false)]
    [InlineData("1", false)]
    public void Only_the_eight_LHDN_type_codes_are_accepted(string code, bool valid)
    {
        var invoice = TestData.CleanInvoice();
        invoice.TypeCode = code;

        var codes = Codes(TestData.Run(new CodeTableRule(), invoice));

        Assert.Equal(!valid, codes.Contains("CODE-01"));
    }

    [Theory]
    [InlineData("001", true)]
    [InlineData("045", true)]
    [InlineData("000", false)]
    [InlineData("046", false)]
    [InlineData("45A", false)]
    [InlineData("22", false)]
    public void Classification_codes_run_from_001_to_045(string code, bool valid)
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].Classification = code;

        var codes = Codes(TestData.Run(new CodeTableRule(), invoice));

        Assert.Equal(!valid, codes.Contains("CODE-03"));
    }

    [Theory]
    [InlineData("06", true)]
    [InlineData("E", true)]
    [InlineData("07", false)]
    public void Only_the_seven_LHDN_tax_types_are_accepted(string type, bool valid)
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].TaxType = type;

        var codes = Codes(TestData.Run(new CodeTableRule(), invoice));

        Assert.Equal(!valid, codes.Contains("CODE-02"));
    }

    [Fact]
    public void A_state_name_instead_of_a_state_code_is_flagged()
    {
        var invoice = TestData.CleanInvoice();
        invoice.SupplierState = "Selangor";

        Assert.Contains("CODE-04", Codes(TestData.Run(new CodeTableRule(), invoice)));
    }

    [Fact]
    public void A_four_digit_business_activity_code_is_flagged()
    {
        var invoice = TestData.CleanInvoice();
        invoice.SupplierMsic = "4649";

        Assert.Contains("CODE-05", Codes(TestData.Run(new CodeTableRule(), invoice)));
    }

    [Theory]
    [InlineData("C25845632020", true)]      // company: prefix C, ends with 0
    [InlineData("IG84562077101", true)]     // individual: prefix IG
    [InlineData("EI00000000010", true)]     // general number used for consolidated e-Invoices
    [InlineData("PT1234560", true)]
    [InlineData("C1234567891", false)]      // company number must end with 0
    [InlineData("SG84562077101", false)]    // old individual prefix
    [InlineData("12345678", false)]         // no prefix
    [InlineData("C3001122334012345", false)] // longer than 14 characters
    public void Tax_identification_numbers_follow_the_LHDN_format(string tin, bool valid)
    {
        Assert.Equal(valid, CodeTables.IsValidTin(tin));

        var invoice = TestData.CleanInvoice();
        invoice.BuyerTin = tin;
        Assert.Equal(!valid, Codes(TestData.Run(new TinFormatRule(), invoice)).Contains("TIN-01"));
    }

    [Fact]
    public void A_foreign_currency_invoice_needs_an_exchange_rate()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Currency = "USD";

        Assert.Equal("CURR-01", Assert.Single(TestData.Run(new ExchangeRatePresentRule(), invoice)).RuleCode);

        invoice.ExchangeRate = 4.2m;
        Assert.Empty(TestData.Run(new ExchangeRatePresentRule(), invoice));
    }

    [Fact]
    public void An_exemption_needs_a_reason()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].TaxType = "E";

        Assert.Equal("EXEMPT-01", Assert.Single(TestData.Run(new ExemptionReasonRule(), invoice)).RuleCode);

        invoice.Lines[0].TaxExemptionReason = "Exemption order reference";
        Assert.Empty(TestData.Run(new ExemptionReasonRule(), invoice));
    }

    [Fact]
    public void A_credit_note_must_point_to_the_original_invoice()
    {
        var invoice = TestData.CleanInvoice();
        invoice.TypeCode = "02";

        Assert.Equal("REF-01", Assert.Single(TestData.Run(new OriginalReferenceRule(), invoice)).RuleCode);

        invoice.OriginalInvoiceRef = "INV-0";
        Assert.Empty(TestData.Run(new OriginalReferenceRule(), invoice));
    }

    // ---------------------------------------------------------------- Arithmetic and tax

    [Fact]
    public void Tax_of_288_on_4800_at_ten_percent_is_wrong_and_480_is_expected()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].TaxAmount = 288m;

        var finding = Assert.Single(TestData.Run(new LineTaxRule(), invoice));

        Assert.Equal("CALC-01", finding.RuleCode);
        Assert.Equal("288.00", finding.ActualValue);
        Assert.Equal("480.00", finding.ExpectedValue);
    }

    [Fact]
    public void A_one_sen_rounding_difference_is_tolerated()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].Subtotal = 33.33m;
        invoice.Lines[0].TaxRate = 6m;      // 1.9998, rounds to 2.00
        invoice.Lines[0].TaxType = "02";
        invoice.Lines[0].TaxAmount = 1.99m;

        Assert.Empty(TestData.Run(new LineTaxRule(), invoice));
    }

    [Fact]
    public void Tax_on_a_not_applicable_line_is_flagged()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].TaxType = "06";
        invoice.Lines[0].TaxRate = 0m;
        invoice.Lines[0].TaxAmount = 25m;

        Assert.Equal("CALC-03", Assert.Single(TestData.Run(new LineTaxRule(), invoice)).RuleCode);
    }

    [Fact]
    public void Seven_percent_service_tax_is_unusual_but_only_a_warning()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].TaxType = "02";
        invoice.Lines[0].TaxRate = 7m;
        invoice.Lines[0].TaxAmount = 336m;

        var finding = Assert.Single(TestData.Run(new LineTaxRule(), invoice));

        Assert.Equal("CALC-04", finding.RuleCode);
        Assert.Equal(Severity.Warning, finding.Severity);
    }

    [Fact]
    public void A_total_that_is_ten_ringgit_out_is_flagged_once()
    {
        var invoice = TestData.CleanInvoice();
        invoice.TotalIncludingTax = 5290m;

        var finding = Assert.Single(TestData.Run(new TotalsRule(), invoice));

        Assert.Equal("CALC-02", finding.RuleCode);
        Assert.Equal(Fields.TotalIncludingTax, finding.Field);
        Assert.Equal("5,280.00", finding.ExpectedValue);
    }

    [Fact]
    public void Totals_that_do_not_match_the_lines_are_flagged()
    {
        var invoice = TestData.CleanInvoice();
        invoice.TotalExcludingTax = 4000m;
        invoice.TotalIncludingTax = 4480m;

        var finding = Assert.Single(TestData.Run(new TotalsRule(), invoice));

        Assert.Equal(Fields.TotalExcludingTax, finding.Field);
    }

    // ---------------------------------------------------------------- Timing

    [Theory]
    [InlineData(72, false)]
    [InlineData(73, true)]
    public void Submission_is_late_after_72_hours(int hours, bool late)
    {
        var invoice = TestData.CleanInvoice();
        invoice.SubmittedAtUtc = invoice.IssuedAtUtc!.Value.AddHours(hours);

        Assert.Equal(late, Codes(TestData.Run(new SubmissionTimingRule(), invoice)).Contains("TIME-01"));
    }

    [Fact]
    public void An_invoice_dated_after_its_submission_is_flagged()
    {
        var invoice = TestData.CleanInvoice();
        invoice.IssuedAtUtc = invoice.SubmittedAtUtc!.Value.AddHours(8);

        Assert.Equal("TIME-02", Assert.Single(TestData.Run(new SubmissionTimingRule(), invoice)).RuleCode);
    }

    [Theory]
    // October receipts are due by 7 November, Malaysia time (UTC+8).
    [InlineData("2026-11-07T15:59:00Z", false)]   // 7 November, 23:59 in Malaysia
    [InlineData("2026-11-07T16:00:00Z", true)]    // 8 November, 00:00 in Malaysia
    public void A_consolidated_invoice_is_due_seven_days_after_month_end(string submittedUtc, bool late)
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].Classification = "004";
        invoice.IssuedAtUtc = new DateTime(2026, 10, 31, 10, 0, 0, DateTimeKind.Utc);
        invoice.SubmittedAtUtc = DateTime.Parse(submittedUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        var codes = Codes(TestData.Run(new SubmissionTimingRule(), invoice));

        Assert.Equal(late, codes.Contains("TIME-03"));
        Assert.DoesNotContain("TIME-01", codes);
    }

    [Fact]
    public void A_consolidated_line_above_ten_thousand_ringgit_is_a_warning()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].Classification = "004";
        invoice.Lines[0].Subtotal = 12500m;
        invoice.Lines[0].TaxAmount = 0m;

        var finding = Assert.Single(TestData.Run(new ConsolidatedThresholdRule(), invoice));

        Assert.Equal("CONS-01", finding.RuleCode);
        Assert.Equal(Severity.Warning, finding.Severity);
    }

    [Fact]
    public void The_ten_thousand_ringgit_rule_does_not_apply_before_2026()
    {
        var invoice = TestData.CleanInvoice();
        invoice.Lines[0].Classification = "004";
        invoice.Lines[0].Subtotal = 12500m;
        invoice.IssuedAtUtc = new DateTime(2025, 12, 31, 10, 0, 0, DateTimeKind.Utc);

        Assert.Empty(TestData.Run(new ConsolidatedThresholdRule(), invoice));
    }

    // ---------------------------------------------------------------- Across the batch

    [Fact]
    public void The_second_copy_of_an_invoice_is_flagged_as_a_duplicate()
    {
        var batch = TestData.BatchOf(TestData.CleanInvoice("INV-7", 1), TestData.CleanInvoice("INV-8", 2), TestData.CleanInvoice("INV-7", 3));

        var finding = Assert.Single(TestData.RunAll(batch));

        Assert.Equal("DUP-01", finding.RuleCode);
        Assert.Same(batch.Invoices[2], finding.Invoice);
        Assert.Equal(Severity.Error, batch.Invoices[2].WorstSeverity);
        Assert.Null(batch.Invoices[0].WorstSeverity);
    }

    [Fact]
    public void A_cancelled_copy_is_not_a_duplicate()
    {
        var copy = TestData.CleanInvoice("INV-7", 2);
        copy.Status = InvoiceStatus.Cancelled;
        var batch = TestData.BatchOf(TestData.CleanInvoice("INV-7", 1), copy);

        Assert.Empty(TestData.RunAll(batch));
    }

    [Fact]
    public void More_than_five_percent_cancelled_raises_one_batch_finding()
    {
        var invoices = Enumerable.Range(1, 20).Select(n => TestData.CleanInvoice("INV-" + n, n)).ToArray();
        invoices[0].Status = InvoiceStatus.Cancelled;
        invoices[1].Status = InvoiceStatus.Cancelled;     // 2 of 20 is 10%
        var batch = TestData.BatchOf(invoices);

        var finding = Assert.Single(TestData.RunAll(batch));

        Assert.Equal("PATTERN-01", finding.RuleCode);
        Assert.Null(finding.Invoice);
        Assert.Equal(2, batch.CancelledCount);
    }

    [Fact]
    public void The_same_wrong_code_on_ten_invoices_is_reported_as_one_pattern()
    {
        var invoices = Enumerable.Range(1, 12).Select(n => TestData.CleanInvoice("INV-" + n, n)).ToArray();
        foreach (var invoice in invoices.Take(10))
        {
            invoice.Lines[0].Classification = "45A";
        }
        var batch = TestData.BatchOf(invoices);

        var findings = TestData.RunAll(batch);

        Assert.Equal(10, findings.Count(f => f.RuleCode == "CODE-03"));
        var pattern = Assert.Single(findings, f => f.RuleCode == "PATTERN-02");
        Assert.Contains("45A", pattern.Message);
        Assert.Contains("10 invoices", pattern.Message);
        Assert.Equal(10, batch.ErrorInvoiceCount);
    }

    [Fact]
    public void Nine_repeats_are_below_the_pattern_threshold()
    {
        var invoices = Enumerable.Range(1, 9).Select(n => TestData.CleanInvoice("INV-" + n, n)).ToArray();
        foreach (var invoice in invoices)
        {
            invoice.Lines[0].Classification = "45A";
        }

        Assert.DoesNotContain(TestData.RunAll(TestData.BatchOf(invoices)), f => f.RuleCode == "PATTERN-02");
    }

    [Fact]
    public void Every_rule_code_used_by_a_rule_is_described_in_the_catalogue()
    {
        Assert.Equal(RuleCatalog.All.Count, RuleCatalog.All.Select(r => r.Code).Distinct().Count());
        Assert.All(RuleCatalog.All, rule =>
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Why));
            Assert.False(string.IsNullOrWhiteSpace(rule.HowToFix));
            Assert.False(string.IsNullOrWhiteSpace(rule.Source));
        });
    }
}

using Semak.Core;

namespace Semak.Tests;

public class CsvInvoiceParserTests
{
    private const string Header =
        "InvoiceNumber,TypeCode,IssuedAtUtc,SubmittedAtUtc,Status,SupplierTin,SupplierName,BuyerTin,BuyerName,Currency,TotalExcludingTax,TotalTax,TotalIncludingTax,LineNumber,Classification,Description,Subtotal,TaxType,TaxRate,TaxAmount";

    private static string Row(string number, int line, string description = "Chair") =>
        $"{number},01,2026-11-14T03:20:00Z,2026-11-14T08:00:00Z,Valid,C25845632020,Supplier,C30011223340,Buyer,MYR,100.00,10.00,110.00,{line},022,{description},100.00,01,10,10.00";

    [Fact]
    public void Rows_with_the_same_number_become_one_invoice_with_two_lines()
    {
        var invoices = CsvInvoiceParser.Parse(string.Join("\n", Header, Row("A-1", 1), Row("A-1", 2), Row("A-2", 1)));

        Assert.Equal(2, invoices.Count);
        Assert.Equal(2, invoices[0].Lines.Count);
        Assert.Equal("A-2", invoices[1].InvoiceNumber);
        Assert.Equal(2, invoices[1].Sequence);
        Assert.Equal(4, invoices[1].SourceRow);
    }

    [Fact]
    public void A_repeated_number_whose_line_number_restarts_is_a_separate_invoice()
    {
        var invoices = CsvInvoiceParser.Parse(string.Join("\n", Header, Row("A-1", 1), Row("A-1", 1)));

        Assert.Equal(2, invoices.Count);
    }

    [Fact]
    public void Dates_are_read_as_utc_and_amounts_as_decimals()
    {
        var invoice = CsvInvoiceParser.Parse(Header + "\n" + Row("A-1", 1)).Single();

        Assert.Equal(new DateTime(2026, 11, 14, 3, 20, 0, DateTimeKind.Utc), invoice.IssuedAtUtc);
        Assert.Equal(DateTimeKind.Utc, invoice.IssuedAtUtc!.Value.Kind);
        Assert.Equal(110.00m, invoice.TotalIncludingTax);
        Assert.Equal(InvoiceStatus.Valid, invoice.Status);
        Assert.Equal(10m, invoice.Lines[0].TaxRate);
    }

    [Fact]
    public void Quoted_cells_keep_their_commas_and_quotes()
    {
        var invoice = CsvInvoiceParser.Parse(Header + "\r\n" + Row("A-1", 1, "\"Table, 8 seater, \"\"teak\"\"\"") + "\r\n").Single();

        Assert.Equal("Table, 8 seater, \"teak\"", invoice.Lines[0].Description);
    }

    [Fact]
    public void An_unreadable_amount_becomes_empty_instead_of_failing_the_file()
    {
        var text = Header + "\n" + Row("A-1", 1).Replace(",10.00", ",ten ringgit");
        var invoice = CsvInvoiceParser.Parse(text).Single();

        Assert.Null(invoice.TotalTax);
        Assert.Null(invoice.Lines[0].TaxAmount);
    }

    [Fact]
    public void A_missing_column_is_refused_with_code_FILE_01_and_names_the_column()
    {
        var text = Header.Replace(",TaxAmount", "") + "\nA-1";

        var error = Assert.Throws<InvoiceFileException>(() => CsvInvoiceParser.Parse(text));

        Assert.Equal("FILE-01", error.Code);
        Assert.Contains("TaxAmount", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void An_empty_file_is_refused_with_code_FILE_03(string text)
    {
        var error = Assert.Throws<InvoiceFileException>(() => CsvInvoiceParser.Parse(text));

        Assert.Equal("FILE-03", error.Code);
    }

    [Fact]
    public void A_header_with_no_rows_is_refused_with_code_FILE_03()
    {
        var error = Assert.Throws<InvoiceFileException>(() => CsvInvoiceParser.Parse(Header + "\n"));

        Assert.Equal("FILE-03", error.Code);
    }

    [Fact]
    public void Over_long_values_are_cut_to_the_column_size()
    {
        var invoice = CsvInvoiceParser.Parse(Header + "\n" + Row(new string('9', 80), 1)).Single();

        Assert.Equal(50, invoice.InvoiceNumber.Length);
    }

    [Fact]
    public void A_byte_order_mark_at_the_start_is_ignored()
    {
        var invoice = CsvInvoiceParser.Parse("\uFEFF" + Header + "\n" + Row("A-1", 1)).Single();

        Assert.Equal("A-1", invoice.InvoiceNumber);
    }
}

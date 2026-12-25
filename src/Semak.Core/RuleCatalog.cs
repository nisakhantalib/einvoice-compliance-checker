namespace Semak.Core;

/// <summary>What a rule is, in words a reviewer can act on. The screens and the API read from here.</summary>
public sealed record RuleDefinition(
    string Code,
    string Title,
    Severity Severity,
    string Category,
    string Why,
    string HowToFix,
    string Source,
    string? SourceUrl);

public static class RuleCatalog
{
    public const string CategoryFormat = "Fields and codes";
    public const string CategoryArithmetic = "Arithmetic and tax";
    public const string CategoryTiming = "Timing";
    public const string CategoryBatch = "Across the batch";

    private const string SdkInvoice = "https://sdk.myinvois.hasil.gov.my/documents/invoice-v1-0/";
    private const string SdkFaq = "https://sdk.myinvois.hasil.gov.my/faq";
    private const string SdkRelease = "https://sdk.myinvois.hasil.gov.my/sdk-1-0-release";
    private const string SdkValidation = "https://sdk.myinvois.hasil.gov.my/document-validation-rules/";
    private const string Guideline = "https://www.hasil.gov.my/wp-content/uploads/IRBM-e-Invoice-Guideline.pdf";

    public static readonly IReadOnlyList<RuleDefinition> All = new List<RuleDefinition>
    {
        new("FIELD-01", "A required field is empty or unreadable", Severity.Error, CategoryFormat,
            "LHDN lists this field as mandatory. A document without it is rejected, or was keyed in by hand and may hold other mistakes.",
            "Fill in the field in the source system and export the file again.",
            "LHDN MyInvois SDK, Invoice v1.0, mandatory fields.", SdkInvoice),

        new("CODE-01", "e-Invoice type code is not in the LHDN table", Severity.Error, CategoryFormat,
            "Only eight type codes exist: 01 to 04 for normal documents and 11 to 14 for self-billed ones.",
            "Correct the document type mapping in the source system.",
            "LHDN MyInvois SDK, e-Invoice types code table.", "https://sdk.myinvois.hasil.gov.my/codes/e-invoice-types/"),

        new("CODE-02", "Tax type code is not in the LHDN table", Severity.Error, CategoryFormat,
            "Only seven tax type codes exist: 01 to 06, and E for an exemption.",
            "Correct the tax code mapping in the source system.",
            "LHDN MyInvois SDK, tax types code table.", "https://sdk.myinvois.hasil.gov.my/codes/tax-types/"),

        new("CODE-03", "Classification code is not in the LHDN table", Severity.Error, CategoryFormat,
            "Classification codes are three digits from 001 to 045. Anything else does not describe a real category.",
            "Map the product or service to a code from the LHDN classification table.",
            "LHDN MyInvois SDK, classification code table.", "https://sdk.myinvois.hasil.gov.my/codes/classification-codes/"),

        new("CODE-04", "Supplier state code is not in the LHDN table", Severity.Error, CategoryFormat,
            "State codes run from 01 (Johor) to 16 (Putrajaya), with 17 for not applicable.",
            "Use the two-digit state code, not the state name.",
            "LHDN MyInvois SDK, state code table.", "https://sdk.myinvois.hasil.gov.my/codes/state-codes/"),

        new("CODE-05", "Supplier business activity code is not five digits", Severity.Error, CategoryFormat,
            "The Malaysia Standard Industrial Classification code is mandatory for the supplier and is always five digits.",
            "Enter the supplier's five-digit code as registered with LHDN.",
            "LHDN MyInvois SDK, Invoice v1.0, supplier fields.", SdkInvoice),

        new("TIN-01", "Tax identification number has the wrong format", Severity.Error, CategoryFormat,
            "An individual's number starts with IG. A company's number starts with a letter prefix such as C and ends with 0. No number is longer than 14 characters.",
            "Check the number against the taxpayer's own records, then correct the customer or supplier master data.",
            "LHDN MyInvois SDK, frequently asked questions on tax identification number formats.", SdkFaq),

        new("CURR-01", "Foreign-currency invoice has no exchange rate", Severity.Error, CategoryFormat,
            "When the invoice currency is not ringgit, the exchange rate is required and MyInvois rejects the document without it.",
            "Add the exchange rate used for the invoice.",
            "LHDN MyInvois SDK release notes, currency exchange rate requirement.", SdkRelease),

        new("CURR-02", "Exchange rate is far from Bank Negara's published rate", Severity.Warning, CategoryArithmetic,
            "The rate on the invoice differs from Bank Negara Malaysia's middle rate for that day by more than the set tolerance. The ringgit value reported to LHDN may be wrong.",
            "Confirm which rate source the business uses. If the rate was typed by hand, correct it.",
            "Bank Negara Malaysia Open API, exchange rates. The tolerance is a setting of this tool, not a rule of LHDN.", "https://api.bnm.gov.my"),

        new("CALC-01", "Tax amount does not match rate × subtotal", Severity.Error, CategoryArithmetic,
            "MyInvois checks that the fields are present. It does not check the arithmetic, so a validated e-Invoice can still carry the wrong tax.",
            "Find which figure is correct in the source system. Fix the tax code set-up, then issue a credit or debit note for the difference.",
            "LHDN MyInvois SDK, Invoice v1.0, line item fields for tax rate and tax amount.", SdkInvoice),

        new("CALC-02", "Invoice totals do not add up", Severity.Error, CategoryArithmetic,
            "The totals at the top of the invoice should equal the sum of its lines, and total including tax should equal total excluding tax plus tax.",
            "Recalculate the totals from the lines. Check for a line that was dropped during export.",
            "LHDN MyInvois SDK, Invoice v1.0, mandatory total fields.", SdkInvoice),

        new("CALC-03", "Tax is charged on a line marked not taxable", Severity.Error, CategoryArithmetic,
            "A line with tax type 06 (not applicable) or E (exemption) should carry no tax amount.",
            "Either the tax type or the tax amount is wrong. Correct the one that does not match the sale.",
            "LHDN MyInvois SDK, tax types code table.", "https://sdk.myinvois.hasil.gov.my/codes/tax-types/"),

        new("CALC-04", "Tax rate is unusual for this tax type", Severity.Warning, CategoryArithmetic,
            "The rate is not one of the rates set for this tax type in this tool. It may be right for a special case, or it may be a typing mistake.",
            "Confirm the rate against current Royal Malaysian Customs Department guidance for the product or service.",
            "Rates are a setting of this tool (Rules: AllowedRates) and must be kept current by the team.", null),

        new("EXEMPT-01", "Exemption claimed without a reason", Severity.Error, CategoryFormat,
            "When a tax exemption applies, the exemption details are mandatory.",
            "Add the exemption reference, such as the certificate or order number.",
            "LHDN MyInvois SDK, Invoice v1.0, tax exemption details.", SdkInvoice),

        new("REF-01", "Credit, debit or refund note has no original invoice", Severity.Error, CategoryFormat,
            "An adjustment note must point to the e-Invoice it adjusts. MyInvois checks that the original was valid.",
            "Add the reference of the original e-Invoice.",
            "LHDN MyInvois SDK, document validation rules, referenced documents.", SdkValidation),

        new("TIME-01", "Submitted more than 72 hours after the invoice date", Severity.Error, CategoryTiming,
            "The issue date and time must fall within 72 hours before submission. Older documents are rejected, and repeated lateness shows a process problem.",
            "Submit closer to the time of sale. For this invoice, correct the issue date only if the date in the file is wrong.",
            "LHDN MyInvois SDK, frequently asked questions on the issue date.", SdkFaq),

        new("TIME-02", "Invoice date is later than the submission time", Severity.Error, CategoryTiming,
            "A document cannot be issued after it was submitted. This usually means a time zone mistake: the SDK expects times in UTC.",
            "Check that the source system converts Malaysia time (UTC+8) to UTC before export.",
            "LHDN MyInvois SDK, Invoice v1.0, e-Invoice date and time.", SdkInvoice),

        new("TIME-03", "Consolidated e-Invoice submitted after the monthly deadline", Severity.Error, CategoryTiming,
            "A consolidated e-Invoice covers a month of receipts and is due within seven calendar days after that month ends.",
            "Schedule the monthly consolidation run in the first week of the following month.",
            "IRBM e-Invoice Guideline, consolidated e-Invoice.", Guideline),

        new("CONS-01", "Large line inside a consolidated e-Invoice", Severity.Warning, CategoryTiming,
            "Since 1 January 2026 a single transaction above RM10,000 needs its own e-Invoice and may not be consolidated. This line is above that amount.",
            "Check whether the line is one transaction. If it is, issue an individual e-Invoice for it.",
            "HASiL announcement on individual e-Invoices for transactions above RM10,000 from 1 January 2026.", "https://www.hasil.gov.my/en/e-invoice/"),

        new("DUP-01", "Same invoice number appears more than once", Severity.Error, CategoryBatch,
            "MyInvois only looks for duplicates submitted close together. The same invoice sent again later is accepted, and the sale is reported twice.",
            "Keep one copy. Cancel the other within 72 hours of validation, or issue a credit note after that.",
            "LHDN MyInvois SDK, frequently asked questions on duplicate detection.", SdkFaq),

        new("PATTERN-01", "High share of cancelled e-Invoices", Severity.Warning, CategoryBatch,
            "A high cancellation ratio is a pattern a tax authority can see across records, even when each document passed validation.",
            "Find out why invoices are being cancelled. Fix the cause in the billing process.",
            "PwC Malaysia, 'A validated e-Invoice isn't always compliant', 9 December 2026. The threshold is a setting of this tool.",
            "https://www.pwc.com/my/en/perspective/tax/261209-validated-einvoice-isnt-always-compliant.html"),

        new("PATTERN-02", "Same wrong value repeated on many invoices", Severity.Info, CategoryBatch,
            "When one wrong value repeats, the cause is usually a single set-up mistake in the source system, not many separate mistakes.",
            "Fix the mapping once at the source, then correct the affected invoices together.",
            "PwC Malaysia, 'A validated e-Invoice isn't always compliant', 9 December 2026.",
            "https://www.pwc.com/my/en/perspective/tax/261209-validated-einvoice-isnt-always-compliant.html")
    };

    private static readonly Dictionary<string, RuleDefinition> ByCode = All.ToDictionary(r => r.Code, StringComparer.OrdinalIgnoreCase);

    public static RuleDefinition Get(string code) =>
        ByCode.TryGetValue(code, out var rule)
            ? rule
            : new RuleDefinition(code, code, Severity.Info, CategoryFormat, "", "", "", null);

    public static bool Exists(string code) => ByCode.ContainsKey(code);
}

using System.Text.RegularExpressions;

namespace Semak.Core;

/// <summary>
/// Code tables published in the LHDN MyInvois Software Development Kit
/// (https://sdk.myinvois.hasil.gov.my/codes/). When LHDN changes a table, change it here
/// and add a test. Nothing else in the code holds these values.
/// </summary>
public static class CodeTables
{
    public static readonly IReadOnlyDictionary<string, string> InvoiceTypes = new Dictionary<string, string>
    {
        ["01"] = "Invoice",
        ["02"] = "Credit Note",
        ["03"] = "Debit Note",
        ["04"] = "Refund Note",
        ["11"] = "Self-billed Invoice",
        ["12"] = "Self-billed Credit Note",
        ["13"] = "Self-billed Debit Note",
        ["14"] = "Self-billed Refund Note"
    };

    /// <summary>Credit, debit and refund notes. These must point back to the invoice they adjust.</summary>
    public static readonly IReadOnlySet<string> AdjustmentTypes = new HashSet<string> { "02", "03", "04", "12", "13", "14" };

    public static readonly IReadOnlyDictionary<string, string> TaxTypes = new Dictionary<string, string>
    {
        ["01"] = "Sales tax",
        ["02"] = "Service tax",
        ["03"] = "Tourism tax",
        ["04"] = "High-value goods tax",
        ["05"] = "Sales tax on low-value goods",
        ["06"] = "Not applicable",
        ["E"] = "Tax exemption"
    };

    public const string TaxNotApplicable = "06";
    public const string TaxExempt = "E";

    public static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["01"] = "Johor",
        ["02"] = "Kedah",
        ["03"] = "Kelantan",
        ["04"] = "Melaka",
        ["05"] = "Negeri Sembilan",
        ["06"] = "Pahang",
        ["07"] = "Pulau Pinang",
        ["08"] = "Perak",
        ["09"] = "Perlis",
        ["10"] = "Selangor",
        ["11"] = "Terengganu",
        ["12"] = "Sabah",
        ["13"] = "Sarawak",
        ["14"] = "Wilayah Persekutuan Kuala Lumpur",
        ["15"] = "Wilayah Persekutuan Labuan",
        ["16"] = "Wilayah Persekutuan Putrajaya",
        ["17"] = "Not Applicable"
    };

    /// <summary>The SDK lists 45 classification codes, numbered 001 to 045.</summary>
    public const int ClassificationMin = 1;
    public const int ClassificationMax = 45;

    public static bool IsValidClassification(string? code)
    {
        if (string.IsNullOrEmpty(code) || code.Length != 3) return false;
        foreach (var c in code)
        {
            if (c < '0' || c > '9') return false;
        }
        var n = int.Parse(code);
        return n >= ClassificationMin && n <= ClassificationMax;
    }

    // TIN formats from the MyInvois SDK frequently asked questions:
    // individuals use the prefix "IG" (14 characters at most, prefix included);
    // non-individuals use one of the prefixes below and always end with "0".
    private static readonly Regex IndividualTin = new(@"^IG\d{1,12}$", RegexOptions.Compiled);
    private static readonly Regex NonIndividualTin = new(@"^(CS|C|D|FA|F|PT|TA|TC|TN|TR|TP|J|LE)\d{1,12}0$", RegexOptions.Compiled);
    // General TINs such as EI00000000010, which the SDK samples use for consolidated e-Invoices.
    private static readonly Regex GeneralTin = new(@"^EI\d{11}$", RegexOptions.Compiled);

    public const int TinMaxLength = 14;

    public static bool IsValidTin(string? tin)
    {
        if (string.IsNullOrWhiteSpace(tin)) return false;
        if (tin.Length > TinMaxLength) return false;
        return IndividualTin.IsMatch(tin) || NonIndividualTin.IsMatch(tin) || GeneralTin.IsMatch(tin);
    }

    public static bool IsMsic(string? code)
    {
        if (code is null || code.Length != 5) return false;
        foreach (var c in code)
        {
            if (c < '0' || c > '9') return false;
        }
        return true;
    }

    public static string DescribeInvoiceType(string code) =>
        InvoiceTypes.TryGetValue(code, out var name) ? $"{code} {name}" : code;

    public static string DescribeTaxType(string code) =>
        TaxTypes.TryGetValue(code, out var name) ? $"{code} {name}" : code;
}

# Semak: e-Invoice compliance checker

Semak ("check" in Malay) reads an export of Malaysian e-Invoices and reports the ones that need attention, with the reason and the fix for each.

A validated e-Invoice is not always a correct one. MyInvois checks that a document has the right structure. It does not check that the tax arithmetic is right, that the document was sent on time, or that the same wrong code is repeated across hundreds of invoices. Semak checks those things.

**Live demo:** https://semak-einvoice-checker.onrender.com (free hosting: the first visit can take about a minute to wake, and the demo data resets on restart)

> Personal project. All data in `sample-data` is invented. Not affiliated with LHDN or any firm. It does not connect to MyInvois.

## What it does

1. You upload a CSV file (one row per invoice line).
2. Semak keeps the original file unchanged, then runs 22 rules over it.
3. Every problem becomes an **exception** with the value found, the value expected, why it matters, how to fix it, and the source the rule rests on.
4. A reviewer moves each exception through Open, In review, Resolved or Dismissed. A note is required to close one, and every change is kept in a history.

The sample file holds 500 invoices with planted mistakes. Semak finds 94 invoices that must be fixed and 10 that need a check, including one mapping mistake (`45A`) repeated on 38 invoices. When the Bank Negara check can reach the internet it finds one more to check: an invoice whose exchange rate was typed upside down (0.2381 where the published rate was 4.075).

## Technology

| Layer | Technology | Where |
|---|---|---|
| Web pages and REST API | C#, ASP.NET Core MVC on .NET 10 | `src/Semak.Web` |
| Business rules | C# class library with no web or database code | `src/Semak.Core` |
| Data access | Entity Framework Core, MongoDB driver, HTTP client | `src/Semak.Data` |
| Relational database | SQL Server (SQLite for quick start and tests) | batches, invoices, exceptions, history |
| Document database | MongoDB (files on disk for quick start and tests) | the uploaded file as received, audit trail |
| External API | Bank Negara Malaysia Open API | exchange-rate check for foreign-currency invoices |
| Tests | xUnit, in-memory test server | `tests/Semak.Tests` |
| Pipeline | GitHub Actions | `.github/workflows/ci.yml` |

### How the layers fit

```
Browser / API client
        |
Semak.Web      controllers, views, API, error handling, health checks
        |
Semak.Core     models, rules, BatchService, ExceptionService   (interfaces only, no database code)
        |
Semak.Data     SQL Server or SQLite  |  MongoDB or files  |  Bank Negara API
```

`Semak.Core` defines interfaces such as `IBatchRepository` and `IDocumentStore`. `Semak.Data` implements them. This is why the rules can be tested without a database, and why the storage can be swapped by a setting.

Each rule is one small class that implements `IInvoiceRule` or `IBatchRule` (`src/Semak.Core/Rules.cs`). Adding a rule means adding one class, one entry in `RuleCatalog.cs`, and one test.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). On Windows: `winget install Microsoft.DotNet.SDK.10`

**Quick start (no other installs).** Uses SQLite and files on disk.

```
dotnet run --project src/Semak.Web --launch-profile quickstart
```

Open http://localhost:5080, go to **Batches**, download the sample file, and upload it. On Windows you can double-click `run_quickstart.cmd` instead.

**Full set-up (SQL Server and MongoDB).** Needs Docker.

```
docker compose up -d
dotnet run --project src/Semak.Web --launch-profile full
```

On Windows you can double-click `run_full.cmd` instead. The tables are created on first start.

**Tests.**

```
dotnet test Semak.slnx
```

On Windows, `build_and_test.cmd` builds, runs every test, and writes the result to `build_log.txt`.

## The rules

| Group | Codes | Examples |
|---|---|---|
| Fields and codes | FIELD-01, CODE-01 to CODE-05, TIN-01, CURR-01, EXEMPT-01, REF-01 | classification not in 001 to 045; company tax number not ending in 0 |
| Arithmetic and tax | CALC-01 to CALC-04, CURR-02 | RM 4,800.00 at 10% should be RM 480.00, file says RM 288.00 |
| Timing | TIME-01 to TIME-03, CONS-01 | submitted more than 72 hours after the invoice date |
| Across the batch | DUP-01, PATTERN-01, PATTERN-02 | same wrong value on 10 or more invoices |

The **Rules** page in the app lists every rule with its source. Code tables and formats come from the [LHDN MyInvois SDK](https://sdk.myinvois.hasil.gov.my/). Three thresholds are settings of this tool and not LHDN rules: usual tax rates (CALC-04), the exchange-rate tolerance (CURR-02) and the cancellation alert level (PATTERN-01). They are in `appsettings.json` under `Rules`.

## REST API

| Method and path | What it does |
|---|---|
| `GET /api/v1/rules` | Every rule with its reason and source |
| `POST /api/v1/batches` | Check a CSV file (multipart form field `file`) |
| `GET /api/v1/batches`, `GET /api/v1/batches/{id}` | Batches and their counts |
| `GET /api/v1/exceptions?batchId=&status=&severity=&rule=` | Search exceptions |
| `PATCH /api/v1/exceptions/{id}` | Change status: `{ "status": "Resolved", "note": "..." }` |
| `GET /health` | Whether the database and document store answer |
| `GET /openapi/v1.json` | Machine-readable description of the API |

Example:

```
curl -F "file=@sample-data/sample_invoices.csv" http://localhost:5080/api/v1/batches
```

## Built for support

- Every request gets a reference code. It is in the `X-Correlation-Id` response header, on the error page, and on every log line of that request.
- Refused files carry a code (`FILE-01`, `FILE-02`, `FILE-03`) that the **Help** page explains.
- The **Help** page is a small knowledge base sorted by support level. See also `docs/support-guide.md`.
- If Bank Negara's API cannot be reached, the exchange-rate check is skipped and the upload still succeeds.
- If the audit write fails, the upload still succeeds and the failure is logged.

## Known limits

- **No sign-in yet.** Everyone who can reach the site can use it, and changes are recorded under the name "reviewer". The next step is Microsoft Entra ID sign-in with a reviewer role.
- **Tables are created with `EnsureCreated`.** Before real use, switch to Entity Framework Core migrations so the schema can change without losing data.
- **It reads CSV only**, in the column layout of the sample file. It does not read the XML or JSON that MyInvois itself accepts.
- **Rules reflect the sources as read in December 2026.** LHDN updates its guidelines; the code tables are in one file (`CodeTables.cs`) so they can be kept current.

## Folder guide

```
src/Semak.Core      Models.cs, CodeTables.cs, CsvInvoiceParser.cs, Rules.cs, RuleCatalog.cs, Services.cs
src/Semak.Data      SemakDbContext.cs, Repositories.cs, DocumentStores.cs, ExchangeRates.cs
src/Semak.Web       Program.cs, Controllers/, Views/, wwwroot/
tests/Semak.Tests   rule tests, file-reading tests, service tests, end-to-end web tests
sample-data         500 invented invoices and the expected results
tools               make_sample.py, which builds the sample file
docs                support-guide.md
```

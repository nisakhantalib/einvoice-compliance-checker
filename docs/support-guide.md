# Support guide

How to handle a report from a user of Semak. The same articles are on the **Help** page of the app.

## Levels

| Level | Who | Can do |
|---|---|---|
| 1 | Anyone using the tool | Fix the file and upload again |
| 2 | Support with access to logs and services | Read logs, check `/health`, restart services |
| 3 | Developer | Change code, code tables and rules |

## First questions to ask

1. What were you doing? (uploading a file, opening an exception, saving an update)
2. What did the screen say? Ask for the **code** (for example `FILE-01`) or the **reference code** on the error page.
3. Does it happen every time, or only with one file?

## File codes (Level 1)

| Code | Meaning | Fix |
|---|---|---|
| FILE-01 | Columns are missing, or the file is not `.csv` | Compare the first row with the sample file. Export again with the missing columns. |
| FILE-02 | Over 5 MB or over 20,000 rows | Split the export by date range and upload each part. |
| FILE-03 | No file chosen, or no rows under the header | Check the file was saved as CSV, not as an Excel workbook. |

## Reference code on an error page (Level 2)

1. Take the reference code from the user, for example `7F3A91C2B0DE`.
2. Search the application logs for it. Every log line of that request has `CorrelationId` set to the code.
3. Open `/health`.
   - `database: Unhealthy`: the SQL Server is down or the connection string is wrong.
   - `document-store: Unhealthy`: MongoDB is down or the connection string is wrong.
4. For a local set-up: `docker compose ps`, then `docker compose up -d` if a service stopped.
5. If both are healthy, send the log lines and the reference code to Level 3.

## No exchange-rate findings (Level 2)

Rule CURR-02 needs Bank Negara's rate for the invoice date.

- No rate is published on weekends and public holidays. No finding is expected for those dates.
- A log line `Exchange rate lookup failed` or `Bank Negara API answered ...` means the service could not be reached. The upload still succeeds without the check.
- Check `ExchangeRates:Enabled` is `true`.

## A rule is wrong after LHDN changes a table (Level 3)

1. Compare `src/Semak.Core/CodeTables.cs` with the table on https://sdk.myinvois.hasil.gov.my/codes/.
2. Change the table in that file only.
3. Add or change a test in `tests/Semak.Tests/RuleTests.cs`.
4. Run `dotnet test Semak.slnx`. The pipeline blocks a merge when a test fails.
5. Old batches keep their old findings. Upload a file again to re-check it.

## Settings a team may change

All under `Rules` in `appsettings.json`, or as environment variables such as `Rules__LateSubmissionHours`.

| Setting | Default | Meaning |
|---|---|---|
| `LateSubmissionHours` | 72 | Hours allowed between invoice date and submission |
| `ConsolidatedDeadlineDays` | 7 | Days after month end for a consolidated e-Invoice |
| `IndividualInvoiceThreshold` | 10000 | Ringgit above which one transaction may not be consolidated |
| `CancellationRatioThreshold` | 0.05 | Share of cancelled invoices that raises PATTERN-01 |
| `RepeatThreshold` | 10 | Invoices with the same wrong value that raise PATTERN-02 |
| `ExchangeRateTolerancePercent` | 5 | Allowed difference from Bank Negara's middle rate |

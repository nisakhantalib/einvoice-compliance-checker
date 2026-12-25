using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Semak.Tests;

/// <summary>Starts the real application in memory, on a throwaway SQLite database and a throwaway folder.</summary>
public sealed class SemakApp : WebApplicationFactory<Program>
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "semak-tests-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_folder);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:ConnectionString"] = "Data Source=" + Path.Combine(_folder, "semak.db"),
                ["Database:EnsureCreated"] = "true",
                ["DocumentStore:Provider"] = "File",
                ["DocumentStore:FilePath"] = Path.Combine(_folder, "documents"),
                ["ExchangeRates:Enabled"] = "false"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked temp file is not a test failure.
        }
    }
}

public class WebTests : IClassFixture<SemakApp>
{
    private readonly SemakApp _app;

    public WebTests(SemakApp app)
    {
        _app = app;
    }

    private static MultipartFormDataContent SampleUpload()
    {
        var file = new ByteArrayContent(File.ReadAllBytes(TestData.SamplePath("sample_invoices.csv")));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { file, "file", "sample_invoices.csv" } };
    }

    [Fact]
    public async Task A_file_goes_from_upload_to_a_resolved_exception()
    {
        var client = _app.CreateClient();

        // 1. Both stores answer.
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("Healthy", await health.Content.ReadAsStringAsync());

        // 2. Upload the sample through the API.
        var created = await client.PostAsync("/api/v1/batches", SampleUpload());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var batch = await created.Content.ReadFromJsonAsync<JsonElement>();
        var batchId = batch.GetProperty("id").GetInt32();
        Assert.Equal(500, batch.GetProperty("invoices").GetInt32());
        Assert.Equal(94, batch.GetProperty("invoicesToFix").GetInt32());
        Assert.Equal(10, batch.GetProperty("invoicesToCheck").GetInt32());

        // 3. The seven wrong tax amounts can be listed by rule.
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/exceptions?batchId={batchId}&rule=CALC-01");
        Assert.Equal(7, list.GetProperty("total").GetInt32());
        var first = list.GetProperty("items")[0];
        var exceptionId = first.GetProperty("id").GetInt32();
        Assert.Equal("Open", first.GetProperty("status").GetString());
        Assert.Equal("Error", first.GetProperty("severity").GetString());

        // 4. Resolving without a note is refused.
        var refused = await client.PatchAsJsonAsync($"/api/v1/exceptions/{exceptionId}", new { status = "Resolved" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        // 5. Resolving with a note works and is remembered.
        var resolved = await client.PatchAsJsonAsync($"/api/v1/exceptions/{exceptionId}", new { status = "Resolved", note = "Credit note CN-14 issued." });
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        var again = await client.GetFromJsonAsync<JsonElement>($"/api/v1/exceptions/{exceptionId}");
        Assert.Equal("Resolved", again.GetProperty("status").GetString());

        // 6. The pages draw from the same data.
        var overview = await client.GetStringAsync("/");
        Assert.Contains("of 500", overview);
        Assert.Contains("Most repeated problems", overview);

        var batchPage = await client.GetStringAsync($"/Batches/Details/{batchId}");
        Assert.Contains("sample_invoices.csv", batchPage);
        Assert.Contains("45A", batchPage);

        var exceptionPage = await client.GetStringAsync($"/Exceptions/Details/{exceptionId}");
        Assert.Contains("Credit note CN-14 issued.", exceptionPage);
        Assert.Contains("480.00", exceptionPage);

        Assert.Contains("CALC-01", await client.GetStringAsync($"/Exceptions?batchId={batchId}&severity=Error"));

        // 7. The original file comes back byte for byte.
        var original = await client.GetByteArrayAsync($"/Batches/Original/{batchId}");
        Assert.Equal(File.ReadAllBytes(TestData.SamplePath("sample_invoices.csv")), original);
    }

    [Theory]
    [InlineData("/Batches")]
    [InlineData("/Rules")]
    [InlineData("/Help")]
    [InlineData("/Exceptions")]
    public async Task Every_menu_page_opens(string path)
    {
        var response = await _app.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Semak", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_rules_api_lists_every_rule_with_its_source()
    {
        var rules = await _app.CreateClient().GetFromJsonAsync<JsonElement>("/api/v1/rules");

        Assert.Equal(Semak.Core.RuleCatalog.All.Count, rules.GetArrayLength());
        Assert.All(rules.EnumerateArray().ToList(), rule => Assert.False(string.IsNullOrEmpty(rule.GetProperty("source").GetString())));
    }

    [Fact]
    public async Task A_file_with_missing_columns_is_refused_with_its_code()
    {
        var file = new StringContent("InvoiceNumber,TypeCode\nA-1,01");
        var form = new MultipartFormDataContent { { file, "file", "broken.csv" } };

        var response = await _app.CreateClient().PostAsync("/api/v1/batches", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FILE-01", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_file_that_is_not_csv_is_refused()
    {
        var form = new MultipartFormDataContent { { new StringContent("hello"), "file", "notes.txt" } };

        var response = await _app.CreateClient().PostAsync("/api/v1/batches", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_page_shows_the_not_found_screen_with_a_reference_code()
    {
        var response = await _app.CreateClient().GetAsync("/no/such/page");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Correlation-Id"));
        Assert.Contains("That page does not exist", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_unknown_api_item_answers_404()
    {
        var response = await _app.CreateClient().GetAsync("/api/v1/batches/99999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Every_response_carries_the_security_headers()
    {
        var response = await _app.CreateClient().GetAsync("/Rules");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
    }
}

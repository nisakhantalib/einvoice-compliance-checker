using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Semak.Core;

namespace Semak.Data;

public class ExchangeRateOptions
{
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://api.bnm.gov.my/public/";
    public int TimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// Reads Bank Negara Malaysia's public Open API (https://api.bnm.gov.my).
/// Request:  GET exchange-rate/{currency}/date/{yyyy-MM-dd}?session=1200&amp;quote=rm
/// Header:   Accept: application/vnd.BNM.API.v1+json
/// The API answers 404 for weekends and public holidays, when no rate is published.
/// </summary>
public class BnmExchangeRateClient
{
    public const string AcceptHeader = "application/vnd.BNM.API.v1+json";

    private readonly HttpClient _http;
    private readonly ILogger<BnmExchangeRateClient> _logger;

    public BnmExchangeRateClient(HttpClient http, ILogger<BnmExchangeRateClient> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<decimal?> GetRinggitPerUnitAsync(string currency, DateTime date, CancellationToken cancellationToken = default)
    {
        var path = $"exchange-rate/{Uri.EscapeDataString(currency.ToUpperInvariant())}/date/{date:yyyy-MM-dd}?session=1200&quote=rm";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Accept", AcceptHeader);

        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Bank Negara API answered {StatusCode} for {Currency} on {Date}", (int)response.StatusCode, currency, date);
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseRinggitPerUnit(json);
    }

    /// <summary>
    /// Expects { "data": { "unit": 1, "rate": { "middle_rate": 4.45 } } }. Some currencies are quoted
    /// per 100 units, so the middle rate is divided by the unit. Returns null for any other shape.
    /// </summary>
    public static decimal? ParseRinggitPerUnit(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
            if (!data.TryGetProperty("rate", out var rate) || rate.ValueKind != JsonValueKind.Object) return null;
            if (!rate.TryGetProperty("middle_rate", out var middle)) return null;

            var middleRate = ReadDecimal(middle);
            if (middleRate is null || middleRate <= 0) return null;

            decimal unit = 1;
            if (data.TryGetProperty("unit", out var unitElement))
            {
                unit = ReadDecimal(unitElement) ?? 1;
            }
            if (unit <= 0) unit = 1;
            return middleRate.Value / unit;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static decimal? ReadDecimal(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var number)) return number;
        if (element.ValueKind == JsonValueKind.String &&
            decimal.TryParse(element.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return null;
    }
}

/// <summary>Looks in the database first, then asks Bank Negara, then remembers the answer.</summary>
public class CachedExchangeRateProvider : IExchangeRateProvider
{
    private readonly SemakDbContext _db;
    private readonly BnmExchangeRateClient _client;
    private readonly ExchangeRateOptions _options;
    private readonly IClock _clock;

    public CachedExchangeRateProvider(SemakDbContext db, BnmExchangeRateClient client, IOptions<ExchangeRateOptions> options, IClock clock)
    {
        _db = db;
        _client = client;
        _options = options.Value;
        _clock = clock;
    }

    public async Task<decimal?> GetRinggitPerUnitAsync(string currency, DateTime date, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled) return null;

        var code = currency.ToUpperInvariant();
        var day = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);

        var cached = await _db.ExchangeRates.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Currency == code && r.RateDate == day, cancellationToken);
        if (cached is not null) return cached.RinggitPerUnit;

        var fetched = await _client.GetRinggitPerUnitAsync(code, day, cancellationToken);
        if (fetched is null) return null;

        _db.ExchangeRates.Add(new ExchangeRateRecord
        {
            Currency = code,
            RateDate = day,
            RinggitPerUnit = fetched.Value,
            FetchedAtUtc = _clock.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);
        return fetched;
    }
}

/// <summary>Used when exchange rate checks are switched off.</summary>
public class NoExchangeRateProvider : IExchangeRateProvider
{
    public Task<decimal?> GetRinggitPerUnitAsync(string currency, DateTime date, CancellationToken cancellationToken = default) =>
        Task.FromResult<decimal?>(null);
}

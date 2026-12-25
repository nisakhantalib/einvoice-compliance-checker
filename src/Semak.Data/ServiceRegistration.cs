using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Semak.Core;

namespace Semak.Data;

public class DatabaseOptions
{
    /// <summary>"SqlServer" or "Sqlite".</summary>
    public string Provider { get; set; } = "Sqlite";
    public string ConnectionString { get; set; } = "Data Source=App_Data/semak.db";
    /// <summary>Create the tables on start-up if they do not exist. Meant for local development.</summary>
    public bool EnsureCreated { get; set; } = true;
}

public static class ServiceRegistration
{
    /// <summary>
    /// Registers the data layer. Settings are read when a service is first used, not when this method runs,
    /// so tests and deployments can override them after the application is built.
    /// </summary>
    public static IServiceCollection AddSemakData(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection("Database"));
        services.Configure<DocumentStoreOptions>(configuration.GetSection("DocumentStore"));
        services.Configure<ExchangeRateOptions>(configuration.GetSection("ExchangeRates"));

        services.AddDbContext<SemakDbContext>((provider, options) =>
        {
            var database = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            if (string.Equals(database.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                options.UseSqlServer(database.ConnectionString, sql => sql.EnableRetryOnFailure(3));
            }
            else
            {
                options.UseSqlite(database.ConnectionString);
            }
        });

        services.AddScoped<IBatchRepository, BatchRepository>();
        services.AddScoped<IFindingRepository, FindingRepository>();

        services.AddSingleton<MongoDocumentStore>();
        services.AddSingleton<FileDocumentStore>();
        services.AddSingleton<IDocumentStore>(provider =>
        {
            var store = provider.GetRequiredService<IOptions<DocumentStoreOptions>>().Value;
            return string.Equals(store.Provider, "Mongo", StringComparison.OrdinalIgnoreCase)
                ? provider.GetRequiredService<MongoDocumentStore>()
                : provider.GetRequiredService<FileDocumentStore>();
        });

        services.AddHttpClient<BnmExchangeRateClient>((provider, http) =>
        {
            var rates = provider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;
            http.BaseAddress = new Uri(rates.BaseUrl.EndsWith('/') ? rates.BaseUrl : rates.BaseUrl + "/");
            http.Timeout = TimeSpan.FromSeconds(Math.Clamp(rates.TimeoutSeconds, 1, 30));
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Semak/1.0");
        });
        services.AddScoped<IExchangeRateProvider, CachedExchangeRateProvider>();

        return services;
    }

    /// <summary>Creates the SQLite folder and the tables when the settings ask for it.</summary>
    public static async Task InitialiseSemakDataAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        if (!database.EnsureCreated) return;

        if (!string.Equals(database.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            const string prefix = "Data Source=";
            var connection = database.ConnectionString;
            var index = connection.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                var path = connection.Substring(index + prefix.Length).Split(';')[0].Trim();
                var folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            }
        }

        var db = scope.ServiceProvider.GetRequiredService<SemakDbContext>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
    }
}

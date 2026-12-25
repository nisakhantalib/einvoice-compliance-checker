using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Semak.Core;
using Semak.Data;
using Semak.Web;

var builder = WebApplication.CreateBuilder(args);

// Hosting platforms such as Render tell the app which port to listen on through the PORT variable.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
{
    builder.WebHost.UseUrls("http://0.0.0.0:" + port);
}

if (builder.Environment.IsProduction())
{
    // One JSON object per line, so a log platform can index the fields.
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole();
}

builder.Services.AddControllersWithViews(options =>
{
    // Every form post must carry the anti-forgery token. The JSON API opts out explicitly.
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
}).AddJsonOptions(options =>
{
    // The API says "Open" and "Error", not 0 and 2.
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

builder.Services.Configure<RuleOptions>(builder.Configuration.GetSection("Rules"));
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton(provider => RuleEngine.CreateDefault(provider.GetRequiredService<IOptions<RuleOptions>>().Value));
builder.Services.AddSemakData(builder.Configuration);
builder.Services.AddScoped<BatchService>();
builder.Services.AddScoped<ExceptionService>();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database")
    .AddCheck<DocumentStoreHealthCheck>("document-store");

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

app.UseExceptionHandler("/error");
app.UseStatusCodePagesWithReExecute("/error/{0}");
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRouting();

app.MapHealthChecks("/health", HealthEndpoint.Options);
app.MapOpenApi();
app.MapControllers();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

await app.Services.InitialiseSemakDataAsync();
await DemoSeed.LoadSampleAsync(app);
await app.RunAsync();

/// <summary>Lets the integration tests start the application in memory.</summary>
public partial class Program
{
}

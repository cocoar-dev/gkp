using Gkp.Platform.Administration;
using Gkp.Platform.Agents;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Editing;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Gkp.Platform.Importing;
using Gkp.Platform.Quality;
using Gkp.Platform.Reports;
using Gkp.Platform.Reviews;
using Gkp.Platform.Search;

if (args is ["publish", ..])
{
    return await PublishCommand.Run(args[1..], Console.Out);
}

if (args is ["resolve", ..])
{
    return await ResolveCommand.Run(args[1..], Console.Out);
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1_000_000;
});

var settings = builder.Services.AddSettings();
var map = settings.GetConfig<MapSettings>()!;
builder.AddIdentity(settings.GetConfig<AuthSettings>()!);

builder.Services.AddLog()
    .AddCatalog()
    .AddSingleton<DatabaseState>()
    .AddSingleton<DatabaseProbe>()
    .AddHostedService<DatabaseStartup>()
    .AddHostedService<EntryExpiry>()
    .AddHostedService<PublishingService>()
    .AddSingleton<ImportSchedule>()
    .AddHostedService(provider => provider.GetRequiredService<ImportSchedule>())
    .AddSingleton<RegionChoices>()
    .AddSingleton<ImportRuns>()
    .AddSingleton<PlaceInspection>()
    .AddSingleton<OpeningHours>()
    .AddSingleton<PlaceSearch>()
    .AddSingleton<SimilarPlaces>()
    .AddSingleton<PlaceEditor>()
    .AddSingleton<ReviewReader>()
    .AddSingleton<ReviewDecisions>()
    .AddSingleton<ReportInbox>()
    .AddSingleton<ReportReader>()
    .AddSingleton(new ServiceStart(DateTimeOffset.UtcNow))
    .AddSingleton<LoadCounter>()
    .AddSingleton<UsageCounter>()
    .AddSingleton<UsageRecording>()
    .AddHostedService(provider => provider.GetRequiredService<UsageRecording>())
    .AddSingleton<StateReader>()
    .AddSingleton<CallerReader>()
    .AddSingleton<ActivityReader>()
    .AddSingleton<CatalogOverview>()
    .AddSingleton<QualityReport>();

builder.Services.ConfigureHttpJsonOptions(json => ApiJson.Configure(json.SerializerOptions));
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<ApiErrors>();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions.TryAdd("code", context.HttpContext.Response.StatusCode switch
    {
        StatusCodes.Status401Unauthorized => "unauthenticated",
        StatusCodes.Status403Forbidden => "forbidden",
        StatusCodes.Status404NotFound => "not_found",
        _ => "invalid",
    }));
builder.Services.AddOpenApi();
builder.Services.AddAgents();

var app = builder.Build();

app.UseRequestLog();
app.UseSecurityHeaders(map);
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles(WebDefaults.Files);
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseChangeHeader();
app.Use((http, next) => (http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments(AgentEndpoint.Path))
    && !http.RequestServices.GetRequiredService<DatabaseState>().IsReady
    ? throw ProblemException.Unavailable("The database is not ready yet.")
    : next(http));
app.UseUsageCount();
app.UseLoadLimit();

app.MapHealth();
app.MapIdentity();
app.MapCatalog();
app.MapImports();
app.MapReports();
app.MapAdministration();
app.MapAgents();
app.MapOpenApi("/api/{documentName}/openapi.json").RequireAuthorization(Permissions.Read);
app.MapUserInterface();

app.Run();

// What ended the service has set it.
return Environment.ExitCode;

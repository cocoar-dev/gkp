using Gkp.Engine;
using Gkp.Platform.Api;
using Gkp.Platform.Catalog;
using Gkp.Platform.Editing;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Gkp.Platform.Quality;
using Gkp.Platform.Search;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1_000_000;
});

builder.AddIdentity();
var map = builder.Configuration.GetSection("Map").Get<MapSettings>()
    ?? new("https://tile.openstreetmap.org/{z}/{x}/{y}.png", "© OpenStreetMap contributors", 19);

builder.Services.AddSingleton(map)
    .AddSingleton(TimeProvider.System)
    .AddSingleton(Database(builder.Configuration))
    .AddSingleton(Migration.All)
    .AddSingleton<DatabaseState>()
    .AddHostedService<DatabaseStartup>()
    .AddHostedService<EntryExpiry>()
    .AddSingleton(new CatalogEngine())
    .AddSingleton<Reference>()
    .AddSingleton<Attributes>()
    .AddSingleton<PlaceResolver>()
    .AddSingleton<CatalogWriter>()
    .AddSingleton<CatalogReader>()
    .AddSingleton<PlaceReader>()
    .AddSingleton<PlaceInspection>()
    .AddSingleton<OpeningHours>()
    .AddSingleton<PlaceSearch>()
    .AddSingleton<SimilarPlaces>()
    .AddSingleton<PlaceEditor>()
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

var app = builder.Build();

app.UseSecurityHeaders(map);
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles(WebDefaults.Files);
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseChangeHeader();
app.Use((http, next) => http.Request.Path.StartsWithSegments("/api") && !http.RequestServices.GetRequiredService<DatabaseState>().IsReady
    ? throw ProblemException.Unavailable("The database is not ready yet.")
    : next(http));

app.MapHealth();
app.MapIdentity();
app.MapCatalog();
app.MapOpenApi("/api/{documentName}/openapi.json").RequireAuthorization(Permissions.Read);
app.MapUserInterface();

app.Run();

static NpgsqlDataSource Database(IConfiguration configuration)
{
    var connection = configuration.GetConnectionString("Catalog");
    if (string.IsNullOrWhiteSpace(connection))
    {
        throw new InvalidOperationException("ConnectionStrings:Catalog is missing.");
    }

    try
    {
        return NpgsqlDataSource.Create(connection);
    }
    catch (ArgumentException)
    {
        // The message would repeat a part of the value.
        throw new InvalidOperationException("ConnectionStrings:Catalog is no valid connection string.");
    }
}

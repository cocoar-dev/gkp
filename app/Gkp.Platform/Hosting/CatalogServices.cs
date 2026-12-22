using Gkp.Engine;
using Gkp.Platform.Catalog;
using Gkp.Platform.Importing;
using Npgsql;

namespace Gkp.Platform.Hosting;

/// <summary>What the service and the command line share: the catalog and the way into it.</summary>
internal static class CatalogServices
{
    public static IServiceCollection AddCatalog(this IServiceCollection services) => services
        .AddSingleton(TimeProvider.System)
        .AddSingleton(provider => Database(provider.GetRequiredService<ConnectionStrings>().Catalog, provider.GetRequiredService<LoadSettings>()))
        .AddSingleton(Migration.All)
        .AddSingleton(new CatalogEngine())
        .AddSingleton<Reference>()
        .AddSingleton<Attributes>()
        .AddSingleton<PlaceResolver>()
        .AddSingleton<CatalogWriter>()
        .AddSingleton<CatalogReader>()
        .AddSingleton<PlaceReader>()
        .AddSingleton<BatchReader>()
        .AddSingleton<ClaimCheck>()
        .AddSingleton<BatchSealer>()
        .AddSingleton<RecordMatching>()
        .AddSingleton<BatchPublisher>();

    private static NpgsqlDataSource Database(string? connection, LoadSettings load)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException("ConnectionStrings:Catalog is missing.");
        }

        try
        {
            // The default of the driver is all that the database accepts, and then neither an import nor a backup gets one.
            return NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connection) { MaxPoolSize = load.Connections });
        }
        catch (ArgumentException)
        {
            // The message would repeat a part of the value.
            throw new InvalidOperationException("ConnectionStrings:Catalog is no valid connection string.");
        }
    }
}

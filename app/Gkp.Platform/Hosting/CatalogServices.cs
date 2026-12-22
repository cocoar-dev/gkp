using Gkp.Engine;
using Gkp.Platform.Catalog;
using Gkp.Platform.Importing;
using Npgsql;

namespace Gkp.Platform.Hosting;

/// <summary>What the service and the command line share: the catalog and the way into it.</summary>
internal static class CatalogServices
{
    public static IServiceCollection AddCatalog(this IServiceCollection services, IConfiguration configuration) => services
        .AddSingleton(TimeProvider.System)
        .AddSingleton(Database(configuration))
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

    private static NpgsqlDataSource Database(IConfiguration configuration)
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
}

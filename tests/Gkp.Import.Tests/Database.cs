using Npgsql;
using Testcontainers.PostgreSql;

namespace Gkp.Import.Tests;

/// <summary>The schema of the repository and a role with nothing but the rights of <c>importer-role.sql</c>.</summary>
public sealed class Database : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("imresamu/postgis:18-3.6.1-alpine3.23").Build();

    internal string Owner => _container.GetConnectionString();

    internal string Importer => new NpgsqlConnectionStringBuilder(Owner) { Username = "gkp_importer", Password = "importer" }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        foreach (var migration in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations")).Order(StringComparer.Ordinal))
        {
            await ExecuteAsync(Owner, await File.ReadAllTextAsync(migration));
        }

        await ExecuteAsync(Owner, "create role gkp_importer login password 'importer'");

        // Through psql, because the script takes the role as a variable of psql.
        await _container.CopyAsync(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "importer-role.sql")), "/tmp/importer-role.sql");
        var owner = new NpgsqlConnectionStringBuilder(Owner);
        var grants = await _container.ExecAsync(
            ["psql", "-v", "ON_ERROR_STOP=1", "-v", "importer=gkp_importer", "-U", owner.Username!, "-d", owner.Database!, "-f", "/tmp/importer-role.sql"]);
        Assert.True(grants.ExitCode == 0, grants.Stderr);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    internal static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    internal async Task<T> ReadAsync<T>(string sql)
    {
        await using var source = NpgsqlDataSource.Create(Owner);
        await using var command = source.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}

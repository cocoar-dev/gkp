using Gkp.Platform.Api;
using Gkp.Platform.Hosting;
using Gkp.Platform.Identity;
using Serilog.Events;

namespace Gkp.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gkp-settings").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Need_no_file()
    {
        using var settings = Settings.Load(Path.Combine(_folder, "missing"));
        Assert.Null(settings.GetConfig<ConnectionStrings>()!.Catalog);
        Assert.False(settings.GetConfig<AuthSettings>()!.HasProvider);
        Assert.StartsWith("https://", settings.GetConfig<MapSettings>()!.TilesUrl);
        Assert.Equal((60, 26), settings.GetConfig<HealthSettings>() is { } health ? (health.MaxAgeDays, health.MaxBackupAgeHours) : default);
    }

    [Fact]
    public void Of_the_local_file_replace_single_values()
    {
        Write("configuration.json", """
            {
              "Auth": { "Authority": "https://id.example", "Audience": "gkp", "Permissions": { "Suggest": "member", "Edit": "editor", "Admin": "caretaker" } },
              "Logging": { "LogLevel": { "Default": "Warning", "Microsoft.AspNetCore": "Error" } }
            }
            """);
        Write("configuration.local.json", """{ "Auth": { "Audience": "local", "ClientSecret": "12345" }, "Logging": { "LogLevel": { "Default": "Debug" } } }""");
        using var settings = Settings.Load(_folder);
        var auth = settings.GetConfig<AuthSettings>()!;
        Assert.Equal(("https://id.example", "local", "12345"), (auth.Authority, auth.Audience, auth.ClientSecret));
        Assert.Equal(
            ("gkp:read", "member", "editor", "caretaker"), (auth.Permissions.Read, auth.Permissions.Suggest, auth.Permissions.Edit, auth.Permissions.Admin));
        var levels = settings.GetConfig<LoggingSettings>()!.LogLevel;
        Assert.Equal((LogEventLevel.Debug, LogEventLevel.Error), (levels["Default"], levels["Microsoft.AspNetCore"]));
    }

    [Fact]
    public void Of_a_broken_file_are_refused()
    {
        Write("configuration.json", """{ "Auth": { "Audience": "gkp" """);
        Assert.Contains("configuration.json is no valid JSON", Assert.Throws<InvalidOperationException>(() => Settings.Load(_folder)).Message);
    }

    private void Write(string file, string content) => File.WriteAllText(Path.Combine(_folder, file), content);
}

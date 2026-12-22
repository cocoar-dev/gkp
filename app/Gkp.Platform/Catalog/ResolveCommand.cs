using Gkp.Engine;
using Gkp.Platform.Hosting;

namespace Gkp.Platform.Catalog;

/// <summary>
/// Derives all places again. An import only does so for the places it touches, so after an update with other rules
/// the rest would keep what the old ones said.
/// </summary>
internal static class ResolveCommand
{
    public static async Task<int> Run(string[] arguments, TextWriter output)
    {
        if (arguments.Length > 0)
        {
            await output.WriteLineAsync("Usage: resolve");
            return 2;
        }

        return await CommandLine.Run((services, cancellationToken) => Resolve(services, output, cancellationToken), output);
    }

    private static async Task<int> Resolve(IServiceProvider services, TextWriter output, CancellationToken cancellationToken)
    {
        var rules = services.GetRequiredService<CatalogEngine>().RulesVersion;
        var changed = await services.GetRequiredService<CatalogWriter>().Write(new(CommandLine.Actor, "resolve", $"Rules {rules}"), async change =>
        {
            change.Affect(await change.Connection.QueryLong(
                "select id from catalog.place where merged_into is null", row => row.GetGuid(0), cancellationToken));
            return await change.Resolve();
        }, cancellationToken, wait: true);
        await output.WriteLineAsync($"All places follow the rules {rules}. Facts changed for {changed} of them.");
        return 0;
    }
}

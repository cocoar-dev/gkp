using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>The columns of an Overture place that say something the catalog has an attribute for.</summary>
internal sealed partial record OverturePlace
{
    private const int MaxNameLength = 200;

    public NameSet? Names { get; init; }
    public CategorySet? Taxonomy { get; init; }
    public IReadOnlyList<PostalAddress>? Addresses { get; init; }
    public IReadOnlyList<string?>? Websites { get; init; }
    public IReadOnlyList<string?>? Emails { get; init; }
    public IReadOnlyList<string?>? Phones { get; init; }
    public string? OperatingStatus { get; init; }
    public IReadOnlyList<Origin>? Sources { get; init; }

    internal sealed record NameSet(string? Primary, IReadOnlyDictionary<string, string?>? Common, IReadOnlyList<NameRule>? Rules);

    internal sealed record NameRule(string? Value);

    internal sealed record CategorySet(IReadOnlyList<string>? Hierarchy);

    internal sealed record PostalAddress(string? Freeform, string? Locality, string? Postcode, string? Region, string? Country);

    internal sealed record Origin(string? Dataset, string? License);

    /// <summary>Null without a name the catalog can hold.</summary>
    internal Claims? ToClaims(Position position)
    {
        if (Clean(Names?.Primary) is not { Length: <= MaxNameLength } name)
        {
            return null;
        }

        return new Claims
        {
            Name = name,
            Aliases = Aliases(name),
            SourceCategory = Taxonomy?.Hierarchy is { Count: > 0 } hierarchy ? hierarchy : null,
            Position = position,
            Address = ToAddress(Addresses?.FirstOrDefault()),
            Website = First(Websites, IsWebAddress),
            Email = First(Emails, email => email.Contains('@')),
            Phone = First(Phones, _ => true),
            OperatingStatus = OperatingStatus switch
            {
                "open" => "operational",
                "temporarily_closed" or "permanently_closed" => OperatingStatus,
                _ => null,
            },
            SourceDatasets = [.. (Sources ?? [])
                .Where(source => source.Dataset is not null)
                .Select(source => new SourceDataset(source.Dataset!, source.License))
                .Distinct()
                .OrderBy(source => source.Dataset, StringComparer.Ordinal)
                .ThenBy(source => source.License, StringComparer.Ordinal)],
        };
    }

    private List<string>? Aliases(string name)
    {
        // Sorted, so that the same names in another order are no change.
        var aliases = (Names?.Common?.Values ?? [])
            .Concat((Names?.Rules ?? []).Select(rule => rule.Value))
            .Select(Clean)
            .OfType<string>()
            .Where(alias => alias.Length <= MaxNameLength && alias != name)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        return aliases.Count > 0 ? aliases : null;
    }

    private static Address? ToAddress(PostalAddress? source)
    {
        if (source is null)
        {
            return null;
        }

        var country = Clean(source.Country) is { Length: 2 } code ? code.ToUpperInvariant() : null;
        var address = new Address(Clean(source.Freeform), Clean(source.Postcode), Clean(source.Locality), Clean(source.Region), country);
        return address == new Address(null, null, null, null, null) ? null : address;
    }

    private static string? First(IReadOnlyList<string?>? values, Func<string, bool> isUsable) =>
        values?.Select(Clean).OfType<string>().FirstOrDefault(isUsable);

    private static bool IsWebAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string? Clean(string? text) =>
        text is not null && Gaps().Replace(text, " ").Trim() is { Length: > 0 } clean ? clean : null;

    // Control characters too: PostgreSQL refuses \0 in JSON.
    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Gaps();
}

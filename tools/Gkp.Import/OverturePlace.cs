namespace Gkp.Import;

/// <summary>The columns of an Overture place that say something the catalog has an attribute for.</summary>
internal sealed record OverturePlace
{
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
        if (Cleaning.Name(Names?.Primary) is not { } name)
        {
            return null;
        }

        return new Claims
        {
            Name = name,
            Aliases = Cleaning.Aliases(name, (Names?.Common?.Values ?? []).Concat((Names?.Rules ?? []).Select(rule => rule.Value))),
            SourceCategory = Taxonomy?.Hierarchy is { Count: > 0 } hierarchy ? hierarchy : null,
            Position = position,
            Address = Addresses?.FirstOrDefault() is { } address
                ? Cleaning.Address(address.Freeform, address.Postcode, address.Locality, address.Region, address.Country)
                : null,
            Website = Cleaning.Website(Websites),
            Email = Cleaning.Email(Emails),
            Phone = Cleaning.Phone(Phones),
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
}

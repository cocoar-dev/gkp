using System.Text.RegularExpressions;

namespace Gkp.Import;

/// <summary>Brings the texts of any source into a form the catalog can hold.</summary>
internal static partial class Cleaning
{
    private const int MaxNameLength = 200;

    /// <summary>Without surplus blanks. Null when nothing is left.</summary>
    internal static string? Clean(string? text) =>
        text is not null && Gaps().Replace(text, " ").Trim() is { Length: > 0 } clean ? clean : null;

    /// <summary>Null when the catalog cannot hold it as a name.</summary>
    internal static string? Name(string? text) => Clean(text) is { Length: <= MaxNameLength } name ? name : null;

    /// <summary>The other names of a place, sorted, so that the same names in another order are no change.</summary>
    internal static IReadOnlyList<string>? Aliases(string name, IEnumerable<string?> others)
    {
        var aliases = others.Select(Name).OfType<string>().Where(alias => alias != name).Distinct().Order(StringComparer.Ordinal).ToList();
        return aliases.Count > 0 ? aliases : null;
    }

    /// <summary>Null when nothing about the address is known.</summary>
    internal static Address? Address(string? street, string? postcode, string? locality, string? region, string? country)
    {
        var code = Clean(country) is { Length: 2 } letters ? letters.ToUpperInvariant() : null;
        var address = new Address(Clean(street), Clean(postcode), Clean(locality), Clean(region), code);
        return address == new Address(null, null, null, null, null) ? null : address;
    }

    internal static string? Website(IEnumerable<string?>? values) => First(values, IsWebAddress);

    internal static string? Email(IEnumerable<string?>? values) => First(values, email => email.Contains('@'));

    internal static string? Phone(IEnumerable<string?>? values) => First(values, _ => true);

    private static string? First(IEnumerable<string?>? values, Func<string, bool> isUsable) =>
        values?.Select(Clean).OfType<string>().FirstOrDefault(isUsable);

    private static bool IsWebAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // Control characters too: PostgreSQL refuses \0 in JSON.
    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Gaps();
}

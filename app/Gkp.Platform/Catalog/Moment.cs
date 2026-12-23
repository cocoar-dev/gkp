using System.Globalization;
using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>When a place shall be open: at the same local time everywhere, or now.</summary>
/// <param name="Local">Null for now, which is another local time in every time zone.</param>
public sealed record Moment(DateTime? Local)
{
    private const string Form = "yyyy-MM-dd'T'HH:mm";

    public static Moment Now { get; } = new((DateTime?)null);

    /// <returns>Null when nobody asked for one.</returns>
    public static Moment? Parse(string? at) =>
        string.IsNullOrWhiteSpace(at) ? null
        : at == "now" ? Now
        : DateTime.TryParseExact(at, Form, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ? new(local)
        : throw ProblemException.Invalid("'at' must be 'now' or a local date and time without a zone, such as 2026-12-26T18:00.");

    public static string Text(DateTime local) => local.ToString(Form, CultureInfo.InvariantCulture);
}

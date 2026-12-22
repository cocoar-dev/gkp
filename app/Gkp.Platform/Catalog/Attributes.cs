using System.Net.Mail;
using System.Text.Json;
using Gkp.Engine;
using Gkp.Platform.Api;

namespace Gkp.Platform.Catalog;

/// <summary>The attributes of a place and the form of their values.</summary>
public sealed class Attributes(Reference reference, CatalogEngine engine)
{
    public const string Name = "name";
    public const string Aliases = "aliases";
    public const string Category = "category";
    public const string Features = "features";
    public const string Position = "position";
    public const string Address = "address";
    public const string Website = "website";
    public const string Email = "email";
    public const string Phone = "phone";
    public const string ShortDescription = "short_description";
    public const string Description = "description";
    public const string Image = "image";
    public const string OperatingStatus = "operating_status";
    public const string OpeningHours = "opening_hours";
    public const string VisitMinutes = "visit_minutes";

    /// <summary>Pictures are only taken from Wikimedia Commons, where everybody can check the license.</summary>
    public static IReadOnlyList<string> ImageHosts { get; } = ["upload.wikimedia.org", "thumb.wikimedia.org"];

    private const int MaxAliases = 50;

    private static readonly string[] OperatingStatuses = ["operational", "temporarily_closed", "permanently_closed"];

    private static readonly string[] Languages = ["de", "en"];

    private static readonly string[] AddressParts = ["street", "postcode", "locality", "region", "country"];

    private static readonly string[] ImageParts = ["url", "smallUrl", "page", "author", "license", "licenseUrl"];

    /// <summary>The size in pixels, either both or none.</summary>
    private static readonly string[] ImageSize = ["width", "height"];

    private const int MaxPixels = 100_000;

    public static IReadOnlyList<string> All { get; } =
        [Name, Aliases, Category, Features, Position, Address, Website, Email, Phone, ShortDescription, Description, Image, OperatingStatus, OpeningHours, VisitMinutes];

    /// <summary>Without these there is no place.</summary>
    public static IReadOnlyList<string> Required { get; } = [Name, Category, Position];

    /// <summary>Gives the value in the form it is stored in, or refuses it as <c>invalid</c>.</summary>
    public JsonElement Check(string attribute, JsonElement value) => attribute switch
    {
        Name => Json(Text(attribute, value, 200)),
        Aliases => Json(AliasList(value)),
        Category => Json(KnownCategory(value)),
        Features => Json(FeatureList(value)),
        Position => Json(ReadPosition(value)),
        Address => Json(ReadAddress(value)),
        Website => Json(CheckWebsite(attribute, Text(attribute, value, 2000))),
        Email => Json(CheckEmail(Text(attribute, value, 254))),
        Phone => Json(CheckPhone(Text(attribute, value, 50))),
        ShortDescription => Json(Parts(attribute, value, Languages, 250)),
        Description => Json(Text(attribute, value, 5000, multiline: true)),
        Image => Json(ReadImage(value)),
        OperatingStatus => Json(OneOf(attribute, value, OperatingStatuses)),
        OpeningHours => CheckSchedule(value),
        VisitMinutes => Json(Minutes(value)),
        _ => throw ProblemException.Invalid($"There is no attribute '{attribute}'."),
    };

    /// <summary>A text without what neither a person means nor the database can store.</summary>
    public static string Text(string what, string? text, int maxLength, bool multiline = false)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > maxLength)
        {
            throw ProblemException.Invalid($"'{what}' must have 1 to {maxLength} characters.");
        }

        return text.Any(c => char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t'))
            ? throw ProblemException.Invalid($"'{what}' contains control characters.")
            : text;
    }

    public static string CheckWebsite(string what, string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0
            ? url
            : throw ProblemException.Invalid($"'{what}' must be an address that starts with http:// or https://.");

    public static void CheckPosition(Position position)
    {
        if (position is not { Lat: >= -90 and <= 90, Lon: >= -180 and <= 180 })
        {
            throw ProblemException.Invalid("A position needs a latitude from -90 to 90 and a longitude from -180 to 180.");
        }
    }

    private static string Text(string attribute, JsonElement value, int maxLength, bool multiline = false)
    {
        try
        {
            return value.ValueKind == JsonValueKind.String
                ? Text(attribute, value.GetString(), maxLength, multiline)
                : throw ProblemException.Invalid($"'{attribute}' must be a text.");
        }
        catch (InvalidOperationException)
        {
            throw ProblemException.Invalid($"'{attribute}' is no valid Unicode text.");
        }
    }

    private static List<string> AliasList(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= MaxAliases
            ? [.. value.EnumerateArray().Select(alias => Text(Aliases, alias, 200)).Distinct()]
            : throw ProblemException.Invalid($"'{Aliases}' must be a list of up to {MaxAliases} texts.");

    private string KnownCategory(JsonElement value)
    {
        var category = Text(Category, value, 50);
        return reference.Find(category) is null ? throw ProblemException.Invalid($"There is no category '{category}'.") : category;
    }

    /// <summary>In the order of the reference, so that the same features are the same value.</summary>
    private Feature[] FeatureList(JsonElement value)
    {
        var features = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(ReadFeature).ToList() : [];
        return features.Count > 0 && features.DistinctBy(f => f.Key).Count() == features.Count
            ? [.. reference.Features.SelectMany(known => features.Where(f => f.Key == known.Key))]
            : throw ProblemException.Invalid($"'{Features}' must be a list with at least one feature and each of them once.");
    }

    private Feature ReadFeature(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("key", out var key)
            || value.EnumerateObject().Any(p => p.Name is not ("key" or "note")))
        {
            throw ProblemException.Invalid("""A feature must have the form {"key": "themed", "note": {"de": "…", "en": "…"}}.""");
        }

        var name = Text("key", key, 50);
        if (reference.Features.All(f => f.Key != name))
        {
            throw ProblemException.Invalid($"There is no feature '{name}'.");
        }

        var note = value.TryGetProperty("note", out var text) && text.ValueKind != JsonValueKind.Null ? Parts("note", text, Languages, 200) : null;
        return new(name, note is null ? null : new(note.GetValueOrDefault("de"), note.GetValueOrDefault("en")));
    }

    private static Position ReadPosition(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || value.GetPropertyCount() != 2
            || !value.TryGetProperty("lat", out var lat) || !value.TryGetProperty("lon", out var lon)
            || lat.ValueKind != JsonValueKind.Number || lon.ValueKind != JsonValueKind.Number)
        {
            throw ProblemException.Invalid("""'position' must have the form {"lat": 48.2, "lon": 16.37}.""");
        }

        var position = new Position(lat.GetDouble(), lon.GetDouble());
        CheckPosition(position);
        return position;
    }

    /// <summary>An object of texts, of which at least one is known.</summary>
    /// <param name="besides">Parts that are no texts and that somebody else reads.</param>
    private static Dictionary<string, string> Parts(string attribute, JsonElement value, string[] names, int maxLength, params string[] besides)
    {
        var parts = new Dictionary<string, string>();
        foreach (var part in value.ValueKind == JsonValueKind.Object
            ? value.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null && !besides.Contains(p.Name))
            : [])
        {
            parts[part.Name] = Text(part.Name, part.Value, maxLength);
        }

        return parts.Count > 0 && parts.Keys.All(names.Contains)
            ? parts
            : throw ProblemException.Invalid($"'{attribute}' must be an object with at least one of these texts and no others: {string.Join(", ", names)}.");
    }

    private static Dictionary<string, string> ReadAddress(JsonElement value)
    {
        var address = Parts(Address, value, AddressParts, 200);
        if (address.TryGetValue("country", out var country))
        {
            address["country"] = country.Length == 2 && country.All(char.IsAsciiLetter)
                ? country.ToUpperInvariant()
                : throw ProblemException.Invalid("'country' must be a code of two letters, such as AT.");
        }

        return address;
    }

    private static Dictionary<string, object> ReadImage(JsonElement value)
    {
        var image = Parts(Image, value, ImageParts, 2000, besides: ImageSize);
        if (!image.TryGetValue("url", out var url) || !image.TryGetValue("page", out var page) || !image.ContainsKey("license"))
        {
            throw ProblemException.Invalid($"'{Image}' needs 'url', 'page' and 'license'.");
        }

        CheckFile("url", url);
        if (image.TryGetValue("smallUrl", out var small))
        {
            CheckFile("smallUrl", small);
        }

        CheckWebsite("page", page);
        if (image.TryGetValue("licenseUrl", out var license))
        {
            CheckWebsite("licenseUrl", license);
        }

        return image.Select(part => KeyValuePair.Create(part.Key, (object)part.Value)).Concat(ReadSize(value)).ToDictionary();
    }

    private static Dictionary<string, object> ReadSize(JsonElement image)
    {
        var size = new Dictionary<string, object>();
        foreach (var part in image.EnumerateObject().Where(p => ImageSize.Contains(p.Name) && p.Value.ValueKind != JsonValueKind.Null))
        {
            size[part.Name] = part.Value.ValueKind == JsonValueKind.Number && part.Value.TryGetInt32(out var pixels) && pixels is >= 1 and <= MaxPixels
                ? pixels
                : throw ProblemException.Invalid($"'{part.Name}' must be a whole number from 1 to {MaxPixels}.");
        }

        return size.Count != 1 ? size : throw ProblemException.Invalid($"'{Image}' needs both 'width' and 'height', or none of them.");
    }

    private static void CheckFile(string part, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !ImageHosts.Contains(uri.Authority))
        {
            throw ProblemException.Invalid($"'{part}' must be a file of Wikimedia Commons, at https:// and one of these hosts: {string.Join(", ", ImageHosts)}.");
        }
    }

    private static string CheckEmail(string email) =>
        MailAddress.TryCreate(email, out var address) && address.Address == email
            ? email
            : throw ProblemException.Invalid("'email' is no e-mail address.");

    private static string CheckPhone(string phone) =>
        phone.Any(char.IsAsciiDigit) ? phone : throw ProblemException.Invalid("'phone' must contain digits.");

    private static string OneOf(string attribute, JsonElement value, string[] allowed)
    {
        var text = Text(attribute, value, 50);
        return allowed.Contains(text) ? text : throw ProblemException.Invalid($"'{attribute}' must be one of {string.Join(", ", allowed)}.");
    }

    private static int Minutes(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var minutes) && minutes is >= 1 and <= 1440
            ? minutes
            : throw ProblemException.Invalid($"'{VisitMinutes}' must be a whole number from 1 to 1440.");

    private JsonElement CheckSchedule(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || value.GetRawText().Length > 50_000)
        {
            throw ProblemException.Invalid($"'{OpeningHours}' must be a schedule.");
        }

        if (value.TryGetProperty("exceptions", out var exceptions) && exceptions.ValueKind == JsonValueKind.Array)
        {
            foreach (var exception in exceptions.EnumerateArray())
            {
                // The only free text of a schedule.
                if (exception.ValueKind == JsonValueKind.Object && exception.TryGetProperty("note", out var note) && note.ValueKind != JsonValueKind.Null)
                {
                    Text("note", note, 500);
                }
            }
        }

        try
        {
            engine.Hours(new(value, "2026-01-01", "2026-01-01", null));
            return value;
        }
        catch (InvalidEngineRequestException exception)
        {
            throw ProblemException.Invalid($"'{OpeningHours}': {exception.Message}");
        }
    }

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, CatalogEngine.Json);
}

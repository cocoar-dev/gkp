using System.Security.Claims;

namespace Gkp.Platform.Identity;

/// <summary>What a user may do. The names are those of the policies and of <c>/me</c>.</summary>
public sealed class Permissions(AuthSettings settings)
{
    public const string Read = "read";
    public const string Edit = "edit";
    public const string Publish = "publish";

    public static IReadOnlyList<string> All { get; } = [Read, Edit, Publish];

    public IReadOnlyList<string> Of(ClaimsPrincipal user)
    {
        // A list of claims or, as in a scope, one text with spaces.
        var values = user.FindAll(settings.PermissionClaim).SelectMany(c => c.Value.Split(' ')).ToHashSet(StringComparer.Ordinal);
        var edit = values.Contains(settings.Permissions.Edit);
        var publish = values.Contains(settings.Permissions.Publish);
        var read = edit || publish || values.Contains(settings.Permissions.Read);
        return [.. All.Where(p => p switch { Read => read, Edit => edit, _ => publish })];
    }

    public bool Has(ClaimsPrincipal user, string permission) => Of(user).Contains(permission);
}

internal static class UserExtensions
{
    /// <summary>The name that goes into the history of the catalog.</summary>
    public static string Actor(this ClaimsPrincipal user) =>
        new[] { "name", "preferred_username", "sub", "client_id" }.Select(user.FindFirstValue).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
            ?? throw new InvalidOperationException("The token names no user.");
}

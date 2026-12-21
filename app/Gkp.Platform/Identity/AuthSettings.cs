namespace Gkp.Platform.Identity;

/// <summary>The section <c>Auth</c> of the configuration.</summary>
public sealed record AuthSettings
{
    /// <summary>The issuer of the OpenID Connect provider. Without it the service only runs in development.</summary>
    public string? Authority { get; init; }

    /// <summary>What access tokens for this API must be issued for.</summary>
    public string? Audience { get; init; }

    /// <summary>For the sign-in of the user interface. Without it the API takes bearer tokens only.</summary>
    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }

    /// <summary>Scopes to ask for at the sign-in, separated by spaces.</summary>
    public string Scope { get; init; } = "openid profile";

    public string PermissionClaim { get; init; } = "permission";
    public PermissionValues Permissions { get; init; } = new();

    /// <summary>Allows an authority without TLS. Only for tests in a network of their own.</summary>
    public bool AllowHttpAuthority { get; init; }

    /// <summary>Refuses to start rather than to run without protection.</summary>
    public void Validate(IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(Authority))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException("Auth:Authority is missing. Only the environment 'Development' runs without an identity provider.");
            }

            return;
        }

        if (!Uri.TryCreate(Authority, UriKind.Absolute, out var authority) || (authority.Scheme != Uri.UriSchemeHttps && !AllowHttpAuthority))
        {
            throw new InvalidOperationException("Auth:Authority must be an address that starts with https://.");
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("Auth:Audience is missing. Without it a token for any other service would be accepted.");
        }
    }
}

/// <summary>The values of the permission claim that stand for the permissions of this service.</summary>
public sealed record PermissionValues
{
    public string Read { get; init; } = "gkp:read";
    public string Edit { get; init; } = "gkp:edit";
    public string Publish { get; init; } = "gkp:publish";
}

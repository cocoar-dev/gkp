namespace Gkp.Platform.Identity;

/// <summary>Asks the identity provider whether it answers. Without it nobody signs in, and after a restart no token can be checked.</summary>
internal sealed class SignInProbe(AuthSettings settings, IHttpClientFactory clients, TimeProvider clock)
{
    public const string Client = "sign-in";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>How long an answer counts, so that whoever looks often does not ask the provider as often.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private Task<bool>? _question;
    private DateTimeOffset _asked;

    /// <returns>Null without a provider.</returns>
    public async Task<bool?> Answers(CancellationToken cancellationToken)
    {
        if (!settings.HasProvider)
        {
            return null;
        }

        Task<bool> question;
        lock (_lock)
        {
            var now = clock.GetUtcNow();
            if (_question is null || now - _asked >= Kept)
            {
                (_question, _asked) = (Ask(), now);
            }

            question = _question;
        }

        return await question.WaitAsync(cancellationToken);
    }

    private async Task<bool> Ask()
    {
        using var end = new CancellationTokenSource(Patience);
        try
        {
            using var client = clients.CreateClient(Client);
            using var answer = await client.GetAsync(
                $"{settings.Authority!.TrimEnd('/')}/.well-known/openid-configuration", HttpCompletionOption.ResponseHeadersRead, end.Token);
            return answer.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }
}

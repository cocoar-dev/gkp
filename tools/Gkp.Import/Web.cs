using System.Net;
using System.Text.Json;

namespace Gkp.Import;

internal static class Web
{
    internal static HttpClient Client()
    {
        // A download may take long. What does not even answer is given up.
        var http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(30) }) { Timeout = Timeout.InfiniteTimeSpan };

        // Some servers refuse requests without any.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("dotnet-httpclient");
        return http;
    }

    /// <summary>One question to a service of Wikimedia, as patient as the service asks for. The answer is JSON.</summary>
    internal static async Task<string> AskAsync(HttpClient http, string service, Dictionary<string, string> question)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, service)
            {
                Content = new FormUrlEncodedContent(question),
                Headers = { { "Accept", ["application/sparql-results+json", "application/json"] } },
            };
            using var answer = await http.SendAsync(request);
            var text = answer.IsSuccessStatusCode ? await answer.Content.ReadAsStringAsync() : null;
            if (text is not null && IsComplete(text))
            {
                return text;
            }

            if (attempt == 4 || answer.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError))
            {
                var host = new Uri(service).Host;
                throw new HttpRequestException(text is null ? $"{host} answered with {(int)answer.StatusCode}." : $"{host} broke off its answer several times.");
            }

            await Task.Delay(answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * attempt));
        }
    }

    /// <summary>Out of time a service stops in the middle of an answer that began as a success.</summary>
    private static bool IsComplete(string json)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

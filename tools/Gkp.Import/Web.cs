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
}

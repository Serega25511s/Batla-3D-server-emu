namespace Batla.Server.Services;

public sealed class SteamWebApiClient : IDisposable
{
    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        AllowAutoRedirect = false,
        AutomaticDecompression =
            System.Net.DecompressionMethods.GZip |
            System.Net.DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public Task<HttpResponseMessage> GetAsync(
        Uri uri,
        CancellationToken cancellationToken) =>
        _client.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

    public void Dispose() => _client.Dispose();
}

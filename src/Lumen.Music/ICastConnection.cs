namespace Lumen.Music;

internal interface ICastConnection : IAsyncDisposable
{
    Task SendAsync(CastMessage message, CancellationToken ct = default);

    /// <summary>
    /// Reads the next framed Cast message, or returns <see langword="null"/> on a clean end-of-stream.
    /// </summary>
    Task<CastMessage?> ReceiveAsync(CancellationToken ct = default);
}

internal interface ICastConnectionFactory
{
    Task<ICastConnection> ConnectAsync(string host, int port, CancellationToken ct = default);
}

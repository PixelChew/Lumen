using System.Net.Security;
using System.Net.Sockets;

namespace Lumen.Music;

internal sealed class TlsCastConnectionFactory : ICastConnectionFactory
{
    public async Task<ICastConnection> ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        var tcpClient = new TcpClient { NoDelay = true };
        SslStream? sslStream = null;

        try
        {
            await tcpClient.ConnectAsync(host, port, ct).ConfigureAwait(false);
            sslStream = new SslStream(tcpClient.GetStream(), leaveInnerStreamOpen: false);

            // Google Cast devices present device-issued/self-signed certificates that do not
            // chain to a public root CA and do not match the speaker's local LAN IP address.
            // Normal TLS certificate validation therefore fails. We accept the certificate
            // strictly for this local Cast v2 TLS connection and nowhere else in the app.
            var authOptions = new SslClientAuthenticationOptions
            {
                TargetHost = host,
                RemoteCertificateValidationCallback = static (_, _, _, _) => true,
            };

            await sslStream.AuthenticateAsClientAsync(authOptions, ct).ConfigureAwait(false);
            return new TlsCastConnection(tcpClient, sslStream);
        }
        catch
        {
            if (sslStream is not null)
            {
                await sslStream.DisposeAsync().ConfigureAwait(false);
            }

            tcpClient.Dispose();
            throw;
        }
    }
}

internal sealed class TlsCastConnection : ICastConnection
{
    private readonly TcpClient _tcpClient;
    private readonly SslStream _sslStream;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _disposed;

    public TlsCastConnection(TcpClient tcpClient, SslStream sslStream)
    {
        _tcpClient = tcpClient;
        _sslStream = sslStream;
    }

    public async Task SendAsync(CastMessage message, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            await CastProtobuf.WriteFrameAsync(_sslStream, message, ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public Task<CastMessage?> ReceiveAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return CastProtobuf.ReadFrameAsync(_sslStream, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _sslStream.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Ignore stream close errors during teardown.
        }

        _tcpClient.Dispose();
        _writeLock.Dispose();
    }
}

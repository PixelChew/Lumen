using System.Net.NetworkInformation;
using Lumen.Core;

namespace Lumen.Meross;

/// <summary>The one thing the app creates: an account to sign in with, and the bulbs behind it.</summary>
public sealed class MerossConnection : IAsyncDisposable
{
    private readonly HttpClient _http;
    private readonly MerossBulbService _bulbs;

    public MerossConnection(ISecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        // Certificates are checked by default. Redirects are off so a sign in is never passed along.
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        var account = new MerossAccount(new MerossHttpApi(_http), secrets);
        _bulbs = new MerossBulbService(account, () => new MqttNetLink(), new MerossOptions());
        Account = account;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
    }

    public IBulbAccount Account { get; }

    public IBulbService Bulbs => _bulbs;

    /// <summary>Optional. Call when the Surface wakes, to find a dead connection sooner.</summary>
    public void CheckConnection() => _bulbs.CheckConnection();

    public async ValueTask DisposeAsync()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        await _bulbs.DisposeAsync().ConfigureAwait(false);
        _http.Dispose();
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => _bulbs.CheckConnection();
}

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lumen.Tapo;

namespace Lumen.Tapo.Tests;

public sealed class KlapTests
{
    private static byte[] Auth() => KlapSession.AuthHash("fixture@example.invalid", "fixture-password");

    [Fact]
    public void MatchesIndependentKlapV2Vector()
    {
        var local = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        var remote = Enumerable.Range(16, 16).Select(i => (byte)i).ToArray();
        var auth = Auth();
        Assert.Equal("11D3F46B58C0BED7096B84576EBBDEBB83FAC39778ADD663D124A5D17231D28F", Convert.ToHexString(auth));
        Assert.Equal("2392DB6ED1218F079FE22B35AC900F628FB59F8AC547D1B5A31D4693D6C54BAA",
            Convert.ToHexString(KlapSession.Challenge(local, remote, auth)));
        var session = new KlapSession(local, remote, auth);
        var message = Encoding.UTF8.GetBytes("{\"method\":\"get_device_info\"}");
        var (frame, sequence) = session.Encrypt(message);
        Assert.Equal(-1284286470, sequence);
        Assert.Equal("275CB7187A7C380155A76FDC00A86F896C17F858DB81350926914F6F194117EE626A6F145A14A288ECDA399796807DF91AD18A4892093E813C7A686ABD9D05F4",
            Convert.ToHexString(frame));
        Assert.Equal(message, session.Decrypt(frame, sequence));
        frame[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => session.Decrypt(frame, sequence));
    }

    [Fact]
    public async Task AuthenticatesThenSendsAuthenticatedCommand()
    {
        var handler = new FakeDevice(Auth());
        await using var client = new KlapClient(IPAddress.Parse("192.168.1.42"), Auth(), handler);
        var response = await client.CallAsync("get_device_info", null, CancellationToken.None);
        Assert.True(response.GetProperty("device_on").GetBoolean());
        Assert.Equal(1, handler.Commands);
        await client.CallAsync("set_device_info", writer => writer.WriteBoolean("device_on", false), CancellationToken.None);
        Assert.Equal(2, handler.Commands);
        Assert.Equal(1, handler.Handshakes);
    }

    [Fact]
    public async Task DoesNotSendCommandsWhenChallengeDoesNotMatch()
    {
        var handler = new FakeDevice(RandomNumberGenerator.GetBytes(32));
        await using var client = new KlapClient(IPAddress.Parse("192.168.1.42"), Auth(), handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CallAsync("get_device_info", null, CancellationToken.None));
        Assert.Equal(0, handler.Commands);
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    public void NeverConnectsToNonPrivateAddress(string host) =>
        Assert.Throws<ArgumentException>(() => new KlapClient(IPAddress.Parse(host), Auth()));

    private sealed class FakeDevice(byte[] auth) : HttpMessageHandler
    {
        private readonly byte[] _remote = Enumerable.Range(16, 16).Select(i => (byte)i).ToArray();
        private byte[]? _local;
        private KlapSession? _session;
        public int Commands { get; private set; }
        public int Handshakes { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var bytes = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            var path = request.RequestUri!.AbsolutePath;
            byte[] output;
            if (path.EndsWith("/handshake1", StringComparison.Ordinal))
            {
                Handshakes++;
                _local = bytes;
                output = _remote.Concat(KlapSession.Challenge(bytes, _remote, auth)).ToArray();
            }
            else if (path.EndsWith("/handshake2", StringComparison.Ordinal))
            {
                Assert.Equal(KlapSession.Challenge(_remote, _local!, auth), bytes);
                _session = new KlapSession(_local!, _remote, auth);
                output = [];
            }
            else
            {
                Commands++;
                var sequence = int.Parse(request.RequestUri.Query[5..], System.Globalization.CultureInfo.InvariantCulture);
                using var json = JsonDocument.Parse(_session!.Decrypt(bytes, sequence));
                if (Commands == 1) Assert.Equal("get_device_info", json.RootElement.GetProperty("method").GetString());
                else Assert.False(json.RootElement.GetProperty("params").GetProperty("device_on").GetBoolean());
                var (frame, replySequence) = _session.Encrypt(Encoding.UTF8.GetBytes("{\"error_code\":0,\"result\":{\"device_on\":true}}"));
                Assert.Equal(sequence, replySequence);
                output = frame;
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(output) };
        }
    }
}

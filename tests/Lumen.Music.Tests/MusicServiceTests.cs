using System.Text.Json;
using Lumen.Core;
using Lumen.Music;
using Xunit;

namespace Lumen.Music.Tests;

public sealed class MusicServiceTests
{
    private static readonly Speaker Soundbar = new("soundbar-1", "Living room speaker", "192.168.1.50", 8009, false);

    private const string TransportId = "media-transport-42";

    private static readonly string MediaReceiverStatusJson = $$"""
        {
          "type": "RECEIVER_STATUS",
          "requestId": 1,
          "status": {
            "volume": { "level": 0.42, "muted": false },
            "applications": [
              {
                "appId": "CC32E753",
                "displayName": "Spotify",
                "transportId": "{{TransportId}}",
                "isIdleScreen": false,
                "namespaces": [
                  { "name": "{{CastProtocol.NsMedia}}" }
                ]
              }
            ]
          }
        }
        """;

    private static readonly string PlayingMediaStatusJson = """
        {
          "type": "MEDIA_STATUS",
          "requestId": 2,
          "status": [
            {
              "mediaSessionId": 77,
              "playerState": "PLAYING",
              "currentTime": 30.0,
              "playbackRate": 1.0,
              "media": {
                "duration": 200.0,
                "metadata": {
                  "title": "Test Track",
                  "artist": "Test Artist",
                  "albumName": "Test Album",
                  "images": [
                    { "url": "https://example.invalid/small.jpg", "width": 60, "height": 60 },
                    { "url": "https://example.invalid/large.jpg", "width": 544, "height": 544 }
                  ]
                }
              }
            }
          ]
        }
        """;

    private static readonly string PartialPausedMediaStatusJson = """
        {
          "type": "MEDIA_STATUS",
          "requestId": 3,
          "status": [
            {
              "mediaSessionId": 77,
              "playerState": "PAUSED",
              "currentTime": 45.0
            }
          ]
        }
        """;

    private static MusicServiceOptions FastTestOptions => new()
    {
        InitialReconnectDelay = TimeSpan.FromMilliseconds(15),
        MaxReconnectDelay = TimeSpan.FromMilliseconds(60),
        ConnectTimeout = TimeSpan.FromSeconds(2),
        HeartbeatInterval = TimeSpan.FromMinutes(10),
        HeartbeatTimeout = TimeSpan.FromMinutes(10),
    };

    [Fact]
    public async Task ReadsStatus_PreservesMetadataOnPartialUpdate_AndTracksPositionOnLocalClock()
    {
        var clock = new ManualTimeProvider();
        var discovery = new FakeSpeakerDiscovery(Soundbar);
        var conn = new FakeCastConnection();
        var factory = new FakeCastConnectionFactory(conn);

        await using var service = new MusicService(discovery, factory, clock, FastTestOptions);

        var playingTcs = new TaskCompletionSource<NowPlaying?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausedTcs = new TaskCompletionSource<NowPlaying?>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.CurrentChanged += (_, np) =>
        {
            if (np is { IsPlaying: true })
            {
                playingTcs.TrySetResult(np);
            }
            else if (np is { IsPlaying: false })
            {
                pausedTcs.TrySetResult(np);
            }
        };

        await service.SelectSpeakerAsync(Soundbar.Id);

        // Wait for initial receiver CONNECT + GET_STATUS.
        await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "GET_STATUS"));

        // Speaker responds with a Cast media app running.
        conn.EnqueueIncoming(CastProtocol.NsReceiver, MediaReceiverStatusJson);

        // Service must join the running transport and ask for media status.
        await conn.WaitForSentAsync(m =>
            m.DestinationId == TransportId &&
            m.Namespace == CastProtocol.NsMedia &&
            ContainsType(m, "GET_STATUS"));

        // Speaker sends PLAYING media status.
        conn.EnqueueIncoming(CastProtocol.NsMedia, PlayingMediaStatusJson, sourceId: TransportId);
        var playing = await playingTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.NotNull(playing);
        Assert.Equal("Test Track", playing.Title);
        Assert.Equal("Test Artist", playing.Artist);
        Assert.Equal("Test Album", playing.Album);
        Assert.Equal(new Uri("https://example.invalid/large.jpg"), playing.Cover);
        Assert.Equal(TimeSpan.FromSeconds(200), playing.Length);
        Assert.Equal(TimeSpan.FromSeconds(30), playing.Position);
        Assert.True(playing.IsPlaying);
        Assert.Equal(42, playing.Volume);

        // Local clock advances position without any polling.
        clock.Advance(TimeSpan.FromSeconds(12));
        Assert.NotNull(service.Current);
        Assert.Equal(TimeSpan.FromSeconds(42), service.Current.Position);

        // Clamps to track length.
        clock.Advance(TimeSpan.FromSeconds(500));
        Assert.Equal(TimeSpan.FromSeconds(200), service.Current.Position);

        // Partial PAUSED update omits media metadata; service must keep title/artist/album/cover.
        conn.EnqueueIncoming(CastProtocol.NsMedia, PartialPausedMediaStatusJson, sourceId: TransportId);
        var paused = await pausedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.NotNull(paused);
        Assert.False(paused.IsPlaying);
        Assert.Equal("Test Track", paused.Title);
        Assert.Equal("Test Artist", paused.Artist);
        Assert.Equal(TimeSpan.FromSeconds(45), paused.Position);

        // While paused, local clock advancement must not move Position.
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.NotNull(service.Current);
        Assert.Equal(TimeSpan.FromSeconds(45), service.Current.Position);

        AssertNeverSentForbiddenCommands(conn);
    }

    [Fact]
    public async Task NextAndPrevious_SendQueueUpdateWithJumpPlusOneAndMinusOne()
    {
        var discovery = new FakeSpeakerDiscovery(Soundbar);
        var conn = new FakeCastConnection();
        var factory = new FakeCastConnectionFactory(conn);

        await using var service = new MusicService(discovery, factory, TimeProvider.System, FastTestOptions);

        var readyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.CurrentChanged += (_, np) =>
        {
            if (np is not null)
            {
                readyTcs.TrySetResult();
            }
        };

        await service.SelectSpeakerAsync(Soundbar.Id);
        await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "GET_STATUS"));
        conn.EnqueueIncoming(CastProtocol.NsReceiver, MediaReceiverStatusJson);
        await conn.WaitForSentAsync(m => m.DestinationId == TransportId && m.Namespace == CastProtocol.NsMedia);
        conn.EnqueueIncoming(CastProtocol.NsMedia, PlayingMediaStatusJson, sourceId: TransportId);
        await readyTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Answer heartbeats too.
        conn.EnqueueIncoming(CastProtocol.NsHeartbeat, """{"type":"PING"}""");
        var pong = await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsHeartbeat && ContainsType(m, "PONG"));
        Assert.NotNull(pong);

        await service.NextAsync();
        var nextMsg = await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsMedia && ContainsType(m, "QUEUE_UPDATE"));
        Assert.Equal(TransportId, nextMsg.DestinationId);
        using (var doc = JsonDocument.Parse(nextMsg.PayloadUtf8!))
        {
            Assert.Equal("QUEUE_UPDATE", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal(1, doc.RootElement.GetProperty("jump").GetInt32());
            Assert.Equal(77, doc.RootElement.GetProperty("mediaSessionId").GetInt64());
        }

        await service.PreviousAsync();
        var prevMsg = await conn.WaitForSentAsync(m =>
            m.Namespace == CastProtocol.NsMedia &&
            ContainsType(m, "QUEUE_UPDATE") &&
            m.PayloadUtf8!.Contains("-1", StringComparison.Ordinal));
        Assert.Equal(TransportId, prevMsg.DestinationId);
        using (var doc = JsonDocument.Parse(prevMsg.PayloadUtf8!))
        {
            Assert.Equal("QUEUE_UPDATE", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal(-1, doc.RootElement.GetProperty("jump").GetInt32());
            Assert.Equal(77, doc.RootElement.GetProperty("mediaSessionId").GetInt64());
        }

        await service.PauseAsync();
        var pauseMsg = await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsMedia && ContainsType(m, "PAUSE"));
        Assert.Equal(TransportId, pauseMsg.DestinationId);

        await service.PlayAsync();
        var playMsg = await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsMedia && ContainsType(m, "PLAY"));
        Assert.Equal(TransportId, playMsg.DestinationId);

        await service.SeekAsync(TimeSpan.FromSeconds(88));
        var seekMsg = await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsMedia && ContainsType(m, "SEEK"));
        using (var doc = JsonDocument.Parse(seekMsg.PayloadUtf8!))
        {
            Assert.Equal(88.0, doc.RootElement.GetProperty("currentTime").GetDouble(), precision: 2);
            Assert.Equal(77, doc.RootElement.GetProperty("mediaSessionId").GetInt64());
        }

        await service.SetVolumeAsync(65);
        var volMsg = await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "SET_VOLUME"));
        using (var doc = JsonDocument.Parse(volMsg.PayloadUtf8!))
        {
            Assert.Equal(0.65, doc.RootElement.GetProperty("volume").GetProperty("level").GetDouble(), precision: 2);
        }

        AssertNeverSentForbiddenCommands(conn);
    }

    [Fact]
    public async Task DroppedConnection_ClearsCurrentAndReconnectsAutomatically()
    {
        var discovery = new FakeSpeakerDiscovery(Soundbar);
        var conn1 = new FakeCastConnection();
        var conn2 = new FakeCastConnection();
        var secondConnectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var factory = new FakeCastConnectionFactory(attempt =>
        {
            if (attempt == 1)
            {
                return Task.FromResult<ICastConnection>(conn1);
            }

            if (attempt == 2)
            {
                // Fail once to exercise reconnect retry before succeeding on attempt 3.
                return Task.FromException<ICastConnection>(new IOException("Temporary Wi-Fi drop"));
            }

            secondConnectedTcs.TrySetResult();
            return Task.FromResult<ICastConnection>(conn2);
        });

        await using var service = new MusicService(discovery, factory, TimeProvider.System, FastTestOptions);

        var firstPlaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clearedAfterDrop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restoredAfterReconnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var stage = 0;
        service.CurrentChanged += (_, np) =>
        {
            if (stage == 0 && np is not null)
            {
                stage = 1;
                firstPlaying.TrySetResult();
            }
            else if (stage == 1 && np is null)
            {
                stage = 2;
                clearedAfterDrop.TrySetResult();
            }
            else if (stage == 2 && np is not null)
            {
                stage = 3;
                restoredAfterReconnect.TrySetResult();
            }
        };

        await service.SelectSpeakerAsync(Soundbar.Id);
        await conn1.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "GET_STATUS"));
        conn1.EnqueueIncoming(CastProtocol.NsReceiver, MediaReceiverStatusJson);
        await conn1.WaitForSentAsync(m => m.DestinationId == TransportId && m.Namespace == CastProtocol.NsMedia);
        conn1.EnqueueIncoming(CastProtocol.NsMedia, PlayingMediaStatusJson, sourceId: TransportId);
        await firstPlaying.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Drop the first connection.
        conn1.SimulateError(new IOException("Socket reset"));
        await clearedAfterDrop.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(service.Current);

        // Wait for reconnect to conn2 (after transient failure on attempt 2).
        await secondConnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(factory.AttemptCount >= 3);

        await conn2.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "GET_STATUS"));
        conn2.EnqueueIncoming(CastProtocol.NsReceiver, MediaReceiverStatusJson);
        await conn2.WaitForSentAsync(m => m.DestinationId == TransportId && m.Namespace == CastProtocol.NsMedia);
        conn2.EnqueueIncoming(CastProtocol.NsMedia, PlayingMediaStatusJson, sourceId: TransportId);
        await restoredAfterReconnect.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.NotNull(service.Current);
        Assert.Equal("Test Track", service.Current.Title);

        AssertNeverSentForbiddenCommands(conn1);
        AssertNeverSentForbiddenCommands(conn2);
    }

    [Fact]
    public async Task NothingPlaying_StaysQuiet_AndNeverSendsLaunchLoadOrStop()
    {
        var discovery = new FakeSpeakerDiscovery(Soundbar);
        var conn = new FakeCastConnection();
        var factory = new FakeCastConnectionFactory(conn);

        await using var service = new MusicService(discovery, factory, TimeProvider.System, FastTestOptions);

        await service.SelectSpeakerAsync(Soundbar.Id);
        await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "GET_STATUS"));

        // Speaker reports only an idle backdrop screen (no media app running).
        conn.EnqueueIncoming(CastProtocol.NsReceiver, """
            {
              "type": "RECEIVER_STATUS",
              "requestId": 1,
              "status": {
                "volume": { "level": 0.30, "muted": false },
                "applications": [
                  {
                    "appId": "E8C28D3C",
                    "displayName": "Backdrop",
                    "transportId": "backdrop-1",
                    "isIdleScreen": true
                  }
                ]
              }
            }
            """);

        // Give the receive loop a brief moment to process RECEIVER_STATUS.
        await Task.Delay(50);

        Assert.Null(service.Current);

        // Calling playback controls while nothing is playing must be a safe no-op.
        await service.PlayAsync();
        await service.PauseAsync();
        await service.NextAsync();
        await service.PreviousAsync();
        await service.SeekAsync(TimeSpan.FromSeconds(10));

        await Task.Delay(50);

        // Only the initial receiver CONNECT and single GET_STATUS should have been sent.
        Assert.Equal(2, conn.SentMessages.Count);
        Assert.DoesNotContain(conn.SentMessages, m => m.Namespace == CastProtocol.NsMedia);
        AssertNeverSentForbiddenCommands(conn);
    }

    [Fact]
    public async Task NonMediaApp_IsIgnored_WhileAnyMediaNamespaceAppIsJoined()
    {
        var discovery = new FakeSpeakerDiscovery(Soundbar);
        var conn = new FakeCastConnection();
        var factory = new FakeCastConnectionFactory(conn);

        await using var service = new MusicService(discovery, factory, TimeProvider.System, FastTestOptions);

        var playingTcs = new TaskCompletionSource<NowPlaying?>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.CurrentChanged += (_, np) =>
        {
            if (np is not null) playingTcs.TrySetResult(np);
        };

        await service.SelectSpeakerAsync(Soundbar.Id);
        await conn.WaitForSentAsync(m => m.Namespace == CastProtocol.NsReceiver && ContainsType(m, "GET_STATUS"));

        // Active non-idle app without the Cast media namespace should be ignored.
        conn.EnqueueIncoming(CastProtocol.NsReceiver, """
            {
              "type": "RECEIVER_STATUS",
              "requestId": 1,
              "status": {
                "applications": [
                  {
                    "appId": "CUSTOMAPP",
                    "displayName": "Dashboard",
                    "transportId": "custom-transport-1",
                    "isIdleScreen": false,
                    "namespaces": [
                      { "name": "urn:x-cast:com.example.custom" }
                    ]
                  }
                ]
              }
            }
            """);

        await Task.Delay(50);
        Assert.DoesNotContain(conn.SentMessages, m => m.DestinationId == "custom-transport-1");

        // Any active app that supports urn:x-cast:com.google.cast.media should be joined.
        conn.EnqueueIncoming(CastProtocol.NsReceiver, $$"""
            {
              "type": "RECEIVER_STATUS",
              "requestId": 2,
              "status": {
                "applications": [
                  {
                    "appId": "233637DE",
                    "displayName": "Podcasts",
                    "transportId": "other-media-transport",
                    "isIdleScreen": false,
                    "namespaces": [
                      { "name": "{{CastProtocol.NsMedia}}" }
                    ]
                  }
                ]
              }
            }
            """);

        await conn.WaitForSentAsync(m =>
            m.DestinationId == "other-media-transport" &&
            m.Namespace == CastProtocol.NsMedia &&
            ContainsType(m, "GET_STATUS"));

        conn.EnqueueIncoming(CastProtocol.NsMedia, PlayingMediaStatusJson, sourceId: "other-media-transport");
        var playing = await playingTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.NotNull(playing);
        Assert.Equal("Test Track", playing.Title);
    }

    private static bool ContainsType(CastMessage message, string expectedType)
    {
        if (string.IsNullOrWhiteSpace(message.PayloadUtf8))
        {
            return false;
        }

        using var doc = JsonDocument.Parse(message.PayloadUtf8);
        return doc.RootElement.TryGetProperty("type", out var prop) &&
               string.Equals(prop.GetString(), expectedType, StringComparison.Ordinal);
    }

    private static void AssertNeverSentForbiddenCommands(FakeCastConnection connection)
    {
        foreach (var msg in connection.SentMessages)
        {
            if (string.IsNullOrWhiteSpace(msg.PayloadUtf8))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(msg.PayloadUtf8);
            if (doc.RootElement.TryGetProperty("type", out var typeProp))
            {
                var type = typeProp.GetString();
                Assert.NotEqual("LAUNCH", type);
                Assert.NotEqual("LOAD", type);
                Assert.NotEqual("STOP", type);
            }
        }
    }
}

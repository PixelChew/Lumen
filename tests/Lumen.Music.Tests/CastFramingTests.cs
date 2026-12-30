using System.Buffers.Binary;
using System.Text;
using Lumen.Music;
using Xunit;

namespace Lumen.Music.Tests;

public sealed class CastFramingTests
{
    [Fact]
    public async Task RoundTrip_Utf8Message_PreservesAllFieldsAndBigEndianFrameLength()
    {
        var original = new CastMessage(
            SourceId: "sender-0",
            DestinationId: "receiver-0",
            Namespace: CastProtocol.NsHeartbeat,
            PayloadUtf8: """{"type":"PING"}""",
            PayloadType: CastPayloadType.String,
            ProtocolVersion: 0);

        var frame = CastProtobuf.EncodeFrame(original);

        // First 4 bytes must be the big-endian length of the protobuf payload.
        var encodedLength = BinaryPrimitives.ReadUInt32BigEndian(frame.AsSpan(0, 4));
        Assert.Equal((uint)(frame.Length - 4), encodedLength);

        // Required proto2 fields 1 (0x08 0x00) and 5 (0x28 0x00) must be present on the wire.
        Assert.Equal(0x08, frame[4]);
        Assert.Equal(0x00, frame[5]);

        await using var stream = new MemoryStream(frame);
        var decoded = await CastProtobuf.ReadFrameAsync(stream);

        Assert.NotNull(decoded);
        Assert.Equal(original.ProtocolVersion, decoded.ProtocolVersion);
        Assert.Equal(original.SourceId, decoded.SourceId);
        Assert.Equal(original.DestinationId, decoded.DestinationId);
        Assert.Equal(original.Namespace, decoded.Namespace);
        Assert.Equal(original.PayloadType, decoded.PayloadType);
        Assert.Equal(original.PayloadUtf8, decoded.PayloadUtf8);
    }

    [Fact]
    public async Task ReadFrameAsync_HandlesChunkedStreamAndCleanEof()
    {
        var first = new CastMessage("sender-0", "receiver-0", CastProtocol.NsConnection, """{"type":"CONNECT"}""");
        var second = new CastMessage("receiver-0", "sender-0", CastProtocol.NsHeartbeat, """{"type":"PONG"}""");

        using var buffer = new MemoryStream();
        await CastProtobuf.WriteFrameAsync(buffer, first);
        await CastProtobuf.WriteFrameAsync(buffer, second);

        await using var chunked = new OneByteAtATimeStream(buffer.ToArray());

        var read1 = await CastProtobuf.ReadFrameAsync(chunked);
        var read2 = await CastProtobuf.ReadFrameAsync(chunked);
        var read3 = await CastProtobuf.ReadFrameAsync(chunked);

        Assert.Equal(first, read1);
        Assert.Equal(second, read2);
        Assert.Null(read3);
    }

    [Fact]
    public async Task ReadFrameAsync_ThrowsOnZeroLengthOrTruncatedHeader()
    {
        await using var zeroFrame = new MemoryStream([0, 0, 0, 0]);
        await Assert.ThrowsAsync<InvalidDataException>(() => CastProtobuf.ReadFrameAsync(zeroFrame));

        await using var partialHeader = new MemoryStream([0, 0]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => CastProtobuf.ReadFrameAsync(partialHeader));
    }

    [Fact]
    public void Decode_SkipsUnknownFieldsSafely()
    {
        var basePayload = CastProtobuf.Encode(new CastMessage("s", "d", "ns", "{}"));
        // Append unknown field 8 (varint = 1) and field 9 (length-delimited "hi")
        byte[] extended = [.. basePayload, (8 << 3) | 0, 1, (9 << 3) | 2, 2, (byte)'h', (byte)'i'];

        var decoded = CastProtobuf.Decode(extended);

        Assert.Equal("s", decoded.SourceId);
        Assert.Equal("d", decoded.DestinationId);
        Assert.Equal("ns", decoded.Namespace);
        Assert.Equal("{}", decoded.PayloadUtf8);
    }

    [Fact]
    public void MdnsPacket_BuildsPtrQueryAndParsesCastResponse()
    {
        var query = MdnsPacket.BuildPtrQuery();
        Assert.True(query.Length > 12);
        // QDCOUNT = 1
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4, 2)));

        // Build a synthetic mDNS response containing PTR, SRV, TXT, and A records.
        var response = BuildSyntheticCastMdnsResponse(
            instance: "Living-room-speaker._googlecast._tcp.local",
            targetHost: "soundbar.local",
            port: 8009,
            ipBytes: [192, 168, 1, 50],
            txtEntries: ["id=abc123", "fn=Living room speaker", "md=Speaker"]);

        var parsed = MdnsPacket.TryParseResponse(response);
        Assert.NotNull(parsed);

        var registry = new MdnsSpeakerRegistry();
        Assert.True(registry.ApplyPacket(parsed));

        var speaker = Assert.Single(registry.Speakers);
        Assert.Equal("abc123", speaker.Id);
        Assert.Equal("Living room speaker", speaker.Name);
        Assert.Equal("192.168.1.50", speaker.Host);
        Assert.Equal(8009, speaker.Port);
        Assert.False(speaker.IsGroup);
    }

    private static byte[] BuildSyntheticCastMdnsResponse(
        string instance,
        string targetHost,
        ushort port,
        byte[] ipBytes,
        string[] txtEntries)
    {
        using var ms = new MemoryStream();
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header[2..4], 0x8400); // Response, authoritative
        BinaryPrimitives.WriteUInt16BigEndian(header[6..8], 4);      // ANCOUNT = 4
        ms.Write(header);

        // 1. PTR: _googlecast._tcp.local -> instance
        WriteRecord(ms, MdnsPacket.GoogleCastService, 12, 120, EncodeName(instance));

        // 2. SRV: instance -> priority(0), weight(0), port, targetHost
        using (var srvData = new MemoryStream())
        {
            Span<byte> srvHead = stackalloc byte[6];
            BinaryPrimitives.WriteUInt16BigEndian(srvHead[4..6], port);
            srvData.Write(srvHead);
            var targetBytes = EncodeName(targetHost);
            srvData.Write(targetBytes);
            WriteRecord(ms, instance, 33, 120, srvData.ToArray());
        }

        // 3. TXT: instance -> key=value entries
        using (var txtData = new MemoryStream())
        {
            foreach (var entry in txtEntries)
            {
                var bytes = Encoding.UTF8.GetBytes(entry);
                txtData.WriteByte((byte)bytes.Length);
                txtData.Write(bytes);
            }

            WriteRecord(ms, instance, 16, 120, txtData.ToArray());
        }

        // 4. A: targetHost -> IPv4
        WriteRecord(ms, targetHost, 1, 120, ipBytes);

        return ms.ToArray();
    }

    private static void WriteRecord(MemoryStream ms, string name, ushort type, uint ttl, byte[] rdata)
    {
        var nameBytes = EncodeName(name);
        ms.Write(nameBytes);

        Span<byte> meta = stackalloc byte[10];
        BinaryPrimitives.WriteUInt16BigEndian(meta[0..2], type);
        BinaryPrimitives.WriteUInt16BigEndian(meta[2..4], 1); // IN
        BinaryPrimitives.WriteUInt32BigEndian(meta[4..8], ttl);
        BinaryPrimitives.WriteUInt16BigEndian(meta[8..10], (ushort)rdata.Length);
        ms.Write(meta);
        ms.Write(rdata);
    }

    private static byte[] EncodeName(string name)
    {
        using var ms = new MemoryStream();
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }

        ms.WriteByte(0);
        return ms.ToArray();
    }

    private sealed class OneByteAtATimeStream : Stream
    {
        private readonly byte[] _data;
        private int _pos;

        public OneByteAtATimeStream(byte[] data) => _data = data;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _data.Length || count == 0)
            {
                return 0;
            }

            buffer[offset] = _data[_pos++];
            return 1;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_pos >= _data.Length || buffer.IsEmpty)
            {
                return ValueTask.FromResult(0);
            }

            buffer.Span[0] = _data[_pos++];
            return ValueTask.FromResult(1);
        }
    }
}

using System.Buffers.Binary;
using System.Text;

namespace Lumen.Music;

internal enum CastPayloadType
{
    String = 0,
    Binary = 1,
}

internal sealed record CastMessage(
    string SourceId,
    string DestinationId,
    string Namespace,
    string? PayloadUtf8 = null,
    byte[]? PayloadBinary = null,
    CastPayloadType PayloadType = CastPayloadType.String,
    int ProtocolVersion = 0);

/// <summary>
/// Hand-written protobuf encoder/decoder and 4-byte big-endian frame codec
/// for Google Cast v2 <c>CastMessage</c> (cast_channel.proto).
/// </summary>
internal static class CastProtobuf
{
    public const int MaxFrameSize = 1024 * 1024;

    private const int WireTypeVarint = 0;
    private const int WireTypeFixed64 = 1;
    private const int WireTypeLengthDelimited = 2;
    private const int WireTypeFixed32 = 5;

    public static byte[] Encode(CastMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var ms = new MemoryStream(128);

        // Field 1: required ProtocolVersion protocol_version = 1 (varint, always emitted in proto2)
        WriteTag(ms, 1, WireTypeVarint);
        WriteVarint(ms, (ulong)(uint)message.ProtocolVersion);

        // Field 2: required string source_id = 2
        WriteStringField(ms, 2, message.SourceId);

        // Field 3: required string destination_id = 3
        WriteStringField(ms, 3, message.DestinationId);

        // Field 4: required string namespace = 4
        WriteStringField(ms, 4, message.Namespace);

        // Field 5: required PayloadType payload_type = 5 (varint, always emitted in proto2)
        WriteTag(ms, 5, WireTypeVarint);
        WriteVarint(ms, (ulong)(uint)message.PayloadType);

        // Field 6: optional string payload_utf8 = 6
        if (message.PayloadUtf8 is not null)
        {
            WriteStringField(ms, 6, message.PayloadUtf8);
        }

        // Field 7: optional bytes payload_binary = 7
        if (message.PayloadBinary is not null)
        {
            WriteTag(ms, 7, WireTypeLengthDelimited);
            WriteVarint(ms, (ulong)message.PayloadBinary.Length);
            ms.Write(message.PayloadBinary, 0, message.PayloadBinary.Length);
        }

        return ms.ToArray();
    }

    public static byte[] EncodeFrame(CastMessage message)
    {
        var payload = Encode(message);
        if (payload.Length > MaxFrameSize)
        {
            throw new InvalidDataException($"Cast message size {payload.Length} exceeds maximum frame size {MaxFrameSize}.");
        }

        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(0, 4), (uint)payload.Length);
        payload.CopyTo(frame, 4);
        return frame;
    }

    public static CastMessage Decode(ReadOnlySpan<byte> data)
    {
        var protocolVersion = 0;
        string? sourceId = null;
        string? destinationId = null;
        string? ns = null;
        var payloadType = CastPayloadType.String;
        string? payloadUtf8 = null;
        byte[]? payloadBinary = null;

        var offset = 0;
        while (offset < data.Length)
        {
            var tag = ReadVarint(data, ref offset);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            if (fieldNumber <= 0)
            {
                throw new InvalidDataException($"Invalid protobuf field number {fieldNumber}.");
            }

            switch (fieldNumber)
            {
                case 1:
                    ExpectWireType(fieldNumber, wireType, WireTypeVarint);
                    protocolVersion = checked((int)ReadVarint(data, ref offset));
                    break;
                case 2:
                    ExpectWireType(fieldNumber, wireType, WireTypeLengthDelimited);
                    sourceId = ReadString(data, ref offset);
                    break;
                case 3:
                    ExpectWireType(fieldNumber, wireType, WireTypeLengthDelimited);
                    destinationId = ReadString(data, ref offset);
                    break;
                case 4:
                    ExpectWireType(fieldNumber, wireType, WireTypeLengthDelimited);
                    ns = ReadString(data, ref offset);
                    break;
                case 5:
                    ExpectWireType(fieldNumber, wireType, WireTypeVarint);
                    payloadType = (CastPayloadType)checked((int)ReadVarint(data, ref offset));
                    break;
                case 6:
                    ExpectWireType(fieldNumber, wireType, WireTypeLengthDelimited);
                    payloadUtf8 = ReadString(data, ref offset);
                    break;
                case 7:
                    ExpectWireType(fieldNumber, wireType, WireTypeLengthDelimited);
                    payloadBinary = ReadBytes(data, ref offset);
                    break;
                default:
                    SkipField(data, ref offset, wireType);
                    break;
            }
        }

        if (sourceId is null || destinationId is null || ns is null)
        {
            throw new InvalidDataException("CastMessage is missing required fields (source_id, destination_id, or namespace).");
        }

        return new CastMessage(
            SourceId: sourceId,
            DestinationId: destinationId,
            Namespace: ns,
            PayloadUtf8: payloadUtf8,
            PayloadBinary: payloadBinary,
            PayloadType: payloadType,
            ProtocolVersion: protocolVersion);
    }

    public static async Task WriteFrameAsync(Stream stream, CastMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var frame = EncodeFrame(message);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<CastMessage?> ReadFrameAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var header = new byte[4];
        var totalRead = 0;
        while (totalRead < 4)
        {
            var read = await stream.ReadAsync(header.AsMemory(totalRead, 4 - totalRead), ct).ConfigureAwait(false);
            if (read == 0)
            {
                if (totalRead == 0)
                {
                    return null;
                }

                throw new EndOfStreamException("Unexpected end of stream while reading Cast frame header.");
            }

            totalRead += read;
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length == 0 || length > MaxFrameSize)
        {
            throw new InvalidDataException($"Invalid Cast frame length: {length}.");
        }

        var payload = new byte[(int)length];
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        return Decode(payload);
    }

    private static void WriteTag(MemoryStream ms, int fieldNumber, int wireType)
    {
        WriteVarint(ms, (ulong)((fieldNumber << 3) | wireType));
    }

    private static void WriteStringField(MemoryStream ms, int fieldNumber, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteTag(ms, fieldNumber, WireTypeLengthDelimited);
        WriteVarint(ms, (ulong)bytes.Length);
        ms.Write(bytes, 0, bytes.Length);
    }

    private static void WriteVarint(MemoryStream ms, ulong value)
    {
        while (value >= 0x80)
        {
            ms.WriteByte((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }

        ms.WriteByte((byte)value);
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int offset)
    {
        ulong result = 0;
        var shift = 0;

        while (true)
        {
            if (offset >= data.Length)
            {
                throw new InvalidDataException("Truncated varint in CastMessage.");
            }

            var b = data[offset++];
            result |= (ulong)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
            if (shift >= 64)
            {
                throw new InvalidDataException("Varint overflow in CastMessage.");
            }
        }
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int offset)
    {
        var slice = ReadLengthDelimited(data, ref offset);
        return Encoding.UTF8.GetString(slice);
    }

    private static byte[] ReadBytes(ReadOnlySpan<byte> data, ref int offset)
    {
        var slice = ReadLengthDelimited(data, ref offset);
        return slice.ToArray();
    }

    private static ReadOnlySpan<byte> ReadLengthDelimited(ReadOnlySpan<byte> data, ref int offset)
    {
        var lengthUlong = ReadVarint(data, ref offset);
        if (lengthUlong > (ulong)(data.Length - offset))
        {
            throw new InvalidDataException($"Length-delimited field length {lengthUlong} exceeds remaining buffer.");
        }

        var length = (int)lengthUlong;
        var slice = data.Slice(offset, length);
        offset += length;
        return slice;
    }

    private static void SkipField(ReadOnlySpan<byte> data, ref int offset, int wireType)
    {
        switch (wireType)
        {
            case WireTypeVarint:
                _ = ReadVarint(data, ref offset);
                break;
            case WireTypeFixed64:
                Advance(data.Length, ref offset, 8);
                break;
            case WireTypeLengthDelimited:
                _ = ReadLengthDelimited(data, ref offset);
                break;
            case WireTypeFixed32:
                Advance(data.Length, ref offset, 4);
                break;
            default:
                throw new InvalidDataException($"Unsupported protobuf wire type {wireType}.");
        }
    }

    private static void Advance(int totalLength, ref int offset, int count)
    {
        if (count > totalLength - offset)
        {
            throw new InvalidDataException("Unexpected end of buffer while skipping protobuf field.");
        }

        offset += count;
    }

    private static void ExpectWireType(int fieldNumber, int actual, int expected)
    {
        if (actual != expected)
        {
            throw new InvalidDataException($"Unexpected wire type {actual} for field {fieldNumber} (expected {expected}).");
        }
    }
}

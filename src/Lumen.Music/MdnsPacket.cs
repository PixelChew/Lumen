using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace Lumen.Music;

internal sealed record MdnsPtrRecord(string Name, string DomainName, uint Ttl);
internal sealed record MdnsSrvRecord(string Name, string Target, int Port, uint Ttl);
internal sealed record MdnsTxtRecord(string Name, IReadOnlyDictionary<string, string> Properties, uint Ttl);
internal sealed record MdnsARecord(string Name, string Address, uint Ttl);

internal sealed record MdnsParsedPacket(
    IReadOnlyList<MdnsPtrRecord> PtrRecords,
    IReadOnlyList<MdnsSrvRecord> SrvRecords,
    IReadOnlyList<MdnsTxtRecord> TxtRecords,
    IReadOnlyList<MdnsARecord> ARecords);

/// <summary>
/// Minimal RFC 6762 / RFC 1035 mDNS packet builder and parser for discovering
/// Google Cast devices on <c>_googlecast._tcp.local</c>.
/// </summary>
internal static class MdnsPacket
{
    public const string GoogleCastService = "_googlecast._tcp.local";
    public const int MdnsPort = 5353;
    public static readonly IPAddress MulticastAddress = IPAddress.Parse("224.0.0.251");

    private const ushort TypeA = 1;
    private const ushort TypePtr = 12;
    private const ushort TypeTxt = 16;
    private const ushort TypeSrv = 33;
    private const ushort ClassIn = 1;
    private const int MaxCompressionJumps = 16;

    public static byte[] BuildPtrQuery(string serviceName = GoogleCastService)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        using var ms = new MemoryStream(64);
        // Header: ID=0, Flags=0 (standard query), QDCOUNT=1, AN/NS/AR=0
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header[4..6], 1);
        ms.Write(header);

        // QNAME
        var labels = serviceName.TrimEnd('.').Split('.');
        foreach (var label in labels)
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            if (bytes.Length is 0 or > 63)
            {
                throw new ArgumentException($"Invalid DNS label '{label}' in '{serviceName}'.", nameof(serviceName));
            }

            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes, 0, bytes.Length);
        }

        ms.WriteByte(0);

        // QTYPE = PTR (12), QCLASS = IN (1)
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(tail[0..2], TypePtr);
        BinaryPrimitives.WriteUInt16BigEndian(tail[2..4], ClassIn);
        ms.Write(tail);

        return ms.ToArray();
    }

    public static MdnsParsedPacket? TryParseResponse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12)
        {
            return null;
        }

        var flags = BinaryPrimitives.ReadUInt16BigEndian(packet[2..4]);
        // QR bit (0x8000) must be 1 for a response.
        if ((flags & 0x8000) == 0)
        {
            return null;
        }

        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]);
        var anCount = BinaryPrimitives.ReadUInt16BigEndian(packet[6..8]);
        var nsCount = BinaryPrimitives.ReadUInt16BigEndian(packet[8..10]);
        var arCount = BinaryPrimitives.ReadUInt16BigEndian(packet[10..12]);

        var offset = 12;

        // Skip questions.
        for (var i = 0; i < qdCount; i++)
        {
            if (!TryReadName(packet, ref offset, out _))
            {
                return null;
            }

            if (offset + 4 > packet.Length)
            {
                return null;
            }

            offset += 4;
        }

        var ptrRecords = new List<MdnsPtrRecord>();
        var srvRecords = new List<MdnsSrvRecord>();
        var txtRecords = new List<MdnsTxtRecord>();
        var aRecords = new List<MdnsARecord>();

        var totalRecords = anCount + nsCount + arCount;
        for (var i = 0; i < totalRecords; i++)
        {
            if (!TryReadName(packet, ref offset, out var name))
            {
                break;
            }

            if (offset + 10 > packet.Length)
            {
                break;
            }

            var type = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            // Skip class (2 bytes); cache-flush bit is 0x8000.
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(offset + 4, 4));
            var rdLength = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 8, 2));
            offset += 10;

            if (offset + rdLength > packet.Length)
            {
                break;
            }

            var rdataStart = offset;
            var rdataEnd = offset + rdLength;
            offset = rdataEnd;

            switch (type)
            {
                case TypePtr:
                {
                    var rOff = rdataStart;
                    if (TryReadName(packet, ref rOff, out var domainName))
                    {
                        ptrRecords.Add(new MdnsPtrRecord(name, domainName, ttl));
                    }

                    break;
                }
                case TypeSrv:
                {
                    if (rdLength >= 6)
                    {
                        var port = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(rdataStart + 4, 2));
                        var rOff = rdataStart + 6;
                        if (TryReadName(packet, ref rOff, out var target))
                        {
                            srvRecords.Add(new MdnsSrvRecord(name, target, port, ttl));
                        }
                    }

                    break;
                }
                case TypeTxt:
                {
                    var props = ParseTxt(packet.Slice(rdataStart, rdLength));
                    txtRecords.Add(new MdnsTxtRecord(name, props, ttl));
                    break;
                }
                case TypeA:
                {
                    if (rdLength == 4)
                    {
                        var ip = new IPAddress(packet.Slice(rdataStart, 4)).ToString();
                        aRecords.Add(new MdnsARecord(name, ip, ttl));
                    }

                    break;
                }
            }
        }

        return new MdnsParsedPacket(ptrRecords, srvRecords, txtRecords, aRecords);
    }

    private static Dictionary<string, string> ParseTxt(ReadOnlySpan<byte> rdata)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;
        while (offset < rdata.Length)
        {
            var len = rdata[offset++];
            if (len == 0)
            {
                continue;
            }

            if (offset + len > rdata.Length)
            {
                break;
            }

            var entry = Encoding.UTF8.GetString(rdata.Slice(offset, len));
            offset += len;

            var eq = entry.IndexOf('=');
            if (eq > 0)
            {
                var key = entry[..eq];
                var value = entry[(eq + 1)..];
                result[key] = value;
            }
        }

        return result;
    }

    private static bool TryReadName(ReadOnlySpan<byte> packet, ref int offset, out string name)
    {
        var sb = new StringBuilder(64);
        var cursor = offset;
        var jumped = false;
        var jumps = 0;

        while (true)
        {
            if (cursor >= packet.Length)
            {
                name = string.Empty;
                return false;
            }

            var len = packet[cursor];
            if (len == 0)
            {
                cursor++;
                if (!jumped)
                {
                    offset = cursor;
                }

                name = sb.ToString();
                return true;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (cursor + 1 >= packet.Length || ++jumps > MaxCompressionJumps)
                {
                    name = string.Empty;
                    return false;
                }

                var pointer = ((len & 0x3F) << 8) | packet[cursor + 1];
                if (pointer >= packet.Length)
                {
                    name = string.Empty;
                    return false;
                }

                if (!jumped)
                {
                    offset = cursor + 2;
                    jumped = true;
                }

                cursor = pointer;
                continue;
            }

            if ((len & 0xC0) != 0)
            {
                name = string.Empty;
                return false;
            }

            cursor++;
            if (cursor + len > packet.Length)
            {
                name = string.Empty;
                return false;
            }

            if (sb.Length > 0)
            {
                sb.Append('.');
            }

            sb.Append(Encoding.UTF8.GetString(packet.Slice(cursor, len)));
            cursor += len;
        }
    }
}

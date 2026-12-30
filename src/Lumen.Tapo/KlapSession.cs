using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Lumen.Tapo;

/// <summary>TP-Link SMART KLAP v2 session. The derived account credential is sensitive and must be
/// protected like a password. SHA-1 here is required by the device protocol, not used to store passwords.</summary>
internal sealed class KlapSession
{
    private readonly byte[] _key;
    private readonly byte[] _ivPrefix;
    private readonly byte[] _signatureKey;
    private int _sequence;

    public KlapSession(byte[] local, byte[] remote, byte[] auth)
    {
        var material = local.Concat(remote).Concat(auth).ToArray();
        _key = Derive("lsk", material)[..16];
        var iv = Derive("iv", material);
        _ivPrefix = iv[..12];
        _sequence = BinaryPrimitives.ReadInt32BigEndian(iv.AsSpan(28, 4));
        _signatureKey = Derive("ldk", material)[..28];
    }

    // These are the externally specified KLAP v2 primitives; see docs/lighting-providers.md.
    public static byte[] AuthHash(string username, string password) =>
        SHA256.HashData(SHA1.HashData(Encoding.UTF8.GetBytes(username))
            .Concat(SHA1.HashData(Encoding.UTF8.GetBytes(password))).ToArray());

    public static byte[] Challenge(byte[] first, byte[] second, byte[] auth) =>
        SHA256.HashData(first.Concat(second).Concat(auth).ToArray());

    private static byte[] Derive(string label, byte[] material) =>
        SHA256.HashData(Encoding.ASCII.GetBytes(label).Concat(material).ToArray());

    private byte[] Iv(int sequence)
    {
        var result = new byte[16];
        _ivPrefix.CopyTo(result, 0);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(12), sequence);
        return result;
    }

    private byte[] Signature(int sequence, ReadOnlySpan<byte> ciphertext)
    {
        var bytes = new byte[32 + ciphertext.Length];
        _signatureKey.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(28, 4), sequence);
        ciphertext.CopyTo(bytes.AsSpan(32));
        return SHA256.HashData(bytes);
    }

    public (byte[] Frame, int Sequence) Encrypt(byte[] plaintext)
    {
        _sequence = unchecked(_sequence + 1);
        using var aes = Aes.Create();
        aes.Key = _key;
        var encrypted = aes.EncryptCbc(plaintext, Iv(_sequence));
        return (Signature(_sequence, encrypted).Concat(encrypted).ToArray(), _sequence);
    }

    public byte[] Decrypt(byte[] frame, int sequence)
    {
        if (frame.Length < 48 || (frame.Length - 32) % 16 != 0
            || !CryptographicOperations.FixedTimeEquals(frame.AsSpan(0, 32), Signature(sequence, frame.AsSpan(32))))
            throw new CryptographicException("Invalid Tapo response signature");
        using var aes = Aes.Create();
        aes.Key = _key;
        return aes.DecryptCbc(frame.AsSpan(32), Iv(sequence));
    }
}

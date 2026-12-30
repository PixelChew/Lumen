using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Lumen.Meross;

/// <summary>
/// The signatures Meross expects. MD5 is weak, but it is what their service requires;
/// the real protection is the encrypted connection around it.
/// </summary>
internal static class MerossSigning
{
    // Not a secret: the same value is built into every Meross client.
    private const string HttpSalt = "23x17ahWarFH6w29";
    private const string NonceLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public static string Md5Hex(string text) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));

    public static string NewNonce() => RandomNumberGenerator.GetString(NonceLetters, 16);

    public static string NewMessageId() => Md5Hex(NewNonce());

    public static string SignHttp(long timestampMs, string nonce, string encodedParams) =>
        Md5Hex(string.Create(CultureInfo.InvariantCulture, $"{HttpSalt}{timestampMs}{nonce}{encodedParams}"));

    public static string SignMessage(string messageId, string key, long timestamp) =>
        Md5Hex(string.Create(CultureInfo.InvariantCulture, $"{messageId}{key}{timestamp}"));

    public static string MqttPassword(string userId, string key) => Md5Hex(userId + key);
}

using System.Security.Cryptography;
using System.Text;
using Lumen.Core;

namespace Lumen.App.Platform;

/// <summary>One small file per secret, encrypted by Windows so only this Windows user can read it.</summary>
internal sealed class SecretStore(string folder) : ISecretStore
{
    public string? Read(string name)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathOf(name)), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    public void Write(string name, string value)
    {
        Directory.CreateDirectory(folder);
        var path = PathOf(name);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        File.Move(temporary, path, overwrite: true);
    }

    public void Delete(string name)
    {
        if (File.Exists(PathOf(name))) File.Delete(PathOf(name));
    }

    private string PathOf(string name)
    {
        if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("Use only letters, numbers and dashes.", nameof(name));
        }
        return Path.Combine(folder, name + ".bin");
    }
}

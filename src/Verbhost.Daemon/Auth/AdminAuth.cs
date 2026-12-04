using System.Security.Cryptography;
using System.Text;

namespace Verbhost.Daemon.Auth;

/// <summary>Admin credential helpers — same SHA-256 approach as agent
/// tokens: the server only ever stores the hash.</summary>
public static class AdminAuth
{
    public static string Hash(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)))
            .ToLowerInvariant();

    public static bool Verify(string? secret, string? storedHashHex)
    {
        if (string.IsNullOrEmpty(storedHashHex) || secret is null)
            return false;
        byte[] known;
        try
        {
            known = Convert.FromHexString(storedHashHex);
        }
        catch (FormatException)
        {
            return false;
        }
        var presented = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return CryptographicOperations.FixedTimeEquals(presented, known);
    }

    /// <summary>A fresh 256-bit token, hex-encoded. Shown to the admin
    /// exactly once at mint/rotation time; only its hash is kept.</summary>
    public static string NewToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
}

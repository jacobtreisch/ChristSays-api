using System.Security.Cryptography;
using System.Text;

namespace ChristSays.Core.Common;

public static class Tokens
{
    /// <summary>A random URL-safe token (256 bits).</summary>
    public static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>A random 6-digit code for password resets.</summary>
    public static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    public static byte[] Sha256(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    public static string Sha256Hex(string value) => Convert.ToHexStringLower(Sha256(value));
}

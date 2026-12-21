using System.Security.Cryptography;
using System.Text;

namespace CodeScope.Infrastructure.Auth;

public static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string storedHash)
    {
        var parts = storedHash.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var iterations))
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }
}

public sealed class SessionTokenService
{
    private readonly byte[] _secret;

    public SessionTokenService(string? configuredSecret = null)
    {
        _secret = !string.IsNullOrWhiteSpace(configuredSecret)
            ? Encoding.UTF8.GetBytes(configuredSecret)
            : RandomNumberGenerator.GetBytes(32);
    }

    public string CreateToken(Guid userId, string username, string role)
    {
        var exp = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds();
        var payload = $"{userId:N}|{username}|{role}|{exp}";
        var payloadB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
        var sig = ComputeSignature(payloadB64);
        return $"{payloadB64}.{sig}";
    }

    public (Guid UserId, string Username, string Role)? ValidateToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var parts = token.Split('.');
        if (parts.Length != 2) return null;

        var expectedSig = ComputeSignature(parts[0]);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(parts[1]),
                Encoding.UTF8.GetBytes(expectedSig)))
            return null;

        try
        {
            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
            var fields = payload.Split('|');
            if (fields.Length != 4) return null;
            if (!long.TryParse(fields[3], out var exp) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp)
                return null;
            if (!Guid.TryParseExact(fields[0], "N", out var userId))
                return null;
            return (userId, fields[1], fields[2]);
        }
        catch
        {
            return null;
        }
    }

    private string ComputeSignature(string payloadB64)
    {
        using var hmac = new HMACSHA256(_secret);
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64)));
    }
}

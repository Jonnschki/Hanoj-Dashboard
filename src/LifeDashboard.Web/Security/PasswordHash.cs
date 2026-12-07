using System.Security.Cryptography;
using System.Text;

namespace LifeDashboard.Web.Security;

/// <summary>
/// Passwort-Hash für den einen Benutzer (PBKDF2-SHA256). Format ohne <c>$</c>, damit der Wert direkt in der .env
/// stehen kann (Docker Compose würde <c>$</c> als Variable lesen): <c>pbkdf2-sha256:Iterationen:Salt:Hash</c> (Base64Url).
/// </summary>
public static class PasswordHash
{
    public const int DefaultIterations = 600_000;
    private const string Prefix = "pbkdf2-sha256";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>Erzeugt einen neuen Hash mit zufälligem Salt.</summary>
    public static string Create(string password, int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"{Prefix}:{iterations}:{Base64Url(salt)}:{Base64Url(hash)}";
    }

    /// <summary>Prüft ein Passwort gegen einen gespeicherten Hash (zeitkonstant). Ungültige Hashes ergeben immer false.</summary>
    public static bool Verify(string? password, string? encoded)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        var parts = encoded.Trim().Split(':');
        if (parts.Length != 4 || parts[0] != Prefix || !int.TryParse(parts[1], out var iterations) || iterations < 1)
        {
            return false;
        }

        try
        {
            var salt = FromBase64Url(parts[2]);
            var expected = FromBase64Url(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>True, wenn der Wert wie ein Hash dieses Formats aussieht (für die Startprüfung).</summary>
    public static bool LooksValid(string? encoded)
        => encoded?.Trim().Split(':') is [Prefix, var it, { Length: > 0 }, { Length: > 0 }] && int.TryParse(it, out var n) && n > 0;

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '='));
    }
}

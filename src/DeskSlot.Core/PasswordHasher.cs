using System.Security.Cryptography;

namespace DeskSlot.Core;

/// <summary>PBKDF2-SHA256 with its own salt per password; passwords are never stored readable.</summary>
public static class PasswordHasher
{
    private const int Iterations = 600_000;
    private const string Prefix = "PBKDF2-SHA256";

    /// <summary>
    /// Bounds a stored hash must keep before PBKDF2 runs: a damaged or changed hash with an extreme number
    /// of iterations would otherwise cost minutes of CPU per login attempt, or throw. Never weaker than the hashes the app
    /// makes (600,000 since the start), at most about ten seconds of work.
    /// </summary>
    public const int MinIterations = Iterations;
    public const int MaxIterations = 10_000_000;
    public const int MinSaltBytes = 16, MaxSaltBytes = 64, MinHashBytes = 32, MaxHashBytes = 64;
    /// <summary>A longer stored value is never a hash of this app.</summary>
    public const int MaxStoredLength = 512;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        if (string.IsNullOrEmpty(stored) || stored.Length > MaxStoredLength) return false;
        var p = stored.Split('$');
        if (p.Length != 4 || p[0] != Prefix
            || !int.TryParse(p[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var iterations)
            || iterations < MinIterations || iterations > MaxIterations) return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(p[2]);
            expected = Convert.FromBase64String(p[3]);
        }
        catch (FormatException) { return false; }
        if (salt.Length < MinSaltBytes || salt.Length > MaxSaltBytes || expected.Length < MinHashBytes || expected.Length > MaxHashBytes) return false;
        var actual = Rfc2898DeriveBytes.Pbkdf2(password ?? "", salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Password policy: at least 14 characters, not the username, not too repetitive. Returns a Dutch message or null.</summary>
    public static string? CheckPolicy(string? password, string username)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 14) return "Het wachtwoord moet minimaal 14 tekens hebben.";
        if (!string.IsNullOrEmpty(username) && password.Contains(username, StringComparison.OrdinalIgnoreCase))
            return "Het wachtwoord mag de gebruikersnaam niet bevatten.";
        if (password.Distinct().Count() < 6) return "Het wachtwoord is te eenvoudig.";
        return null;
    }
}

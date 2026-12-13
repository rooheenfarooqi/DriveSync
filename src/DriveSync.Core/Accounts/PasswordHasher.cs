using System.Security.Cryptography;

namespace DriveSync.Core.Accounts;

/// <summary>
/// Passwords are stored as a PBKDF2-SHA256 hash with a random salt for each account, as the design's
/// implementation notes require. Plain passwords are never written to the database or to a log, and
/// checking one compares in constant time so a wrong password can't be guessed from how long it took.
/// </summary>
public static class PasswordHasher
{
    /// <summary>Well above the 100,000 the notes ask for, and still well under a tenth of a second.</summary>
    public const int Iterations = 210_000;
    public const int SaltBytes = 16;
    public const int HashBytes = 32;

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltBytes);

    public static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);

    /// <summary>Hashes a new password and gives back both halves to save.</summary>
    public static (byte[] Hash, byte[] Salt) Create(string password)
    {
        byte[] salt = NewSalt();
        return (Hash(password, salt), salt);
    }

    /// <summary>True when the password matches. Always takes the same time for a given hash length.</summary>
    public static bool Verify(string password, byte[] hash, byte[] salt)
    {
        if (hash.Length == 0 || salt.Length == 0) return false;
        byte[] attempt = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, hash.Length);
        return CryptographicOperations.FixedTimeEquals(attempt, hash);
    }

    private static readonly string[] Words = { "river", "cedar", "orbit", "lumen", "maple", "delta", "pixel", "amber" };

    /// <summary>A readable temporary password for a new account, like the prototype's "cedar-4821".</summary>
    public static string TemporaryPassword() =>
        Words[RandomNumberGenerator.GetInt32(Words.Length)] + "-" + RandomNumberGenerator.GetInt32(1000, 10000);

    /// <summary>A fresh admin sign-up code, like "DS-7FQ2-4183".</summary>
    public static string NewAdminCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var letters = new char[4];
        for (int i = 0; i < letters.Length; i++) letters[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        return "DS-" + new string(letters) + "-" + RandomNumberGenerator.GetInt32(1000, 10000);
    }
}

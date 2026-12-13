using System.Text.RegularExpressions;

namespace DriveSync.Core.Accounts;

/// <summary>
/// Validation for the sign-in, sign-up, Add person and Edit person forms, with the prototype's wording
/// word for word. Keeping it here means the pages and the unit tests check the same rules.
/// </summary>
public static partial class AccountRules
{
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^[A-Za-z]:\\[^<>:""|?*]+$")]
    private static partial Regex FolderPathPattern();

    public static bool IsEmail(string value) => EmailPattern().IsMatch(value.Trim());

    // ---- Sign in ----

    /// <summary>The Email field on Sign in. Null when it is fine.</summary>
    public static string? SignInEmail(string email)
    {
        string v = email.Trim();
        if (v.Length == 0) return "Enter your email address.";
        if (!IsEmail(v)) return "Enter an email address like name@company.com.";
        return null;
    }

    /// <summary>The Password field on Sign in.</summary>
    public static string? SignInPassword(string password) =>
        password.Length == 0 ? "Enter your password." : null;

    /// <summary>One combined message, so it never says which half was wrong.</summary>
    public const string SignInNoMatch = "That email and password don't match an account. Check them and try again.";
    public const string SignInDisabled = "This account is turned off. Ask your DriveSync admin to turn it back on.";
    public const string ForgotPassword = "Ask your DriveSync admin to reset it. They can set a temporary password from People.";

    // ---- Sign up ----

    public static string? FullName(string name) =>
        name.Trim().Length < 2 ? "Enter your full name." : null;

    public static string? PersonName(string name) =>
        name.Trim().Length < 2 ? "Enter their full name." : null;

    /// <summary>The Work email field. <paramref name="inUse"/> is checked after the format.</summary>
    public static string? SignUpEmail(string email, bool inUse)
    {
        if (!IsEmail(email)) return "Enter an email address like name@company.com.";
        if (inUse) return "An account with this email already exists. Sign in instead.";
        return null;
    }

    /// <summary>The Email field of Add person / Edit person.</summary>
    public static string? PersonEmail(string email, bool inUse)
    {
        if (!IsEmail(email)) return "Enter an email address like name@company.com.";
        if (inUse) return "Someone already uses this email.";
        return null;
    }

    public static string? Password(string password) =>
        password.Length < 8 || !(Regex.IsMatch(password, "[a-zA-Z]") && Regex.IsMatch(password, @"\d"))
            ? "Use at least 8 characters, including a letter and a number."
            : null;

    public static string? ConfirmPassword(string password, string confirm) =>
        confirm.Length == 0 || password != confirm ? "The passwords don't match." : null;

    public const string DesignationRequired = "Choose your designation.";
    public const string DesignationHint = "Pick the closest match. Your admin can change it later.";
    public const string AdminCodeWrong = "That admin code isn't right. Ask an existing admin for the current code.";

    /// <summary>The admin code is compared without case, as in the prototype.</summary>
    public static bool AdminCodeMatches(string typed, string expected) =>
        typed.Trim().Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase);

    // ---- Password strength meter (4 segments and its hint) ----

    /// <summary>How many of the four strength segments light up, 0–4.</summary>
    public static int Strength(string password)
    {
        if (password.Length == 0) return 0;
        int score = 0;
        if (password.Length >= 8) score++;
        if (Regex.IsMatch(password, "[a-zA-Z]") && Regex.IsMatch(password, @"\d")) score++;
        if (Regex.IsMatch(password, "[^a-zA-Z0-9]") || (Regex.IsMatch(password, "[A-Z]") && Regex.IsMatch(password, "[a-z]"))) score++;
        if (password.Length >= 12) score++;
        return score;
    }

    /// <summary>The sentence under the strength meter.</summary>
    public static string StrengthHint(string password)
    {
        if (password.Length == 0) return "";
        int score = Strength(password);
        return score < 2 ? "Use 8 or more characters with letters and numbers."
            : score < 4 ? "Good. Longer is stronger."
            : "Strong password.";
    }

    // ---- "Another folder" on the Choose folders step ----

    public sealed record FolderPathResult(string? Path, string? Error);

    /// <summary>Checks a typed folder path with the prototype's rules and messages.</summary>
    public static FolderPathResult SharedFolderPath(string input, IEnumerable<string> alreadyListed)
    {
        string v = input.Trim().Replace('/', '\\').TrimEnd('\\');
        if (!FolderPathPattern().IsMatch(v))
            return new FolderPathResult(null, @"Use a full folder path that starts with a drive letter, like D:\Work.");
        if (alreadyListed.Any(p => string.Equals(p, v, StringComparison.OrdinalIgnoreCase)))
            return new FolderPathResult(null, "That folder is already in the list.");
        return new FolderPathResult(v, null);
    }

    public const string PickAtLeastOneFolder = "Tick at least one folder, or go back and choose Not Now.";
}

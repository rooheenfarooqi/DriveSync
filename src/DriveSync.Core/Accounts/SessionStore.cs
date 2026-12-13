using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace DriveSync.Core.Accounts;

/// <summary>
/// "Keep me signed in". A 32-byte random token is made at sign-in, protected with Windows DPAPI for the
/// current user and saved in the database, so only this Windows account can read it back — copying the
/// database to another PC does not carry the session with it. Signing out deletes it.
/// </summary>
public sealed class SessionStore
{
    private static readonly byte[] Entropy = { 0x44, 0x72, 0x69, 0x76, 0x65, 0x53, 0x79, 0x6E, 0x63, 0x53, 0x65, 0x73, 0x73, 0x69, 0x6F, 0x6E };
    private readonly AccountStore _store;

    public SessionStore(AccountStore store) => _store = store;

    /// <summary>The account to sign in again on start-up, or null when there is no saved session.</summary>
    public int? Restore()
    {
        (int UserId, byte[] Token)? saved = _store.LoadSession();
        if (saved == null) return null;
        try
        {
            byte[] token = Unprotect(saved.Value.Token);
            // The token itself carries no claims; being able to unprotect it is the proof.
            return token.Length == 32 ? saved.Value.UserId : null;
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            // Another Windows account, or a restored profile: the session is simply gone.
            _store.ClearSession();
            return null;
        }
    }

    /// <summary>Starts a remembered session for this account.</summary>
    public void Remember(int userId)
    {
        byte[] token = RandomNumberGenerator.GetBytes(32);
        try
        {
            _store.SaveSession(userId, Protect(token));
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            // Without DPAPI there is no safe way to keep it, so the session just lasts until DriveSync closes.
            _store.ClearSession();
        }
    }

    public void Forget() => _store.ClearSession();

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectCore(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectCore(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);

    private static byte[] Protect(byte[] data) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ProtectCore(data) : throw new PlatformNotSupportedException();

    private static byte[] Unprotect(byte[] data) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? UnprotectCore(data) : throw new PlatformNotSupportedException();
}

using System.Security.Cryptography;
using System.Text;

internal sealed partial class ProtocolRouter
{
    private const ulong SessionIdleSeconds = 30 * 60;
    private const ulong SessionMaximumSeconds = 24 * 60 * 60;
    private sealed record PlayerSession(uint Uid, ulong IssuedAt, ulong IdleUntil);
    private readonly Dictionary<uint, string> secureSessions = [];

    internal static string HashExternalCredential(string credential) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential)));

    private LocalPlayer? AuthorizeExternalAccount(string account, string? credential)
    {
        if (account.Length > 128 || credential is not { Length: 64 }) return null;
        var player = store.All().FirstOrDefault(candidate => candidate.Account == account);
        if (player?.ExternalCredentialHash is not { Length: 64 } hash) return null;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash),
            Encoding.ASCII.GetBytes(HashExternalCredential(credential))) ? player : null;
    }

    private bool CurrentCredential(ConnectionState connection) => !RequiresExternalCredential ||
        (connection.LoginCredential != null && connection.LoginCredential == connection.Player?.ExternalCredentialHash);

    private string IssueSession(uint uid)
    {
        ulong now = Now;
        var key = RandomNumberGenerator.GetHexString(32);
        if (RequiresExternalCredential)
        {
            RevokeExternalSession(uid);
            secureSessions.Add(uid, key);
        }
        sessions.Add(key, new PlayerSession(uid, now, now + SessionIdleSeconds));
        return key;
    }

    private bool ValidateSession(string? key, uint uid)
    {
        if (key is not { Length: 32 } || !sessions.TryGetValue(key, out var session) || session.Uid != uid) return false;
        if (!RequiresExternalCredential) return true;
        ulong now = Now;
        if (now >= session.IdleUntil || now >= session.IssuedAt + SessionMaximumSeconds)
        {
            RevokeExternalSession(uid);
            return false;
        }
        sessions[key] = session with { IdleUntil = now + SessionIdleSeconds };
        return true;
    }

    internal void RevokeExternalSession(uint uid)
    {
        if (secureSessions.Remove(uid, out string? key)) sessions.Remove(key);
    }
}

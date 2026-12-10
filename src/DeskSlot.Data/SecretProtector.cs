using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace DeskSlot.Data;

public enum SecretStatus { NotSet, Readable, Unreadable }

public sealed record SecretReadResult(SecretStatus Status, string? Value = null);

/// <summary>
/// Encrypts and decrypts secrets (later: the ADFS client secret) with Data Protection. A value that can no longer be
/// decrypted (other server, lost or damaged keys folder) gives Unreadable instead of an exception, and one log warning
/// per secret name; the value itself is never logged.
/// </summary>
public sealed class SecretProtector(IDataProtectionProvider provider, ILogger<SecretProtector> logger)
{
    // Fixed name: never change after the first installation (the stored secrets become unreadable).
    public const string Purpose = "DeskSlot.Secrets.v1";
    private readonly ConcurrentDictionary<string, bool> _warned = new(StringComparer.Ordinal);

    public string Protect(string name, string value) => provider.CreateProtector(Purpose, name).Protect(value);

    public SecretReadResult Unprotect(string name, string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return new SecretReadResult(SecretStatus.NotSet);
        try
        {
            return new SecretReadResult(SecretStatus.Readable, provider.CreateProtector(Purpose, name).Unprotect(protectedValue));
        }
        catch (CryptographicException)
        {
            if (_warned.TryAdd(name, true)) logger.LogWarning(StartupText.SecretUnreadable, name);
            return new SecretReadResult(SecretStatus.Unreadable);
        }
    }
}

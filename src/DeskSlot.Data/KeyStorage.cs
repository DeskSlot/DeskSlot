using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeskSlot.Data;

/// <summary>Key files in a folder. Storing is left to the standard file repository; reading skips a file that is not
/// valid XML (with a log warning) instead of failing for all keys. Files are never deleted.</summary>
public sealed class TolerantKeyRepository(DirectoryInfo folder, ILoggerFactory logs) : IXmlRepository
{
    private readonly FileSystemXmlRepository _inner = new(folder, logs);
    private readonly ILogger _log = logs.CreateLogger<TolerantKeyRepository>();

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var result = new List<XElement>();
        if (!folder.Exists) return result;
        foreach (var file in folder.EnumerateFiles("*.xml"))
        {
            try { result.Add(XElement.Load(file.FullName)); }
            catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(StartupText.KeyFileDamaged, file.FullName, e.Message);
            }
        }
        return result;
    }

    public void StoreElement(XElement element, string friendlyName) => _inner.StoreElement(element, friendlyName);
}

public enum PlatformVerdict { Ok, WarnUnencrypted, Refuse }

/// <summary>
/// Data Protection keys (login cookie, encrypted secrets) kept on disk in the keys folder next to the database,
/// so they survive a restart or app pool recycle. On Windows the key files are encrypted with machine-level DPAPI:
/// any account on that server that can READ the folder can decrypt them, so their protection rests on the folder rights.
/// </summary>
public static class KeyStorage
{
    /// <summary>Fixed, so the keys do not depend on the program folder. Never change it: all keys would become unusable.</summary>
    // Fixed name: never change after the first installation (secrets become unreadable and all sessions end).
    public const string ApplicationName = "DeskSlot";

    public static IDataProtectionBuilder AddPersistentKeys(this IServiceCollection services, string keysFolder)
    {
        var builder = services.AddDataProtection().SetApplicationName(ApplicationName);
        // Like PersistKeysToFileSystem, but a damaged key file is skipped instead of breaking every login.
        services.AddOptions<KeyManagementOptions>().Configure<ILoggerFactory>((o, logs) =>
            o.XmlRepository = new TolerantKeyRepository(new DirectoryInfo(keysFolder), logs));
        if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi(protectToLocalMachine: true);
        return builder;
    }

    /// <summary>Outside Windows the keys would be stored unencrypted: refused, except in Development (warning).</summary>
    public static PlatformVerdict CheckPlatform(bool isWindows, bool isDevelopment) =>
        isWindows ? PlatformVerdict.Ok : isDevelopment ? PlatformVerdict.WarnUnencrypted : PlatformVerdict.Refuse;

    /// <summary>Encrypts and decrypts a test value, so the first key is made at startup and a key problem shows at once.
    /// Returns null when it works, otherwise the error. Unreadable old keys are no problem: a new key is made.</summary>
    public static string? SelfTest(IDataProtectionProvider provider)
    {
        try
        {
            var protector = provider.CreateProtector("DeskSlot.StartupSelfTest");
            return protector.Unprotect(protector.Protect("ok")) == "ok" ? null : "unexpected result";
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }
}

using System.Security.AccessControl;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>A temporary folder, removed afterwards.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"deskslot-keys-{Guid.NewGuid():N}");

    public TempFolder() => Directory.CreateDirectory(Path);

    public string Sub(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Collects log warnings, to check that an unreadable secret is logged once.</summary>
internal sealed class WarningCollector : ILoggerProvider, ILogger
{
    public List<string> Warnings { get; } = [];
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Warning && state?.ToString()?.Contains("geheim") == true) Warnings.Add(formatter(state, exception));
    }
    public void Dispose() { }
}

public class KeyStorageTests
{
    // The purpose the cookie handler uses for scheme AdminCookie (LocalAuth.Scheme), so this is the real cookie format.
    private static IDataProtector CookieProtector(IServiceProvider sp) => sp.GetRequiredService<IDataProtectionProvider>()
        .CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "AdminCookie", "v2");

    /// <summary>One "host instance": its own service provider, configured as the app does it.</summary>
    private static ServiceProvider Instance(string keysFolder, WarningCollector? log = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => { if (log != null) b.AddProvider(log); });
        services.AddPersistentKeys(keysFolder);
        services.AddSingleton<SecretProtector>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void A_second_instance_with_the_same_keys_folder_reads_the_login_cookie_and_the_secret()
    {
        using var t = new TempFolder();
        var keys = t.Sub("keys");
        string cookie, secret;
        using (var first = Instance(keys))
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "beheerder")], "AdminCookie"));
            cookie = new TicketDataFormat(CookieProtector(first)).Protect(new AuthenticationTicket(principal, "AdminCookie"));
            secret = first.GetRequiredService<SecretProtector>().Protect("adfsClientSecret", "voorbeeld-geheim");
        }
        using var second = Instance(keys);
        var ticket = new TicketDataFormat(CookieProtector(second)).Unprotect(cookie);
        Assert.Equal("beheerder", ticket?.Principal.Identity?.Name);
        var read = second.GetRequiredService<SecretProtector>().Unprotect("adfsClientSecret", secret);
        Assert.Equal(SecretStatus.Readable, read.Status);
        Assert.Equal("voorbeeld-geheim", read.Value);
    }

    [Fact]
    public void Keys_are_stored_as_files_and_on_Windows_encrypted_with_DPAPI()
    {
        using var t = new TempFolder();
        var keys = t.Sub("keys");
        using (var sp = Instance(keys)) Assert.Null(KeyStorage.SelfTest(sp.GetRequiredService<IDataProtectionProvider>()));
        var files = Directory.GetFiles(keys, "key-*.xml");
        Assert.NotEmpty(files);
        if (OperatingSystem.IsWindows())
            Assert.All(files, f => Assert.Contains("DpapiXmlDecryptor", File.ReadAllText(f)));
    }

    [Fact]
    public void The_application_name_is_fixed_so_keys_do_not_depend_on_the_program_folder()
    {
        using var t = new TempFolder();
        using var sp = Instance(t.Sub("keys"));
        Assert.Equal("DeskSlot", sp.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);
    }

    [Fact]
    public void A_value_from_an_empty_keys_folder_is_unreadable_logged_once_and_new_secrets_still_work()
    {
        using var t = new TempFolder();
        string secret;
        using (var old = Instance(t.Sub("keys-old")))
            secret = old.GetRequiredService<SecretProtector>().Protect("adfsClientSecret", "voorbeeld-geheim");
        var log = new WarningCollector();
        using var sp = Instance(t.Sub("keys-new"), log);
        var protector = sp.GetRequiredService<SecretProtector>();
        Assert.Equal(SecretStatus.Unreadable, protector.Unprotect("adfsClientSecret", secret).Status);
        Assert.Equal(SecretStatus.Unreadable, protector.Unprotect("adfsClientSecret", secret).Status);
        var warning = Assert.Single(log.Warnings);
        Assert.Contains("adfsClientSecret", warning);
        Assert.DoesNotContain("voorbeeld-geheim", warning);
        Assert.Equal("nieuw", protector.Unprotect("adfsClientSecret", protector.Protect("adfsClientSecret", "nieuw")).Value);
    }

    [Fact]
    public void A_damaged_key_file_makes_old_values_unreadable_without_a_crash()
    {
        using var t = new TempFolder();
        var keys = t.Sub("keys");
        string secret;
        using (var first = Instance(keys))
            secret = first.GetRequiredService<SecretProtector>().Protect("adfsClientSecret", "voorbeeld-geheim");
        // Damage the encrypted key material, as after a copy from another server or a broken file.
        foreach (var f in Directory.GetFiles(keys, "key-*.xml"))
            File.WriteAllText(f, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(f), "<value>[^<]*</value>", "<value>AAAAbeschadigd</value>"));
        using var sp = Instance(keys);
        Assert.Null(KeyStorage.SelfTest(sp.GetRequiredService<IDataProtectionProvider>()));
        Assert.Equal(SecretStatus.Unreadable, sp.GetRequiredService<SecretProtector>().Unprotect("adfsClientSecret", secret).Status);
    }

    [Fact]
    public void A_key_file_that_is_not_xml_is_skipped_kept_and_the_good_keys_still_work()
    {
        using var t = new TempFolder();
        var keys = t.Sub("keys");
        string secret;
        using (var first = Instance(keys))
            secret = first.GetRequiredService<SecretProtector>().Protect("adfsClientSecret", "voorbeeld-geheim");
        var broken = Path.Combine(keys, $"key-{Guid.NewGuid()}.xml");
        File.WriteAllText(broken, "dit is geen xml");
        using var sp = Instance(keys);
        Assert.Null(KeyStorage.SelfTest(sp.GetRequiredService<IDataProtectionProvider>()));
        Assert.Equal("voorbeeld-geheim", sp.GetRequiredService<SecretProtector>().Unprotect("adfsClientSecret", secret).Value);
        Assert.True(File.Exists(broken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void An_empty_value_is_not_set(string? value)
    {
        using var t = new TempFolder();
        using var sp = Instance(t.Sub("keys"));
        Assert.Equal(SecretStatus.NotSet, sp.GetRequiredService<SecretProtector>().Unprotect("adfsClientSecret", value).Status);
    }

    [Fact]
    public void A_value_that_is_no_protected_data_at_all_is_unreadable()
    {
        using var t = new TempFolder();
        using var sp = Instance(t.Sub("keys"));
        Assert.Equal(SecretStatus.Unreadable, sp.GetRequiredService<SecretProtector>().Unprotect("adfsClientSecret", "geen-versleutelde-waarde").Status);
    }

    [Fact]
    public void Outside_Windows_the_app_refuses_production_and_warns_in_Development()
    {
        Assert.Equal(PlatformVerdict.Ok, KeyStorage.CheckPlatform(isWindows: true, isDevelopment: false));
        Assert.Equal(PlatformVerdict.Ok, KeyStorage.CheckPlatform(isWindows: true, isDevelopment: true));
        Assert.Equal(PlatformVerdict.WarnUnencrypted, KeyStorage.CheckPlatform(isWindows: false, isDevelopment: true));
        Assert.Equal(PlatformVerdict.Refuse, KeyStorage.CheckPlatform(isWindows: false, isDevelopment: false));
    }
}

public class WriteCheckTests
{
    [Fact]
    public void The_folders_follow_the_database_path()
    {
        var db = Path.Combine(Path.GetTempPath(), "app-map", "data", "app.db");
        var f = DataFolders.For(db);
        Assert.Equal(Path.Combine(Path.GetTempPath(), "app-map", "data"), f.Data);
        Assert.Equal(Path.Combine(f.Data, "backup"), f.Backup);
        Assert.Equal(Path.Combine(f.Data, "keys"), f.Keys);
    }

    [Fact]
    public void In_a_writable_folder_the_check_passes_creates_the_folders_and_leaves_no_files()
    {
        using var t = new TempFolder();
        var f = DataFolders.For(Path.Combine(t.Path, "data", "app.db"));
        Assert.Null(WriteCheck.FirstProblem(f.All));
        Assert.True(Directory.Exists(f.Backup));
        Assert.True(Directory.Exists(f.Keys));
        Assert.Empty(Directory.GetFiles(t.Path, "*", SearchOption.AllDirectories));
        Assert.False(File.Exists(Path.Combine(f.Data, "app.db")));
    }

    [Fact]
    public void In_a_folder_without_write_rights_the_check_fails_with_folder_account_and_solution()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var t = new TempFolder();
        var data = t.Sub("data");
        Directory.CreateDirectory(data);
        var me = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
        var dir = new DirectoryInfo(data);
        var acl = dir.GetAccessControl();
        acl.AddAccessRule(deny);
        dir.SetAccessControl(acl);
        try
        {
            var f = DataFolders.For(Path.Combine(data, "app.db"));
            var problem = WriteCheck.FirstProblem(f.All);
            Assert.NotNull(problem);
            Assert.Equal(data, problem.Folder);
            var account = WriteCheck.CurrentAccount();
            Assert.Equal(WindowsIdentity.GetCurrent().Name, account);
            var text = StartupText.CannotWrite(problem, account, f.Data, isCommand: false);
            Assert.Contains(data, text);
            Assert.Contains(account, text);
            Assert.Contains($"icacls \"{data}\" /grant \"{account}:(OI)(CI)M\"", text);
            Assert.Contains("als administrator", text);
            var commandText = StartupText.CannotWrite(problem, account, f.Data, isCommand: true);
            Assert.Contains(data, commandText);
            Assert.Contains(account, commandText);
            Assert.Contains("opnieuw in PowerShell als administrator", commandText);
            Assert.DoesNotContain("/grant", commandText);
            Assert.False(Directory.Exists(f.Backup));
        }
        finally
        {
            acl.RemoveAccessRule(deny);
            dir.SetAccessControl(acl);
        }
    }

    [Fact]
    public void The_hint_for_the_first_admin_names_dotnet_run_only_in_Development()
    {
        Assert.Contains("dotnet run -- --create-admin", StartupText.NoAdminYet(true, @"C:\app\"));
        var server = StartupText.NoAdminYet(false, Path.Combine(Path.GetTempPath(), "app-map"));
        Assert.Contains($"\"{Path.Combine(Path.GetTempPath(), "app-map", "DeskSlot.Web.exe")}\" --create-admin", server);
        Assert.DoesNotContain("dotnet run", server);
    }
}

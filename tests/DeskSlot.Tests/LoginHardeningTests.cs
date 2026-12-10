using System.Diagnostics;
using System.Security.Cryptography;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>Simultaneous wrong attempts on one account cannot pass the lockout.</summary>
public class ConcurrentLoginTests
{
    private const string Password = "Proef-wachtwoord-2026!";

    [Fact]
    public async Task Simultaneous_wrong_attempts_lock_the_account_after_exactly_five_numbered_attempts()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        Assert.Null((await accounts.CreateOrResetAsync("gelijktijdig", "gelijktijdig", "", Roles.Admin, Password)).Error);

        // 20 wrong attempts at the same moment, each on its own thread with a common start: without the lock per
        // account several of them read the same count and write the same value, and the lockout comes too late.
        const int count = 20;
        using var barrier = new Barrier(count);
        var attempts = Enumerable.Range(0, count).Select(i => Task.Factory.StartNew(() =>
        {
            barrier.SignalAndWait();
            return accounts.LoginAsync("gelijktijdig", "fout-wachtwoord-" + i.ToString("D4")).GetAwaiter().GetResult();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToList();
        var results = await Task.WhenAll(attempts);
        Assert.All(results, r => Assert.Equal("Invalid", r.Error));

        var user = (await accounts.FindAsync("gelijktijdig"))!;
        Assert.NotNull(user.LockedUntilUtc);
        Assert.Equal(0, user.FailedCount);
        using var db = e.Factory.CreateDbContext();
        var failed = db.AuditLog.Where(a => a.Who == "gelijktijdig" && a.Action == AuditKeys.LoginFailed).ToList().Select(a => a.Text()).ToList();
        Assert.Equal(Enumerable.Range(1, 5).Select(n => $"poging {n} van 5"), failed.OrderBy(x => x));
        Assert.Single(db.AuditLog.Where(a => a.Who == "gelijktijdig" && a.Action == AuditKeys.LoginLocked));
        // and the right password does not get in during the lockout
        Assert.Equal("Invalid", (await accounts.LoginAsync("gelijktijdig", Password)).Error);
    }

    [Fact]
    public async Task Another_account_does_not_wait_for_the_lock_of_the_first()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        Assert.Null((await accounts.CreateOrResetAsync("eerste", "eerste", "", Roles.Admin, Password)).Error);
        Assert.Null((await accounts.CreateOrResetAsync("tweede", "tweede", "", Roles.Admin, Password)).Error);
        var busy = Task.WhenAll(Enumerable.Range(0, 4).Select(i => Task.Run(() => accounts.LoginAsync("eerste", "fout-wachtwoord-" + i))));
        var (user, error) = await accounts.LoginAsync("tweede", Password);
        Assert.Null(error);
        Assert.Equal("tweede", user!.Username);
        await busy;
    }
}

/// <summary>PasswordHasher.Verify checks a stored hash before PBKDF2 runs.</summary>
public class PasswordHasherBoundsTests
{
    private const string Password = "een-heel-lang-wachtwoord";

    private static string Make(int iterations, int saltBytes = 16, int hashBytes = 32)
    {
        var salt = RandomNumberGenerator.GetBytes(saltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Password, salt, iterations, HashAlgorithmName.SHA256, hashBytes);
        return $"PBKDF2-SHA256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private static string WithIterations(string iterations) =>
        $"PBKDF2-SHA256${iterations}${Convert.ToBase64String(new byte[16])}${Convert.ToBase64String(new byte[32])}";

    [Fact]
    public void A_hash_of_the_app_and_one_with_more_iterations_within_the_bounds_still_verify()
    {
        Assert.True(PasswordHasher.Verify(Password, PasswordHasher.Hash(Password)));
        Assert.True(PasswordHasher.Verify(Password, Make(PasswordHasher.MinIterations, 32, 64)));
        Assert.True(PasswordHasher.Verify(Password, Make(700_000)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1")]
    [InlineData("599999")]
    [InlineData("10000001")]
    [InlineData("2147483647")]
    [InlineData("99999999999")]
    [InlineData("+600000")]
    [InlineData(" 600000")]
    [InlineData("600 000")]
    [InlineData("6e5")]
    [InlineData("")]
    public void Extreme_or_malformed_iterations_are_refused_without_computing(string iterations)
    {
        var watch = Stopwatch.StartNew();
        Assert.False(PasswordHasher.Verify(Password, WithIterations(iterations)));
        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms: PBKDF2 ran");
    }

    [Theory]
    [InlineData(8, 32)]    // salt too short
    [InlineData(65, 32)]   // salt too long
    [InlineData(16, 16)]   // hash too short
    [InlineData(16, 65)]   // hash too long
    [InlineData(0, 32)]
    [InlineData(16, 0)]
    public void Salt_and_hash_outside_the_bounds_are_refused_without_computing(int saltBytes, int hashBytes)
    {
        var stored = $"PBKDF2-SHA256$600000${Convert.ToBase64String(new byte[saltBytes])}${Convert.ToBase64String(new byte[hashBytes])}";
        var watch = Stopwatch.StartNew();
        Assert.False(PasswordHasher.Verify(Password, stored));
        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms: PBKDF2 ran");
    }

    [Theory]
    [InlineData("")]
    [InlineData("geen-geldige-hash")]
    [InlineData("PBKDF2-SHA256$600000$niet-base64!$niet-base64!")]
    [InlineData("PBKDF2-SHA256$600000$AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("PBKDF2-SHA256$600000$a$b$c")]
    [InlineData("PBKDF2-SHA1$600000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("$$$")]
    public void Damaged_hashes_are_refused(string stored) => Assert.False(PasswordHasher.Verify(Password, stored));

    [Fact]
    public void A_stored_value_that_is_far_too_long_is_refused_before_it_is_split()
    {
        Assert.False(PasswordHasher.Verify(Password, "PBKDF2-SHA256$600000$" + new string('A', 100_000) + "$" + new string('A', 44)));
        Assert.False(PasswordHasher.Verify(Password, new string('$', PasswordHasher.MaxStoredLength + 1)));
    }
}

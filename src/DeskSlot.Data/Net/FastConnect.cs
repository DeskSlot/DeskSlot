using System.Net;
using System.Net.Sockets;

namespace DeskSlot.Data.Net;

/// <summary>
/// Connecting to a host name with IPv4 and IPv6 in turns, a short head start apart ("Happy Eyeballs", RFC 8305,
/// simplified), as curl does. Reason: .NET 10 tries the addresses of a host one after another
/// in DNS order (SocketsHttpHandler has no Happy Eyeballs; dotnet/runtime issue 26177 is open), and on a machine with
/// an IPv6 address but no working IPv6 route each IPv6 attempt waited about 21 seconds: with five AAAA addresses the
/// first request took 105 seconds. Here the next address starts after <see cref="HeadStart"/> or as soon as the
/// previous attempt fails; the first connection wins and the others are cancelled and closed.
/// </summary>
public static class FastConnect
{
    /// <summary>The head start of an attempt before the next one starts (RFC 8305 recommends 250 ms).</summary>
    public static readonly TimeSpan HeadStart = TimeSpan.FromMilliseconds(250);
    /// <summary>The longest time for one attempt (the whole connection has its own time-out of the caller).</summary>
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The addresses in turns: IPv6, IPv4, IPv6, … (RFC 8305: the first family of the DNS answer, IPv6 when present).</summary>
    public static List<IPAddress> Interleave(IEnumerable<IPAddress> addresses)
    {
        var all = addresses.ToList();
        var v6 = all.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).ToList();
        var v4 = all.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList();
        var first = v6.Count > 0 ? v6 : v4;
        var second = ReferenceEquals(first, v6) ? v4 : v6;
        var list = new List<IPAddress>(all.Count);
        for (var i = 0; i < Math.Max(first.Count, second.Count); i++)
        {
            if (i < first.Count) list.Add(first[i]);
            if (i < second.Count) list.Add(second[i]);
        }
        return list;
    }

    /// <summary>
    /// The algorithm, without sockets (so the tests can make an attempt hang). <paramref name="connect"/> makes one
    /// connection to one address; what it gives back is disposed when it is not the winner.
    /// </summary>
    public static async Task<T> ConnectAsync<T>(IReadOnlyList<IPAddress> addresses, Func<IPAddress, CancellationToken, Task<T>> connect,
        TimeSpan headStart, TimeSpan attemptTimeout, CancellationToken ct) where T : class, IDisposable
    {
        var order = Interleave(addresses);
        if (order.Count == 0) throw new SocketException((int)SocketError.HostNotFound);
        using var all = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new List<Task<T>>();
        Exception? last = null;
        var next = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (next < order.Count) running.Add(AttemptAsync(order[next++], connect, attemptTimeout, all.Token));
                if (running.Count == 0) break;
                var wait = Task.Delay(next < order.Count ? headStart : Timeout.InfiniteTimeSpan, all.Token);
                var finished = await Task.WhenAny(running.Cast<Task>().Append(wait));
                if (finished == wait) continue;          // the head start is over: start the next address
                var attempt = (Task<T>)finished;
                running.Remove(attempt);
                if (attempt.IsCompletedSuccessfully) return attempt.Result;
                last = attempt.Exception?.GetBaseException() ?? last;   // failed: start the next address at once
            }
            throw last ?? new SocketException((int)SocketError.HostUnreachable);
        }
        finally
        {
            all.Cancel();
            foreach (var loser in running)
                _ = loser.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); }, TaskScheduler.Default);
        }
    }

    private static async Task<T> AttemptAsync<T>(IPAddress address, Func<IPAddress, CancellationToken, Task<T>> connect, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { return await connect(address, cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SocketException((int)SocketError.TimedOut); }
    }

    /// <summary>One TCP connection to one address.</summary>
    public static async Task<Socket> ConnectSocketAsync(IPAddress address, int port, CancellationToken ct)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), ct);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>The host name from the settings, looked up in DNS and connected with <see cref="ConnectAsync{T}"/>.</summary>
    public static async Task<Socket> ConnectHostAsync(string host, int port, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        return await ConnectAsync(addresses, (a, c) => ConnectSocketAsync(a, port, c), HeadStart, AttemptTimeout, ct);
    }
}

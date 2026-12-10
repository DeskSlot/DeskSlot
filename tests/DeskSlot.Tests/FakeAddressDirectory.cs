using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// Address list in memory, only for tests: answers per address, NotFound otherwise, and records every
/// lookup. Never registered in the app.
/// </summary>
internal sealed class FakeAddressDirectory : IAddressDirectory
{
    public Dictionary<string, AddressLookupResult> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Outcomes for the next lookups, before Answers.</summary>
    public Queue<AddressLookupResult> Next { get; } = new();
    public List<string> Calls { get; } = new();

    public Task<AddressLookupResult> LookupAsync(string email, CancellationToken ct)
    {
        Calls.Add(email);
        if (Next.Count > 0) return Task.FromResult(Next.Dequeue());
        return Task.FromResult(Answers.TryGetValue(email, out var r) ? r : new AddressLookupResult(AddressLookupOutcome.NotFound));
    }
}

namespace DeskSlot.Core;

/// <summary>
/// Singular or plural: the caller gives two whole sentences, one for exactly 1 and one for any other
/// number (also 0), so "1 toekomstige afspraak" never becomes "1 toekomstige afspraken". The one place for this rule
/// on the server; app.js and admin.js have the same rule in plural().
/// </summary>
public static class Plural
{
    public static string Pick(int count, string one, string other) => count == 1 ? one : other;
}

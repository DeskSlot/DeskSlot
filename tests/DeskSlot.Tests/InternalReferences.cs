namespace DeskSlot.Tests;

/// <summary>
/// Patterns of internal references that a reader outside the project cannot follow: a decision number, a roadmap item,
/// an open point, a hard rule or pitfall. Shared by the handbooks (HandbookTests) and the documents that become public
/// (PublicDocumentTests), so the patterns exist once.
/// </summary>
internal static class InternalReferences
{
    public static readonly (string Name, string Pattern)[] Common =
    [
        ("besluitnummer", @"(?i)\bbesluit\s+\d"),
        ("roadmap-punt", @"(?i)roadmap"),
        ("open punt", @"(?i)open punt"),
        ("harde regel of valkuil", @"(?i)\bharde regel\b|\bvalkuil"),
    ];
}

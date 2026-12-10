using Microsoft.Playwright;

namespace DeskSlot.Screenshots;

/// <summary>A CSP violation in the real app during a run: the run stops with this message.</summary>
public sealed class CspViolationException(string message) : Exception(message);

/// <summary>
/// Watches every browser context on the app for CSP violations: the app sends its enforced policy, a
/// listener in each page passes a violation on, and <see cref="ThrowIfAny"/> stops the run.
/// </summary>
public static class CspWatch
{
    private static readonly List<string> Seen = new();
    private const string Binding = "__deskslot_csp_violation";

    private const string Listener = """
        document.addEventListener("securitypolicyviolation", e => {
          try {
            window.__deskslot_csp_violation([e.violatedDirective, "geblokkeerd " + (e.blockedURI || "?"),
              (e.sourceFile || "") + ":" + e.lineNumber + ":" + e.columnNumber, "voorbeeld " + (e.sample || ""), "pagina " + location.pathname].join(" | "));
          } catch (x) { }
        }, true);
        """;

    public static async Task AttachAsync(IBrowserContext context)
    {
        await context.ExposeBindingAsync(Binding, (BindingSource _, string text) => { lock (Seen) Seen.Add(text); });
        await context.AddInitScriptAsync(Listener);
    }

    /// <summary>Stops the run when a violation was seen so far.</summary>
    public static void ThrowIfAny(string where)
    {
        string[] all;
        lock (Seen) all = Seen.ToArray();
        if (all.Length > 0)
            throw new CspViolationException($"Gestopt: CSP-schending in de app ({where}):\n  " + string.Join("\n  ", all));
    }
}

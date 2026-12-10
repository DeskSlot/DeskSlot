namespace DeskSlot.Core;

/// <summary>
/// The Content Security Policy of the app, in one place: the web app sends it
/// (SecurityHeaders) and the screen tests serve the pages with exactly this policy, so a violation fails a test.
/// </summary>
public static class ContentSecurity
{
    /// <summary>The header that enforces the policy (no longer report-only).</summary>
    public const string HeaderName = "Content-Security-Policy";

    /// <summary>Where browsers send violations (report-uri).</summary>
    public const string ReportPath = "/api/csp-report";

    /// <summary>
    /// The policy of every page and answer of the app: only own scripts, styles, images, fonts and connections; no
    /// 'unsafe-inline' and no 'unsafe-eval'. Violations are blocked and reported to ReportPath.
    /// </summary>
    public const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; " +
        "object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'; " +
        "report-uri " + ReportPath;
    // No "report-to csp": in a test (Edge, http) Edge sent nothing via report-to, and with
    // report-to present it ignores report-uri. report-uri works under IIS over https.

    /// <summary>
    /// The preview of a mail text, in a sandboxed iframe: a mail has inline styles, nothing else may load or
    /// run, and only this site may frame it. It replaces Policy on that one answer (never both).
    /// </summary>
    public const string PreviewPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; img-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'; sandbox";
}

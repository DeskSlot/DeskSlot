namespace DeskSlot.Core;

public enum CommandKind { RunApp, Help, Unknown, CreateAdmin, ResetIpRestriction, SetIpRestriction, ShowIpRestriction }

public record ParsedCommand(CommandKind Kind, string? Argument = null);

/// <summary>Usage and description of one command, as shown by --help and listed in the README.</summary>
public record CommandInfo(string Usage, string Description);

/// <summary>
/// Command-line commands. This is the single list: --help and the unknown-argument message use it, and a test checks
/// that the README contains the same lines. The texts are Dutch because the user reads them.
/// </summary>
public static class CommandLine
{
    public const string CreateAdmin = "--create-admin";
    public const string ResetIpRestriction = "--reset-ip-restriction";
    public const string SetIpRestriction = "--set-ip-restriction";
    public const string ShowIpRestriction = "--show-ip-restriction";
    public const string Help = "--help";
    public const string HelpShort = "-h";

    public static readonly IReadOnlyList<CommandInfo> Commands = new[]
    {
        new CommandInfo($"{CreateAdmin} <gebruikersnaam>",
            "Maakt een lokale beheerder aan of zet het wachtwoord opnieuw (een bestaand account met een andere rol wordt beheerder, met auditregel); het wachtwoord wordt gevraagd en moet bij de eerste login gewijzigd worden."),
        new CommandInfo(ResetIpRestriction,
            "Heft de IP-beperking voor lokaal inloggen op en zet lokale login aan, als je jezelf hebt buitengesloten."),
        new CommandInfo($"{SetIpRestriction} <ranges>",
            "Stelt de IP-beperking voor lokaal inloggen in (bijv. 192.0.2.0/24; meerdere gescheiden door komma's), met dezelfde controle als de pagina Instellingen en een auditregel; voor de eerste inrichting (uitrolscript)."),
        new CommandInfo(ShowIpRestriction,
            "Toont de IP-beperking en of de pagina Instellingen waarschuwt dat er geen beperking is; wijzigt niets (afsluitcode 0 = beperking ingesteld, 2 = geen beperking)."),
        new CommandInfo($"{Help}, {HelpShort}", "Toont deze lijst met commando's."),
    };

    // Standard ASP.NET Core host options (e.g. --urls http://localhost:5096); passed on to the host.
    private static readonly string[] HostOptions = { "--urls", "--environment", "--contentRoot", "--webroot", "--applicationName" };

    public static ParsedCommand Parse(IReadOnlyList<string> args)
    {
        foreach (var arg in args)
        {
            if (arg == HelpShort) continue;
            if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;
            var name = arg.Split('=')[0];
            var known = name == CreateAdmin || name == ResetIpRestriction || name == SetIpRestriction || name == ShowIpRestriction || name == Help
                || HostOptions.Contains(name, StringComparer.OrdinalIgnoreCase)
                || name.Contains(':');   // configuration override, e.g. --ConnectionStrings:Default=...
            if (!known) return new ParsedCommand(CommandKind.Unknown, arg);
        }

        if (args.Contains(Help) || args.Contains(HelpShort)) return new ParsedCommand(CommandKind.Help);
        var i = args.ToList().IndexOf(CreateAdmin);
        if (i >= 0) return new ParsedCommand(CommandKind.CreateAdmin, NextValue(args, i));
        var s = args.ToList().IndexOf(SetIpRestriction);
        if (s >= 0) return new ParsedCommand(CommandKind.SetIpRestriction, NextValue(args, s));
        if (args.Contains(ShowIpRestriction)) return new ParsedCommand(CommandKind.ShowIpRestriction);
        return args.Contains(ResetIpRestriction) ? new ParsedCommand(CommandKind.ResetIpRestriction) : new ParsedCommand(CommandKind.RunApp);
    }

    private static string NextValue(IReadOnlyList<string> args, int i) =>
        i + 1 < args.Count && !args[i + 1].StartsWith("-", StringComparison.Ordinal) ? args[i + 1] : "";

    /// <summary>A command that runs once and stops, instead of starting the app.</summary>
    public static bool IsCommand(CommandKind kind) =>
        kind is CommandKind.CreateAdmin or CommandKind.ResetIpRestriction or CommandKind.SetIpRestriction or CommandKind.ShowIpRestriction;

    /// <summary>The ranges of --set-ip-restriction: separated by commas, semicolons or spaces.</summary>
    public static List<string> SplitRanges(string? argument) =>
        (argument ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public static string HelpText()
    {
        var width = Commands.Max(c => c.Usage.Length) + 3;
        var lines = Commands.Select(c => "  " + c.Usage.PadRight(width) + c.Description);
        return "Gebruik: dotnet run -- <commando>   (op de server: DeskSlot.Web.exe <commando>)\n\n"
            + "Commando's:\n" + string.Join("\n", lines) + "\n\n"
            + "Zonder commando start de app.";
    }

    public const string CreateAdminUsage = "Gebruik: dotnet run -- --create-admin <gebruikersnaam>";
    /// <summary>--create-admin with two different passwords; the deployment script asks again on it.</summary>
    public const string PasswordsDifferText = "De wachtwoorden zijn niet gelijk.";

    /// <summary>The characters a new local account may not have in its name: with them a name looks like
    /// an SSO name in the audit log ("sso:jan (id 1a2b)"). An existing account with such a name keeps working.</summary>
    public static readonly char[] ForbiddenNameCharacters = [':', '(', ')'];
    /// <summary>The deployment script refuses the same name with the same text.</summary>
    public const string NameRefusedText = "Een gebruikersnaam mag geen dubbele punt of haakjes bevatten (: ( of )). Kies een andere naam.";
    /// <summary>The refusal for the name of a new local account, or null.</summary>
    public static string? CheckNewAccountName(string name) =>
        name.IndexOfAny(ForbiddenNameCharacters) >= 0 ? NameRefusedText : null;
    public const string SetIpRestrictionUsage =
        "Gebruik: dotnet run -- --set-ip-restriction <ranges>   (bijv. 192.0.2.0/24; meerdere gescheiden door komma's)";

    /// <summary>Usage message when a command lacks its argument, or null. Checked before the database is opened.</summary>
    public static string? MissingArgumentText(ParsedCommand command) => command.Kind switch
    {
        CommandKind.CreateAdmin when string.IsNullOrWhiteSpace(command.Argument) => CreateAdminUsage,
        CommandKind.SetIpRestriction when SplitRanges(command.Argument).Count == 0 => SetIpRestrictionUsage,
        _ => null
    };

    public const string InputRedirectedText =
        "Dit commando vraagt het wachtwoord via het toetsenbord en kan geen invoer via | of < lezen.\n"
        + "Start het in een gewoon PowerShell- of opdrachtpromptvenster en typ het wachtwoord als daarom wordt gevraagd.\n"
        + "Er is niets gewijzigd.";

    /// <summary>
    /// Refusal when a command must read a password from the keyboard but the input is redirected, or null.
    /// Checked before the database is opened.
    /// </summary>
    public static string? InputProblemText(ParsedCommand command, bool inputRedirected) =>
        command.Kind == CommandKind.CreateAdmin && inputRedirected ? InputRedirectedText : null;

    /// <summary>Message after --create-admin; previousRole is set when an existing account had another role.</summary>
    public static string CreateAdminDoneText(string username, string? previousRole) =>
        previousRole is null
            ? $"Beheerder '{username}' is klaar. Het wachtwoord moet bij de eerste login gewijzigd worden."
            : $"Beheerder '{username}' is klaar. De rol was {RoleTexts.Name(previousRole)} en is nu {RoleTexts.Name(Roles.Admin)}; dat staat in de auditlog. "
              + "Het wachtwoord moet bij de eerste login gewijzigd worden.";

    public static string UnknownText(string argument) =>
        $"Onbekend argument: {argument}\nDe app is niet gestart.\n\n" + HelpText();
}

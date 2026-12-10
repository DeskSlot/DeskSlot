using DeskSlot.Core;

namespace DeskSlot.Tests;

public class CommandLineTests
{
    private static ParsedCommand P(params string[] args) => CommandLine.Parse(args);

    [Fact] public void No_arguments_starts_the_app() => Assert.Equal(CommandKind.RunApp, P().Kind);

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_is_recognised(string arg) => Assert.Equal(CommandKind.Help, P(arg).Kind);

    [Theory]
    [InlineData("--create-adnin")]   // typo
    [InlineData("--foutief")]
    [InlineData("--maak-beheerder")]  // old name: no special treatment
    public void Unknown_argument_is_refused(string arg)
    {
        var c = P(arg);
        Assert.Equal(CommandKind.Unknown, c.Kind);
        Assert.Equal(arg, c.Argument);
    }

    [Fact]
    public void Create_admin_takes_the_user_name()
    {
        Assert.Equal(new ParsedCommand(CommandKind.CreateAdmin, "piet"), P("--create-admin", "piet"));
        Assert.Equal(new ParsedCommand(CommandKind.CreateAdmin, ""), P("--create-admin"));
    }

    [Fact] public void Reset_ip_restriction_is_recognised() => Assert.Equal(CommandKind.ResetIpRestriction, P("--reset-ip-restriction").Kind);

    [Fact]
    public void Set_ip_restriction_takes_the_ranges()
    {
        Assert.Equal(new ParsedCommand(CommandKind.SetIpRestriction, "192.0.2.0/24,198.51.100.10"), P("--set-ip-restriction", "192.0.2.0/24,198.51.100.10"));
        Assert.Equal(new ParsedCommand(CommandKind.SetIpRestriction, ""), P("--set-ip-restriction"));
        // a configuration override after the command is not taken as the ranges (options go before --)
        Assert.Equal(new ParsedCommand(CommandKind.SetIpRestriction, ""), P("--set-ip-restriction", "--ConnectionStrings:Default=Data Source=x.db"));
    }

    [Fact] public void Show_ip_restriction_is_recognised() => Assert.Equal(CommandKind.ShowIpRestriction, P("--show-ip-restriction").Kind);

    [Theory]
    [InlineData("192.0.2.0/24", new[] { "192.0.2.0/24" })]
    [InlineData("192.0.2.0/24, 198.51.100.10", new[] { "192.0.2.0/24", "198.51.100.10" })]
    [InlineData("192.0.2.0/24;2001:db8::/32", new[] { "192.0.2.0/24", "2001:db8::/32" })]
    [InlineData(" , ", new string[0])]
    public void Ranges_are_split_on_commas_semicolons_and_spaces(string argument, string[] expected) =>
        Assert.Equal(expected, CommandLine.SplitRanges(argument));

    [Theory]
    [InlineData(CommandKind.CreateAdmin, true)]
    [InlineData(CommandKind.ResetIpRestriction, true)]
    [InlineData(CommandKind.SetIpRestriction, true)]
    [InlineData(CommandKind.ShowIpRestriction, true)]
    [InlineData(CommandKind.RunApp, false)]
    [InlineData(CommandKind.Help, false)]
    public void Commands_stop_after_running(CommandKind kind, bool isCommand) => Assert.Equal(isCommand, CommandLine.IsCommand(kind));

    [Theory]
    [InlineData("--urls", "http://localhost:5096")]
    [InlineData("--environment=Development")]
    [InlineData("--contentRoot", "src/DeskSlot.Web")]
    [InlineData("--ConnectionStrings:Default=Data Source=test.db")]
    public void Standard_host_options_and_configuration_still_start_the_app(params string[] args) =>
        Assert.Equal(CommandKind.RunApp, P(args).Kind);

    [Fact]
    public void Help_and_unknown_text_list_every_command()
    {
        var unknown = CommandLine.UnknownText("--foutief");
        Assert.Contains("Onbekend argument: --foutief", unknown);
        foreach (var c in CommandLine.Commands)
        {
            Assert.Contains(c.Usage, CommandLine.HelpText());
            Assert.Contains(c.Description, CommandLine.HelpText());
            Assert.Contains(c.Usage, unknown);
        }
    }

    [Fact]
    public void Readme_lists_exactly_the_same_commands()
    {
        var readme = File.ReadAllText(Path.Combine(RepoRoot(), "README.md"));
        foreach (var c in CommandLine.Commands)
            Assert.True(readme.Contains($"| `{c.Usage}` | {c.Description} |"),
                $"README.md (sectie Commando's) wijkt af van CommandLine.cs voor {c.Usage}");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (with DeskSlot.slnx) not found.");
    }
}

public class CommandLineUsageTests
{
    [Theory]
    [InlineData("--create-admin")]
    [InlineData("--create-admin", "  ")]
    public void Create_admin_without_name_gives_usage_before_anything_else(params string[] args) =>
        Assert.Equal(CommandLine.CreateAdminUsage, CommandLine.MissingArgumentText(CommandLine.Parse(args)));

    [Theory]
    [InlineData("--set-ip-restriction")]
    [InlineData("--set-ip-restriction", " , ")]
    public void Set_ip_restriction_without_ranges_gives_usage(params string[] args) =>
        Assert.Equal(CommandLine.SetIpRestrictionUsage, CommandLine.MissingArgumentText(CommandLine.Parse(args)));

    [Theory]
    [InlineData("--create-admin", "piet")]
    [InlineData("--reset-ip-restriction")]
    [InlineData("--set-ip-restriction", "192.0.2.0/24")]
    [InlineData("--show-ip-restriction")]
    [InlineData]
    public void Complete_commands_have_no_usage_message(params string[] args) =>
        Assert.Null(CommandLine.MissingArgumentText(CommandLine.Parse(args)));

    [Fact]
    public void Create_admin_with_redirected_input_is_refused_before_anything_else() =>
        Assert.Equal(CommandLine.InputRedirectedText, CommandLine.InputProblemText(CommandLine.Parse(new[] { "--create-admin", "piet" }), inputRedirected: true));

    [Theory]
    [InlineData(false, "--create-admin", "piet")]
    [InlineData(true, "--reset-ip-restriction")]
    [InlineData(true)]
    public void Redirected_input_only_matters_for_create_admin(bool redirected, params string[] args) =>
        Assert.Null(CommandLine.InputProblemText(CommandLine.Parse(args), redirected));

    [Fact]
    public void Create_admin_message_names_the_old_role_when_it_changed()
    {
        Assert.DoesNotContain("rol was", CommandLine.CreateAdminDoneText("piet", null));
        var changed = CommandLine.CreateAdminDoneText("piet", Roles.Desk);
        Assert.Contains("De rol was Baliemedewerker en is nu Beheerder", changed);
        Assert.Contains("'piet'", changed);
    }
}

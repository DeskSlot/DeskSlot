using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// The deployment script asks for the password of the first admin again when the app
/// (--create-admin) refuses it. It recognises the refusal by the messages of the app; this test keeps the list in
/// DeskSlot.Deploy.psm1 equal to those messages.
/// </summary>
public class DeployPasswordTextsTests
{
    private static string Module()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "tools", "Deploy", "DeskSlot.Deploy.psm1"));
    }

    [Fact]
    public void Deploy_module_knows_the_password_messages_of_the_app()
    {
        var module = Module();
        var messages = new[]
        {
            CommandLine.PasswordsDifferText,
            PasswordHasher.CheckPolicy("kort", "beheer")!,
            PasswordHasher.CheckPolicy("beheer-Proef-wachtwoord-1", "beheer")!,
            PasswordHasher.CheckPolicy("aaaaabbbbbaaaaabbbbb", "beheer")!
        };
        Assert.Equal(4, messages.Distinct().Count());
        foreach (var m in messages) Assert.Contains($"'{m}'", module);
    }

    [Fact]
    public void Deploy_module_knows_the_name_message_of_the_app()
    {
        // The script refuses the same names (: and brackets) with the same text as --create-admin.
        var module = Module();
        Assert.Contains($"$script:AdminNameRefused = '{CommandLine.NameRefusedText}'", module);
        Assert.Contains("[:()]", module);
        Assert.Equal(new[] { ':', '(', ')' }, CommandLine.ForbiddenNameCharacters);
    }
}

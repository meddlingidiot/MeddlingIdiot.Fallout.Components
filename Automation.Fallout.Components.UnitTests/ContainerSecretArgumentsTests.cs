using Automation.Fallout.Components.Components;

namespace Automation.Fallout.Components.UnitTests;

/// <summary>
/// BuildKit secrets for the container build. The one that matters most is that a value is only ever named by
/// its environment variable, so it never reaches the command line.
/// </summary>
public class ContainerSecretArgumentsTests
{
    [Test]
    public async Task No_secrets_adds_nothing()
    {
        var arguments = ContainerSecretArguments.Arguments(new Dictionary<string, string>());

        await Assert.That(arguments).IsEmpty();
    }

    [Test]
    public async Task Each_secret_is_read_from_its_environment_variable_in_id_order()
    {
        var arguments = ContainerSecretArguments.Arguments(new Dictionary<string, string>
        {
            ["npm_token"] = "NPM_TOKEN",
            ["github_packages_token"] = "GITHUB_PACKAGES_TOKEN",
        });

        await Assert.That(arguments).IsEquivalentTo(new[]
        {
            "--secret id=github_packages_token,env=GITHUB_PACKAGES_TOKEN",
            "--secret id=npm_token,env=NPM_TOKEN",
        });
    }

    [Test]
    [Arguments("token,src=/etc/passwd", "TOKEN")]
    [Arguments("token", "TOKEN extra")]
    [Arguments("", "TOKEN")]
    public async Task An_id_or_variable_that_would_change_the_argument_is_refused(string id, string variable)
    {
        await Assert.That(() => ContainerSecretArguments.Arguments(new Dictionary<string, string> { [id] = variable }))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task Secrets_whose_variable_is_unset_or_empty_are_named_for_a_warning()
    {
        var environment = new Dictionary<string, string?> { ["SET"] = "value", ["EMPTY"] = "" };

        var missing = ContainerSecretArguments.Missing(
            new Dictionary<string, string> { ["a"] = "SET", ["b"] = "EMPTY", ["c"] = "UNSET" },
            name => environment.GetValueOrDefault(name));

        await Assert.That(missing).IsEquivalentTo(new[] { "b (from EMPTY)", "c (from UNSET)" });
    }
}

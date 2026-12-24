using System.Text.RegularExpressions;

namespace Automation.Fallout.Components.Components;

/// <summary>
/// Turns <see cref="Parameters.IHasContainerImage.ContainerBuildSecrets"/> into <c>docker buildx build</c>
/// arguments, as a function of primitives so it can be tested without Docker.
/// </summary>
/// <remarks>
/// <para>
/// Each secret is passed as <c>--secret id=&lt;id&gt;,env=&lt;variable&gt;</c>: BuildKit reads the value from
/// the build's own environment, so it never appears on the command line, in a layer, in a build argument or
/// in the image's history. A Dockerfile uses it with
/// <c>RUN --mount=type=secret,id=&lt;id&gt;,env=&lt;variable&gt; …</c>.
/// </para>
/// <para>
/// Ids and variable names are checked rather than quoted: both end up inside one comma-separated argument,
/// so a comma or a space in either would silently change what BuildKit is asked for.
/// </para>
/// </remarks>
public static partial class ContainerSecretArguments
{
    [GeneratedRegex("^[A-Za-z0-9_.-]+$")]
    private static partial Regex SafeName();

    /// <summary>The <c>--secret</c> arguments, in id order so the command line is the same every build.</summary>
    /// <exception cref="ArgumentException">An id or variable name that isn't letters, digits, '_', '.' or '-'.</exception>
    public static IReadOnlyList<string> Arguments(IReadOnlyDictionary<string, string> secrets)
    {
        foreach (var (id, variable) in secrets)
        {
            if (!SafeName().IsMatch(id))
                throw new ArgumentException($"Container build secret id '{id}' may use only letters, digits, '_', '.' and '-'.");
            if (!SafeName().IsMatch(variable))
                throw new ArgumentException(
                    $"Container build secret '{id}' names the environment variable '{variable}', which may use only letters, digits, '_', '.' and '-'.");
        }

        return secrets.OrderBy(s => s.Key, StringComparer.Ordinal)
            .Select(s => $"--secret id={s.Key},env={s.Value}")
            .ToList();
    }

    /// <summary>
    /// The secrets whose environment variable is unset or empty, for a warning: BuildKit leaves such a secret out
    /// rather than failing, and the build then fails later on whatever needed it, which is a confusing place to
    /// find out.
    /// </summary>
    public static IReadOnlyList<string> Missing(IReadOnlyDictionary<string, string> secrets,
        Func<string, string?> environment) =>
        secrets.Where(s => string.IsNullOrEmpty(environment(s.Value)))
            .Select(s => $"{s.Key} (from {s.Value})")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
}

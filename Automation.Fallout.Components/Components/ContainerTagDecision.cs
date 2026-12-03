using System.Text.RegularExpressions;

namespace Automation.Fallout.Components.Components;

/// <summary>Which tags a container image gets, whether it may be pushed, and why.</summary>
/// <param name="Tags">Tags in order of importance; the first, <c>sha-…</c>, is the one deployed.</param>
/// <param name="ShouldPush">Whether this build may push to the registry.</param>
/// <param name="Reason">One sentence for the build log, either way.</param>
public readonly record struct ContainerTagPlan(IReadOnlyList<string> Tags, bool ShouldPush, string Reason)
{
    /// <summary>The immutable tag a deploy should name: always <c>sha-&lt;short commit&gt;</c>.</summary>
    public string DeployTag => Tags[0];
}

/// <summary>
/// The tagging and push rules for container images, as a function of primitives.
/// </summary>
/// <remarks>
/// <para>
/// Pulled out of <see cref="IContainerImage"/> and <see cref="IPushContainerImage"/> so it can be
/// tested without Docker, a registry or a CI environment — the same reasoning as
/// <see cref="NuGetPublishDecision"/>.
/// </para>
/// <para>
/// The rules:
/// <list type="bullet">
/// <item><c>sha-&lt;short commit&gt;</c> always, first. It is unique and never moves, which is
/// what makes it the only tag safe to deploy by name.</item>
/// <item>The SemVer (never FullSemVer: a <c>+</c> is not legal in an image tag), for people
/// reading the registry.</item>
/// <item><c>latest</c> only from the main branch, and only as a convenience. It must never be
/// what a deploy names, because it does not say what is running.</item>
/// <item>Pull requests never push. Neither do developer machines, unless forced.</item>
/// </list>
/// </para>
/// </remarks>
public static class ContainerTagDecision
{
    /// <param name="shortSha">The commit, as GitVersion's ShortSha.</param>
    /// <param name="semVer">GitVersion's SemVer, e.g. <c>1.4.0</c> or <c>1.4.1-build-pipeline.3</c>.</param>
    /// <param name="isMainBranch">Whether the build is on the release branch.</param>
    /// <param name="isPullRequest">Whether CI is building a pull request.</param>
    /// <param name="isServerBuild">Whether CI is running the build.</param>
    /// <param name="forcePush">The explicit local override, <c>--force-container-push</c>.</param>
    public static ContainerTagPlan Decide(
        string shortSha,
        string? semVer,
        bool isMainBranch,
        bool isPullRequest,
        bool isServerBuild,
        bool forcePush)
    {
        if (string.IsNullOrWhiteSpace(shortSha))
            throw new ArgumentException("A commit is required to tag an image.", nameof(shortSha));

        var tags = new List<string> { $"sha-{Sanitize(shortSha.Trim().ToLowerInvariant())}" };

        if (!string.IsNullOrWhiteSpace(semVer))
            tags.Add(Sanitize(semVer.Trim()));

        if (isMainBranch && !isPullRequest)
            tags.Add("latest");

        var distinct = tags.Distinct(StringComparer.Ordinal).ToList();

        if (isPullRequest)
            return new ContainerTagPlan(distinct, false, "a pull request builds the image but never pushes it");

        if (!isServerBuild && !forcePush)
            return new ContainerTagPlan(distinct, false,
                "not a server build - use --force-container-push to push from a developer machine");

        return new ContainerTagPlan(distinct, true, $"pushing {string.Join(", ", distinct)}");
    }

    /// <summary>
    /// Whether <paramref name="tag"/> may be deployed by name: a commit tag or a plain version,
    /// never <c>latest</c> or anything else that moves.
    /// </summary>
    public static bool IsDeployable(string? tag) =>
        !string.IsNullOrWhiteSpace(tag)
        && (Regex.IsMatch(tag, "^sha-[0-9a-f]{7,40}$")
            || Regex.IsMatch(tag, @"^[0-9]+\.[0-9]+\.[0-9]+$"));

    /// <summary>
    /// Makes a string legal as an image tag: letters, digits, <c>_</c>, <c>.</c> and <c>-</c>,
    /// not starting with <c>.</c> or <c>-</c>, at most 128 characters.
    /// </summary>
    public static string Sanitize(string value)
    {
        var cleaned = Regex.Replace(value, "[^A-Za-z0-9_.-]", "-").TrimStart('.', '-');

        return cleaned.Length <= 128 ? cleaned : cleaned[..128];
    }
}

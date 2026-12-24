using Automation.Fallout.Components.Parameters;
using Fallout.Common;
using Fallout.Common.IO;
using static Automation.Fallout.Components.Components.ContainerCli;

namespace Automation.Fallout.Components.Components;

/// <summary>
/// Builds the repository's container image and tags it, without pushing it anywhere.
/// </summary>
/// <remarks>
/// <para>
/// Runs after <c>Test</c> when the build has one, so no image is ever made from code that failed
/// its tests. Tags come from <see cref="ContainerTagDecision"/>; the image is also given the
/// build's <see cref="IHasContainerImage.ContainerLocalTags"/> for local deploys.
/// </para>
/// <para>
/// Passes <c>APP_VERSION</c> (GitVersion's SemVer), <c>GIT_SHA</c> (the full commit) and
/// <c>BUILD_CREATED</c> (UTC, ISO 8601) as build arguments. A Dockerfile that declares them can
/// stamp them into the app and its OCI labels; one that does not is unaffected.
/// </para>
/// <para>
/// Passes each of <see cref="IHasContainerImage.ContainerBuildSecrets"/> as a BuildKit secret read from
/// the environment (see <see cref="ContainerSecretArguments"/>), for a Dockerfile that needs a token
/// it must not bake into the image.
/// </para>
/// <para>
/// Writes the tags to <c>artifacts/container/tags.txt</c> and the deployable one to
/// <c>artifacts/container/deploy-tag.txt</c>, and on GitHub Actions also to the step's outputs as
/// <c>tag</c>, so a later job can deploy exactly what this one built.
/// </para>
/// </remarks>
public interface IContainerImage : IFalloutBuild, IHasContainerImage, IHasGitVersion, IHasArtifacts
{
    AbsolutePath ContainerArtifactsDirectory => ArtifactsDirectoryParam / "container";

    /// <summary>
    /// Whether CI is building a pull request. GitHub Actions says so in <c>GITHUB_EVENT_NAME</c>;
    /// Azure Pipelines in <c>BUILD_REASON</c>.
    /// </summary>
    bool IsPullRequestBuild =>
        string.Equals(Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME"), "pull_request", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable("BUILD_REASON"), "PullRequest", StringComparison.OrdinalIgnoreCase);

    /// <summary>This build's tags and push verdict.</summary>
    ContainerTagPlan ContainerTags => ContainerTagDecision.Decide(
        GitVersion.ShortSha,
        GitVersion.SemVer,
        GitVersion.BranchName.Equals("main", StringComparison.OrdinalIgnoreCase),
        IsPullRequestBuild,
        IsServerBuild,
        ForceContainerPush);

    Target ContainerImage => t => t
        .TryDependsOn<ITest>(x => x.Test)
        .Description("Build and tag the container image")
        .Executes(() =>
        {
            AssertDockerAvailable(RootDirectory);

            var plan = ContainerTags;
            var image = ContainerImageReference;

            var tagArguments = plan.Tags.Select(tag => $"--tag {image}:{tag}")
                .Concat(ContainerLocalTags.Select(tag => $"--tag {tag}"));

            var secretArguments = ContainerSecretArguments.Arguments(ContainerBuildSecrets);
            foreach (var missing in ContainerSecretArguments.Missing(ContainerBuildSecrets,
                         Environment.GetEnvironmentVariable))
                Serilog.Log.Warning("Container build secret {Secret} is not set; the build gets no value for it", missing);

            var arguments = string.Join(' ',
            [
                "buildx build",
                $"--platform {ContainerPlatform}",
                $"--file {Quote(RootDirectory / ContainerDockerfile)}",
                $"--build-arg APP_VERSION={GitVersion.SemVer}",
                $"--build-arg GIT_SHA={GitVersion.Sha}",
                $"--build-arg BUILD_CREATED={DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}",
                .. secretArguments,
                .. tagArguments,
                // Into the local image store, so a local deploy and the push step both find it.
                "--load",
                Quote(RootDirectory / ContainerContext),
            ]);

            Docker(arguments, RootDirectory);

            ContainerArtifactsDirectory.CreateDirectory();
            (ContainerArtifactsDirectory / "tags.txt").WriteAllLines(plan.Tags.Select(tag => $"{image}:{tag}"));
            (ContainerArtifactsDirectory / "deploy-tag.txt").WriteAllText(plan.DeployTag);

            var githubOutput = Environment.GetEnvironmentVariable("GITHUB_OUTPUT");
            if (!string.IsNullOrEmpty(githubOutput))
            {
                File.AppendAllText(githubOutput, $"tag={plan.DeployTag}{Environment.NewLine}");
            }

            Serilog.Log.Information("Built {Image} as {Tags}; deploy with {DeployTag}",
                image, string.Join(", ", plan.Tags), plan.DeployTag);
        });
}

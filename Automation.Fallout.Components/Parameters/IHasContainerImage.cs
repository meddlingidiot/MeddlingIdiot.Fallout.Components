using Fallout.Common;

namespace Automation.Fallout.Components.Parameters;

/// <summary>
/// What image a repository builds, and where it goes. Used by
/// <see cref="Components.IContainerImage"/> and <see cref="Components.IPushContainerImage"/>.
/// </summary>
/// <remarks>
/// Deliberately defaults to nothing organisation-specific. The image name is required, so a
/// consuming build states it in one line rather than inheriting somebody else's registry — the
/// lesson of the Velopack and Azure DevOps defaults, which pointed new repos at AFTR's accounts.
/// </remarks>
public interface IHasContainerImage : IFalloutBuild
{
    [Parameter("Image name without registry or tag, e.g. meddlingidiot/meddlingidiot-hub")]
    string ContainerImageName => TryGetValue(() => ContainerImageName) ??
                                 throw new Exception("ContainerImageName is required, e.g. 'owner/app'.");

    [Parameter("Registry host - Default is 'ghcr.io'")]
    string ContainerRegistry => TryGetValue(() => ContainerRegistry) ?? "ghcr.io";

    [Parameter("Dockerfile, relative to the repository root - Default is 'Dockerfile'")]
    string ContainerDockerfile => TryGetValue(() => ContainerDockerfile) ?? "Dockerfile";

    [Parameter("Build context, relative to the repository root - Default is '.'")]
    string ContainerContext => TryGetValue(() => ContainerContext) ?? ".";

    [Parameter("Target platform - Default is 'linux/amd64'")]
    string ContainerPlatform => TryGetValue(() => ContainerPlatform) ?? "linux/amd64";

    /// <summary>
    /// Extra tags applied to the local image only, never pushed. A local deploy names one of these
    /// (e.g. <c>myapp:local</c>) so it never depends on a registry or a version string.
    /// </summary>
    string[] ContainerLocalTags => [];

    /// <summary>
    /// BuildKit secrets for the image build: each secret's id, and the environment variable its value is read
    /// from, e.g. <c>{ ["github_packages_token"] = "GITHUB_PACKAGES_TOKEN" }</c> for a Dockerfile that restores
    /// from a private feed. Passed as <c>--secret id=…,env=…</c>, so the value never reaches the command line,
    /// a layer or the image history. None by default.
    /// </summary>
    IReadOnlyDictionary<string, string> ContainerBuildSecrets => new Dictionary<string, string>();

    [Parameter("Push from a developer machine - Default is 'false'")]
    bool ForceContainerPush => TryGetValue<bool?>(() => ForceContainerPush) ?? false;

    [Parameter("Registry user - Default is GITHUB_ACTOR")]
    string? ContainerRegistryUser => TryGetValue(() => ContainerRegistryUser) ??
                                     Environment.GetEnvironmentVariable("GITHUB_ACTOR");

    [Parameter("Registry password or token - Default is GITHUB_TOKEN"), Secret]
    string? ContainerRegistryToken => TryGetValue(() => ContainerRegistryToken) ??
                                      Environment.GetEnvironmentVariable("GITHUB_TOKEN");

    /// <summary>The image reference without a tag: <c>registry/name</c>.</summary>
    string ContainerImageReference => $"{ContainerRegistry.TrimEnd('/')}/{ContainerImageName.Trim('/')}";
}

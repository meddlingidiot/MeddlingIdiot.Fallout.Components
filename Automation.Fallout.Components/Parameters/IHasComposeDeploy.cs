using Fallout.Common;

namespace Automation.Fallout.Components.Parameters;

/// <summary>
/// Where and how a repository's containers are deployed: locally through Docker Compose, and
/// remotely through a script on the server. Used by <see cref="Components.IDeployComposeLocal"/>,
/// <see cref="Components.IDeployComposeRemote"/> and <see cref="Components.ISmokeTest"/>.
/// </summary>
public interface IHasComposeDeploy : IFalloutBuild
{
    // ── Local ───────────────────────────────────────────────────────────────────────────

    /// <summary>Compose files, in merge order, relative to the repository root.</summary>
    string[] ComposeLocalFiles => ["compose.yaml", "compose.local.yaml"];

    /// <summary>
    /// The env file for local runs, relative to the repository root. Must hold only values that
    /// are safe anywhere — test keys, placeholders. Production secrets never come here.
    /// </summary>
    string ComposeLocalEnvFile => ".env.local";

    /// <summary>The env file to copy from when <see cref="ComposeLocalEnvFile"/> is missing.</summary>
    string ComposeLocalEnvExample => ".env.local.example";

    /// <summary>Compose project name, so local volumes never mix with anything else.</summary>
    string ComposeLocalProject => $"{RootDirectory.Name.ToLowerInvariant().Replace('.', '-')}-local";

    /// <summary>
    /// The services to start. Empty means all of them. Name them when the compose file has a
    /// service that must never start locally — a TLS proxy that would ask Let's Encrypt for real
    /// production hostnames, say.
    /// </summary>
    string[] ComposeLocalServices => [];

    /// <summary>The local health URL to wait for, e.g. <c>http://localhost:5090/healthz</c>.</summary>
    string? ComposeLocalHealthUrl => null;

    // ── Remote ──────────────────────────────────────────────────────────────────────────

    [Parameter("The image tag to deploy remotely: sha-<commit> or a plain version, never 'latest'")]
    string? DeployTag => TryGetValue(() => DeployTag);

    [Parameter("SSH destination for the deploy script, e.g. deploy@203.0.113.7")]
    string? DeployHost => TryGetValue(() => DeployHost) ?? Environment.GetEnvironmentVariable("DEPLOY_HOST");

    [Parameter("Private key for DeployHost, as text - Default is DEPLOY_SSH_KEY"), Secret]
    string? DeploySshKey => TryGetValue(() => DeploySshKey) ?? Environment.GetEnvironmentVariable("DEPLOY_SSH_KEY");

    [Parameter("known_hosts lines pinning DeployHost - Default is DEPLOY_KNOWN_HOSTS")]
    string? DeployKnownHosts => TryGetValue(() => DeployKnownHosts) ??
                                Environment.GetEnvironmentVariable("DEPLOY_KNOWN_HOSTS");

    /// <summary>The public health URL to wait for after a remote deploy.</summary>
    string? DeployHealthUrl => null;

    /// <summary>How long a deploy may take to become healthy before the build fails.</summary>
    TimeSpan DeployHealthTimeout => TimeSpan.FromMinutes(3);
}

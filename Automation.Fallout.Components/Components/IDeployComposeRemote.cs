using System.Runtime.InteropServices;
using Automation.Fallout.Components.Parameters;
using Fallout.Common;
using Fallout.Common.IO;
using Fallout.Common.Tooling;

namespace Automation.Fallout.Components.Components;

/// <summary>
/// Deploys an image that is already in the registry, by asking the server to run its own deploy
/// script with the tag.
/// </summary>
/// <remarks>
/// <para>
/// No build dependency: it deploys <c>--deploy-tag</c>, which must name something immutable —
/// <c>sha-&lt;commit&gt;</c> or a plain version, never <c>latest</c> (see
/// <see cref="ContainerTagDecision.IsDeployable"/>).
/// </para>
/// <para>
/// The work happens on the server. This only connects as <see cref="IHasComposeDeploy.DeployHost"/>
/// and sends the tag; the server's <c>authorized_keys</c> is expected to force the key to run the
/// deploy script, which receives the tag as <c>SSH_ORIGINAL_COMMAND</c>. Secrets therefore stay in
/// the server's own env file — Compose interpolates variables on the machine that runs it, so
/// driving Compose from here would need them here.
/// </para>
/// <para>
/// The host key must be pinned through <see cref="IHasComposeDeploy.DeployKnownHosts"/>: an
/// unknown host is refused, never accepted.
/// </para>
/// </remarks>
public interface IDeployComposeRemote : IHasComposeDeploy
{
    Target DeployRemote => t => t
        .Description("Deploy an existing image tag to the server through its deploy script")
        .Executes(() =>
        {
            var tag = DeployTag;

            if (!ContainerTagDecision.IsDeployable(tag))
            {
                throw new Exception(
                    $"--deploy-tag must be sha-<commit> or a plain version, not '{tag ?? "(none)"}'. " +
                    "'latest' is refused because it does not say what would be running.");
            }

            var host = DeployHost ?? throw new Exception("DeployHost (or DEPLOY_HOST) is required.");
            var key = DeploySshKey ?? throw new Exception("DeploySshKey (or DEPLOY_SSH_KEY) is required.");
            var knownHosts = DeployKnownHosts ??
                             throw new Exception("DeployKnownHosts (or DEPLOY_KNOWN_HOSTS) is required: the host key must be pinned.");

            var scratch = RootDirectory / ".tmp" / "deploy";
            scratch.CreateOrCleanDirectory();

            var keyFile = scratch / "id_deploy";
            var knownHostsFile = scratch / "known_hosts";

            try
            {
                // ssh refuses a key file other users can read. CI secrets often lose their final
                // newline, and OpenSSH rejects a key without one as "invalid format".
                keyFile.WriteAllText(key.Replace("\r\n", "\n").TrimEnd('\n') + "\n");
                knownHostsFile.WriteAllText(knownHosts.Replace("\r\n", "\n").TrimEnd('\n') + "\n");

                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                var arguments = string.Join(' ',
                    "-i", Quote(keyFile),
                    "-o", "IdentitiesOnly=yes",
                    "-o", "BatchMode=yes",
                    "-o", "StrictHostKeyChecking=yes",
                    "-o", $"UserKnownHostsFile={Quote(knownHostsFile)}",
                    host,
                    tag);

                Serilog.Log.Information("Deploying {Tag} to {Host}", tag, host);

                ProcessTasks.StartProcess("ssh", arguments, RootDirectory,
                        logger: (_, line) => Serilog.Log.Information(line))
                    .AssertZeroExitCode();
            }
            finally
            {
                // The key never outlives the step that needed it.
                scratch.DeleteDirectory();
            }

            if (DeployHealthUrl is { Length: > 0 } url && !ContainerCli.WaitForHealthy(url, DeployHealthTimeout))
            {
                throw new Exception($"{url} never became healthy after deploying {tag}.");
            }

            Serilog.Log.Information("Deployed {Tag}", tag);
        });

    private static string Quote(string value) => $"\"{value}\"";
}

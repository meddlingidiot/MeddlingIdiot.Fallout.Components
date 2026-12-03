using Automation.Fallout.Components.Parameters;
using Fallout.Common;
using Fallout.Common.IO;
using static Automation.Fallout.Components.Components.ContainerCli;

namespace Automation.Fallout.Components.Components;

/// <summary>
/// Runs the image <see cref="IContainerImage"/> just built, under Docker Compose on this machine:
/// the same image production would run, with the repository's own compose file.
/// </summary>
/// <remarks>
/// <para>
/// <c>DeployLocal</c> builds, starts <see cref="IHasComposeDeploy.ComposeLocalServices"/> under
/// their own Compose project (so local volumes never mix with anything else), and waits for
/// <see cref="IHasComposeDeploy.ComposeLocalHealthUrl"/>. If the app never becomes healthy it
/// prints the last of its logs and fails, rather than leaving a dead container to be found later.
/// </para>
/// <para>
/// Companions: <c>LogsLocal</c> (recent logs), <c>DownLocal</c> (stop, keep the data) and
/// <c>ResetLocal</c> (stop and delete the local volumes, for a fresh database).
/// </para>
/// </remarks>
public interface IDeployComposeLocal : IContainerImage, IHasComposeDeploy
{
    /// <summary>The <c>docker compose</c> prefix every local target shares.</summary>
    string ComposeLocalCommand
    {
        get
        {
            var files = string.Join(' ', ComposeLocalFiles.Select(f => $"-f {Quote(RootDirectory / f)}"));
            return $"compose -p {ComposeLocalProject} {files} --env-file {Quote(RootDirectory / ComposeLocalEnvFile)}";
        }
    }

    Target DeployLocal => t => t
        .DependsOn(ContainerImage)
        .Description("Run the freshly built image locally under Docker Compose")
        .Executes(() =>
        {
            var envFile = RootDirectory / ComposeLocalEnvFile;

            if (!envFile.FileExists())
            {
                throw new Exception(
                    $"{ComposeLocalEnvFile} is missing. Copy {ComposeLocalEnvExample} to {ComposeLocalEnvFile} " +
                    "and fill in values that are safe on this machine: test keys and placeholders, never production secrets.");
            }

            var services = string.Join(' ', ComposeLocalServices);
            Docker($"{ComposeLocalCommand} up -d --no-build {services}".TrimEnd(), RootDirectory);

            if (ComposeLocalHealthUrl is { Length: > 0 } url)
            {
                if (!WaitForHealthy(url, DeployHealthTimeout))
                {
                    var (_, logs) = TryDocker($"{ComposeLocalCommand} logs --tail 100", RootDirectory);
                    Serilog.Log.Error("Last log lines:{NewLine}{Logs}", Environment.NewLine, logs);

                    throw new Exception($"{url} never became healthy. Logs above; `LogsLocal` shows more.");
                }

                Serilog.Log.Information("Running locally: {Url}", url.Replace("/healthz", "", StringComparison.OrdinalIgnoreCase));
            }
        });

    Target LogsLocal => t => t
        .Description("Show the local containers' recent logs")
        .Executes(() => Docker($"{ComposeLocalCommand} logs --tail 200", RootDirectory));

    Target DownLocal => t => t
        .Description("Stop the local containers, keeping their data")
        .Executes(() => Docker($"{ComposeLocalCommand} down", RootDirectory));

    Target ResetLocal => t => t
        .Description("Stop the local containers and delete their volumes")
        .Executes(() => Docker($"{ComposeLocalCommand} down --volumes", RootDirectory));
}

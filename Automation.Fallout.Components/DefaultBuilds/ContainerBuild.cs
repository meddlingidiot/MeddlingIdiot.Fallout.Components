using Automation.Fallout.Components.Components;
using Fallout.Common;

namespace Automation.Fallout.Components.DefaultBuilds;

/// <summary>
/// A starting composition for a repository that ships a container: test, build the image, push
/// it, and deploy it locally or to a server through its deploy script.
/// </summary>
/// <remarks>
/// A consuming build inherits this, names its image
/// (<see cref="Parameters.IHasContainerImage.ContainerImageName"/>) and, for deploys, its compose
/// files, deploy host and smoke checks. CI then calls the targets it wants:
/// <c>Test ContainerImage PushContainerImage</c> on every push, and
/// <c>DeployRemote SmokeTest --deploy-tag sha-…</c> to deploy.
/// </remarks>
public abstract class ContainerBuild : GitHubActionsBuild, IShowVersion, IClean, IRestore, ICompile,
    IRunUnitTests, IRunIntegrationTests, IGenerateCoverageReport, ITest,
    IContainerImage, IPushContainerImage, IDeployComposeLocal, IDeployComposeRemote, ISmokeTest
{
}

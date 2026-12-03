using Fallout.Common;
using static Automation.Fallout.Components.Components.ContainerCli;

namespace Automation.Fallout.Components.Components;

/// <summary>
/// Pushes the image <see cref="IContainerImage"/> built to its registry.
/// </summary>
/// <remarks>
/// Server builds only, unless <c>--force-container-push</c>, and never for a pull request — see
/// <see cref="ContainerTagDecision"/>. A skipped push logs why rather than failing, so the same
/// target list runs on every branch and simply does less where it should.
/// </remarks>
public interface IPushContainerImage : IContainerImage
{
    Target PushContainerImage => t => t
        .DependsOn(ContainerImage)
        .Description("Push the container image to its registry")
        .Executes(() =>
        {
            var plan = ContainerTags;

            if (!plan.ShouldPush)
            {
                Serilog.Log.Information("Not pushing: {Reason}", plan.Reason);
                return;
            }

            if (!string.IsNullOrEmpty(ContainerRegistryToken))
            {
                var user = ContainerRegistryUser ??
                           throw new Exception("ContainerRegistryUser is required to log in to the registry.");

                Login(ContainerRegistry, user, ContainerRegistryToken);
            }
            else
            {
                Serilog.Log.Information("No registry token given; relying on an existing docker login");
            }

            foreach (var tag in plan.Tags)
            {
                Docker($"push {ContainerImageReference}:{tag}", RootDirectory);
            }

            Serilog.Log.Information("Pushed {Image}: {Reason}", ContainerImageReference, plan.Reason);
        });
}

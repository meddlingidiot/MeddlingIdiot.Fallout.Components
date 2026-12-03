using Automation.Fallout.Components.Components;

namespace Automation.Fallout.Components.UnitTests;

/// <summary>
/// The tagging and push rules for container images. The one that matters most is that a deploy
/// can always name an immutable tag, and that nothing which moves — <c>latest</c> — is ever
/// deployable.
/// </summary>
public class ContainerTagDecisionTests
{
    private static ContainerTagPlan Decide(
        string sha = "3f2a9c1",
        string? semVer = "1.4.0",
        bool isMainBranch = true,
        bool isPullRequest = false,
        bool isServerBuild = true,
        bool forcePush = false) =>
        ContainerTagDecision.Decide(sha, semVer, isMainBranch, isPullRequest, isServerBuild, forcePush);

    [Test]
    public async Task Main_in_CI_gets_sha_version_and_latest_and_pushes()
    {
        var plan = Decide();

        using (Assert.Multiple())
        {
            await Assert.That(plan.Tags).IsEquivalentTo(new[] { "sha-3f2a9c1", "1.4.0", "latest" });
            await Assert.That(plan.ShouldPush).IsTrue();
            await Assert.That(plan.DeployTag).IsEqualTo("sha-3f2a9c1");
        }
    }

    [Test]
    public async Task A_feature_branch_never_gets_latest()
    {
        var plan = Decide(semVer: "1.4.1-build-pipeline.3", isMainBranch: false);

        using (Assert.Multiple())
        {
            await Assert.That(plan.Tags).IsEquivalentTo(new[] { "sha-3f2a9c1", "1.4.1-build-pipeline.3" });
            await Assert.That(plan.ShouldPush).IsTrue();
        }
    }

    [Test]
    public async Task A_pull_request_builds_but_never_pushes()
    {
        var plan = Decide(isPullRequest: true);

        using (Assert.Multiple())
        {
            await Assert.That(plan.ShouldPush).IsFalse();
            await Assert.That(plan.Tags).DoesNotContain("latest");
            await Assert.That(plan.Reason).Contains("pull request");
        }
    }

    [Test]
    public async Task A_developer_machine_pushes_only_when_forced()
    {
        var local = Decide(isServerBuild: false);
        var forced = Decide(isServerBuild: false, forcePush: true);

        using (Assert.Multiple())
        {
            await Assert.That(local.ShouldPush).IsFalse();
            await Assert.That(local.Reason).Contains("--force-container-push");
            await Assert.That(forced.ShouldPush).IsTrue();
        }
    }

    [Test]
    public async Task The_sha_tag_is_always_first()
    {
        var plan = Decide(semVer: null, isMainBranch: false);

        await Assert.That(plan.Tags).IsEquivalentTo(new[] { "sha-3f2a9c1" });
    }

    [Test]
    public async Task Build_metadata_and_slashes_never_reach_a_tag()
    {
        // A '+' or '/' is not legal in an image tag; docker refuses the whole build if one gets in.
        var plan = Decide(semVer: "1.4.1-feature/x+5", isMainBranch: false);

        await Assert.That(plan.Tags[1]).IsEqualTo("1.4.1-feature-x-5");
    }

    [Test]
    public async Task A_commit_is_required()
    {
        await Assert.That(() => Decide(sha: " ")).Throws<ArgumentException>();
    }

    [Test]
    [Arguments("sha-3f2a9c1", true)]
    [Arguments("sha-3f2a9c1e7b0d4a6c8e2f1b3d5a7c9e0f2b4d6a8c", true)]
    [Arguments("1.4.0", true)]
    [Arguments("latest", false)]
    [Arguments("1.4.1-build-pipeline.3", false)]
    [Arguments("sha-XYZ", false)]
    [Arguments("", false)]
    [Arguments(null, false)]
    public async Task Only_immutable_tags_are_deployable(string? tag, bool deployable)
    {
        await Assert.That(ContainerTagDecision.IsDeployable(tag)).IsEqualTo(deployable);
    }
}

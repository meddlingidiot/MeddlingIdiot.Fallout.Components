using System.Linq;
using System.Runtime.InteropServices;
using Automation.Fallout.Components.DefaultBuilds;
using Automation.Fallout.Components.Parameters;
using Fallout.Common;
using Fallout.Common.IO;
using Fallout.Solutions;
using Fallout.Common.Tooling;
using Fallout.Common.Tools.DotNet;
using Fallout.Common.Utilities;
using static Fallout.Common.Tools.DotNet.DotNetTasks;

namespace Automation.Fallout.Components.Components;

public interface IVelopack : IFalloutBuild, IHasSolution, IHasConfiguration, IHasGitVersion, IHasVelopack, IHasArtifacts,
    IHasCodeSigning,
    IDoTag
{
    /// <summary>
    /// The project named by <see cref="IHasVelopack.VelopackProjectName"/>, wherever it sits in the
    /// solution. Solution.GetProject only searches top-level projects, so an app inside a solution
    /// folder (src/ in an .slnx) came back null and was reported as "VelopackProjectName not provided".
    /// </summary>
    Project FindVelopackProject()
    {
        Assert.False(string.IsNullOrEmpty(VelopackProjectName), "VelopackProjectName not provided");

        var project = Solution.AllProjects
            .SingleOrDefault(x => string.Equals(x.Name, VelopackProjectName, StringComparison.Ordinal));

        Assert.NotNull(project,
            $"VelopackProjectName '{VelopackProjectName}' does not match any project in {Solution.Path}. " +
            $"Projects: {string.Join(", ", Solution.AllProjects.Select(x => x.Name))}");

        return project!;
    }

    [Parameter("Version of the Velopack CLI (vpk) to install. Defaults to the newest release.")]
    string? VelopackCliVersion => TryGetValue(() => VelopackCliVersion);

    /// <summary>
    /// Installs the Velopack CLI if it is missing and returns a usable path to it.
    ///
    /// Every target that shells out to vpk must go through this. The install used to live in the
    /// body of <see cref="PreVelopack"/>, behind its "no SAS token" early return, so a build
    /// without AzureBlobSasToken skipped the install and then failed in BuildVelopack with
    /// "Could not find 'vpk'".
    /// </summary>
    string ResolveVelopackCli()
    {
        var existing = FindVelopackCli();
        if (existing != null)
            return existing;

        Serilog.Log.Information("Velopack CLI (vpk) not found. Installing...");

        var versionArgument = string.IsNullOrWhiteSpace(VelopackCliVersion)
            ? string.Empty
            : $" --version {VelopackCliVersion}";

        ProcessTasks.StartProcess("dotnet", $"tool update -g vpk{versionArgument}")
            .AssertZeroExitCode();

        return FindVelopackCli()
               ?? throw new Exception(
                   "Velopack CLI (vpk) is still not resolvable after 'dotnet tool update -g vpk'. " +
                   $"Looked on PATH and in {DotNetToolsDirectory}.");
    }

    /// <summary>The dotnet global tool directory, which is not always on PATH for a running process.</summary>
    AbsolutePath DotNetToolsDirectory =>
        (AbsolutePath)(Environment.GetEnvironmentVariable("DOTNET_CLI_HOME")
                       ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
        / ".dotnet" / "tools";

    private string? FindVelopackCli()
    {
        // 1. Already on PATH - the normal case on a developer machine.
        try
        {
            var onPath = ToolPathResolver.GetPathExecutable("vpk");
            if (!string.IsNullOrWhiteSpace(onPath))
                return onPath;
        }
        catch
        {
            // GetPathExecutable asserts rather than returning null; fall through to the tools directory.
        }

        // 2. The global tool directory. A tool installed during this build lands here, but PATH was
        //    captured when the process started, so step 1 cannot see it on a fresh agent.
        var executable = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "vpk.exe" : "vpk";
        var installed = DotNetToolsDirectory / executable;

        return installed.FileExists() ? installed : null;
    }

    /// <summary>
    /// Writes this release's notes - the commits since the previous release, grouped the way
    /// CHANGELOG.md groups them - to a file for <c>vpk pack --releaseNotes</c>, and returns its
    /// path. Null when git could not be asked, in which case the package simply has no notes.
    /// </summary>
    /// <remarks>
    /// Velopack carries the notes in the package and in the release feed, which is what lets an
    /// installed app show what an available update changes before downloading it. Without
    /// them every asset's NotesMarkdown is empty and there is nothing to show.
    ///
    /// Only this release's commits, not the whole changelog: the feed keeps one entry per
    /// release, so an app several releases behind reads each one's notes in turn.
    /// </remarks>
    string? WriteVelopackReleaseNotes()
    {
        try
        {
            var currentTag = $"v{GitVersion?.MajorMinorPatch}";

            var tagsProcess = ProcessTasks.StartProcess("git", "tag --sort=-version:refname",
                workingDirectory: RootDirectory, logOutput: false);
            tagsProcess.AssertZeroExitCode();
            var previousTag = ChangelogFormatter.PreviousReleaseTag(
                tagsProcess.Output.Select(x => x.Text), currentTag);

            var range = previousTag is null ? "HEAD" : $"{previousTag}..HEAD";
            var logProcess = ProcessTasks.StartProcess("git",
                $"log {range} --pretty=format:\"%s|%h|%an\" --no-merges",
                workingDirectory: RootDirectory, logOutput: false);
            logProcess.AssertZeroExitCode();

            var notes = new System.Text.StringBuilder();
            ChangelogFormatter.AppendCommits(notes, logProcess.Output.Select(x => x.Text), linkCommits: false);

            var path = RootDirectory / ".tmp" / "velopack-release-notes.md";
            path.Parent.CreateDirectory();
            File.WriteAllText(path, notes.ToString());

            Serilog.Log.Information("Release notes since {PreviousTag} written to {Path}",
                previousTag ?? "the first commit", path);
            return path;
        }
        catch (Exception ex)
        {
            // Notes are a courtesy. A release without them is still a release.
            Serilog.Log.Warning(ex, "Could not write Velopack release notes; packing without them");
            return null;
        }
    }

    Target PreVelopack => t => t
        .DependsOn<ITest>(x => x.Test)
        .DependsOn<IUpdateChangelog>()
        .Description("Download existing Velopack releases")
        .Executes(() =>
        {
            if (string.IsNullOrEmpty(AzureBlobSasToken))
            {
                Serilog.Log.Warning("AZURE_BLOB_SAS_TOKEN not provided, skipping download of existing releases");
                return;
            }

            var velopackProject = FindVelopackProject();

            // Decide the channel by branch, as BuildVelopack and ReleaseVelopack do. Prerelease labels are the
            // branch name, so checking the version for "beta" no longer identifies a prerelease.
            var isMainBranch = GitVersion?.BranchName.Equals("main", StringComparison.OrdinalIgnoreCase) ?? false;
            var releaseType = isMainBranch ? "Stable" : "Prerelease";
            var channel = $"{VelopackProjectName}-{releaseType}-{VelopackChannel}";
            var downloadDir = VelopackPublishDirectory;

            Serilog.Log.Information("Downloading existing releases from Azure Blob Storage...");
            Serilog.Log.Information("Channel: {Channel}", channel);
            Serilog.Log.Information("Download Directory: {Directory}", downloadDir);

            var vpkToolPath = ResolveVelopackCli();

            downloadDir.CreateDirectory();

            var vpkArgs = $"download az " +
                          $"--container {VelopackBlobContainer} " +
                          $"--account {AzureBlobAccount} " +
                          $"--sas \"{AzureBlobSasToken}\" " +
                          $"--channel {channel} " +
                          $"--outputDir \"{downloadDir}\"";
            
            if (releaseType == "Prerelease")
            {
                vpkArgs += $" --delta None";
            }
            
            if (!string.IsNullOrEmpty(AzureBlobEndpoint))
            {
                vpkArgs += $" --endpoint {AzureBlobEndpoint}";
            }

            if (!string.IsNullOrEmpty(AzureBlobTimeout))
            {
                vpkArgs += $" --timeout {AzureBlobTimeout}";
            }

            Serilog.Log.Information("Running: vpk {Args}", vpkArgs.Replace(AzureBlobSasToken, "***"));

            ProcessTasks.StartProcess(vpkToolPath, vpkArgs, workingDirectory: RootDirectory)
                .WaitForExit();
        });

    Target BuildVelopack => t => t
        .DependsOn(PreVelopack)
        .Description("Build Velopack release package")
        .Executes(() =>
        {
            var velopackProject = FindVelopackProject();
            
            var version = GitVersion?.FullSemVer.Replace('+', '-') ?? "0.0.0-local";
            var isMainBranch = GitVersion?.BranchName.Equals("main", StringComparison.OrdinalIgnoreCase) ?? false;
            var releaseType = isMainBranch ? "Stable" : "Prerelease";
            var channel = $"{VelopackProjectName}-{releaseType}-{VelopackChannel}";
            var netRuntime = $"win-x64";
            
            var targetFrameworks = velopackProject.GetTargetFrameworks();
            var useNetRuntime = targetFrameworks.Any(x => x.StartsWith("net10.0", StringComparison.OrdinalIgnoreCase));

            Serilog.Log.Information("Building Velopack package for {Project} version {Version}", VelopackProjectName,
                version);
            Serilog.Log.Information("Release Type: {ReleaseType}", releaseType);
            Serilog.Log.Information("Channel: {Channel}", channel);

            // Publish the application to temp directory (not artifacts)
            var publishDirectory = RootDirectory / ".tmp" / "velopack-build";
            publishDirectory.CreateOrCleanDirectory();
            Serilog.Log.Information("Publishing application to {Directory}", publishDirectory);

            DotNetPublish(s => s
                .SetProject(velopackProject)
                .SetConfiguration(Configuration)
                .SetOutput(publishDirectory)
                .SetRuntime("win-x64")
                .SetSelfContained(true)
                .SetProperty("PublishSingleFile", "false")
                .SetAssemblyVersion(GitVersion?.AssemblySemVer)
                .SetFileVersion(GitVersion?.AssemblySemFileVer)
                .SetInformationalVersion(GitVersion?.InformationalVersion));

            // Find the main executable
            var executables = Directory.GetFiles(publishDirectory, "*.exe", SearchOption.TopDirectoryOnly);
            Assert.NotEmpty(executables, $"No .exe files found in publish directory: {publishDirectory}");

            var mainExe = executables.FirstOrDefault(e =>
                              Path.GetFileName(e).Equals($"{VelopackProjectName}.exe",
                                  StringComparison.OrdinalIgnoreCase))
                          ?? executables.First();
            var mainExeName = Path.GetFileName(mainExe);

            Serilog.Log.Information("Main executable: {MainExe}", mainExeName);

            // Build Velopack package
            var vpkArgs = $"pack " +
                          $"--packId {VelopackProjectName} " +
                          $"--packVersion {version} " +
                          $"--packDir \"{publishDirectory}\" " +
                          $"--mainExe {mainExeName} " +
                          $"--channel {channel} " +
                          //(useNetRuntime ? $"--runtime {netRuntime} " : "") +
                          $"--outputDir \"{VelopackPublishDirectory}\"";

            //Serilog.Log.Information("SslComUsername: {SslComUsername}}", SslComUsername);
            // Add signing parameters if configured
            //if (!string.IsNullOrEmpty(SslComUsername) && !string.IsNullOrEmpty(SslComPassword))
            //{
            //    vpkArgs += $" --signParams \"/fd sha256 /tr http://timestamp.ssl.com /td sha256 /n \\\"{CodeSigningCertificateName}\\\"\"";
            //    Serilog.Log.Information("Code signing enabled");
            //}
            
            if (!string.IsNullOrEmpty(VelopackIconPath) && File.Exists(VelopackIconPath))
            {
                vpkArgs += $" --icon \"{VelopackIconPath}\"";
                Serilog.Log.Information("Using icon: {VelopackIconPath}", VelopackIconPath);
            }

            var splash = VelopackSplash.Choose(VelopackSplashImagePath, AzureBlobAccount, RootDirectory);
            string? splashPath = splash.Source switch
            {
                VelopackSplashSource.Configured => splash.Path,
                VelopackSplashSource.MeddlingIdiotDefault => (string)(RootDirectory / ".tmp" / "velopack-splash.png"),
                _ => null,
            };
            if (splash.Source == VelopackSplashSource.MeddlingIdiotDefault)
            {
                VelopackSplash.WriteMeddlingIdiotSplash(splashPath!);
            }
            if (splash.ConfiguredPathMissing)
            {
                Serilog.Log.Warning("{Reason}", splash.Reason);
            }
            else
            {
                Serilog.Log.Information("{Reason}", splash.Reason);
            }
            if (splashPath is not null)
            {
                vpkArgs += $" --splashImage \"{splashPath}\"";
            }

            var releaseNotesPath = WriteVelopackReleaseNotes();
            if (releaseNotesPath is not null)
            {
                vpkArgs += $" --releaseNotes \"{releaseNotesPath}\"";
            }

            var vpkToolPath = ResolveVelopackCli();

            Serilog.Log.Information("Creating Velopack package...");
            Serilog.Log.Information("Running: vpk {Args}", vpkArgs);

            var process = ProcessTasks.StartProcess(vpkToolPath, vpkArgs, workingDirectory: RootDirectory, logOutput: true);
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                var output = string.Join(Environment.NewLine, process.Output.Select(o => o.Text));
                Serilog.Log.Error("Velopack command output: {Output}", output);

                if (output.Contains("equal or greater to the current version"))
                {
                    Serilog.Log.Warning("Version {Version} already exists in channel. Skipping package creation.",
                        version);
                }
                else
                {
                    Serilog.Log.Error("Velopack pack failed with exit code {ExitCode}", process.ExitCode);
                    throw new Exception($"Velopack pack failed with exit code {process.ExitCode}: {output}");
                }
            }
            else
            {
                Serilog.Log.Information("Velopack package built successfully");
            }

            // List created files
            var createdFiles = Directory.GetFiles(VelopackPublishDirectory, "*", SearchOption.TopDirectoryOnly);
            foreach (var file in createdFiles)
            {
                Serilog.Log.Information("  - {File}", Path.GetFileName(file));
            }
        });

    Target ReleaseVelopack => t => t
        .DependsOn(BuildVelopack)
        .When(IsServerBuild || ForceTagRelease, _ => _
            .Triggers<ITagRelease>(x => x.TagRelease))
        .Description("Upload Velopack releases")
        .Executes(() =>
        {
            if (string.IsNullOrEmpty(AzureBlobSasToken))
            {
                Serilog.Log.Warning("AZURE_BLOB_SAS_TOKEN not provided, skipping upload");
                return;
            }
            var velopackProject = FindVelopackProject();
            
            var isMainBranch = GitVersion?.BranchName.Equals("main", StringComparison.OrdinalIgnoreCase) ?? false;
            var releaseType = isMainBranch ? "Stable" : "Prerelease";
            var channel = $"{VelopackProjectName}-{releaseType}-{VelopackChannel}";
            var keepMaxReleases = KeepMaxReleases; // PreRelease could keep fewer, but 1 was not enough

            var assetsFile = VelopackPublishDirectory / $"assets.{channel}.json";
            if (!assetsFile.Exists())
            {
                Serilog.Log.Warning("No assets file found for channel '{Channel}', skipping upload (pack was likely skipped because this version already exists)", channel);
                return;
            }

            Serilog.Log.Information("Uploading Velopack releases to Azure Blob Storage...");
            Serilog.Log.Information("Channel: {Channel}", channel);
            Serilog.Log.Information("Keep Max Releases: {KeepMaxReleases}", keepMaxReleases);
            Serilog.Log.Information("Source Directory: {Directory}", VelopackPublishDirectory);

            var vpkArgs = $"upload az " +
                          $"--outputDir \"{VelopackPublishDirectory}\" " +
                          $"--container {VelopackBlobContainer} " +
                          $"--account {AzureBlobAccount} " +
                          $"--sas \"{AzureBlobSasToken}\" " +
                          $"--channel {channel} " +
                          $"--keepMaxReleases {keepMaxReleases}";

            if (!string.IsNullOrEmpty(AzureBlobEndpoint))
            {
                vpkArgs += $" --endpoint {AzureBlobEndpoint}";
            }

            if (!string.IsNullOrEmpty(AzureBlobTimeout))
            {
                vpkArgs += $" --timeout {AzureBlobTimeout}";
            }

            var vpkToolPath = ResolveVelopackCli();

            Serilog.Log.Information("Running: vpk {Args}", vpkArgs.Replace(AzureBlobSasToken, "***"));

            ProcessTasks.StartProcess(vpkToolPath, vpkArgs, workingDirectory: RootDirectory)
                .AssertZeroExitCode();

            Serilog.Log.Information("Successfully uploaded Velopack releases");
            Serilog.Log.Information("Update URL: {Url}/{Container}/{Channel}", AzureBlobEndpoint, VelopackBlobContainer,
                channel);
        });
}

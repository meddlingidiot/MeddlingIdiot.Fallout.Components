namespace Automation.Fallout.Builder.Models;

/// <summary>
/// Known-good versions and paths used when migrating a Nuke repository to Fallout.
/// </summary>
public static class MigrationDefaults
{
    /// <summary>
    /// The Fallout.Common version that matches the current Automation.Fallout.Components package.
    /// A blind Nuke -> Fallout rename leaves the old Nuke.Common version behind (e.g. 10.1.0), which
    /// resolves an unrelated 10.x Fallout.Common from nuget.org and fails restore with NU1605.
    /// </summary>
    public const string FalloutCommonVersion = "10.5.1";

    /// <summary>
    /// The MeddlingIdiot.Fallout.Components version to pin when the project still references one of
    /// the old Automation.* component packages. Last resort only - the repository's own feeds
    /// and its existing pin both win over this, so it does not track routine releases.
    /// </summary>
    /// <remarks>
    /// Bump this only when the Fallout.Common line moves. This package carries a hard dependency on
    /// one exact <see cref="FalloutCommonVersion"/>, and a pair that disagrees fails restore with
    /// NU1605. 1.0.40 is the first release built against Fallout.Common 10.5.1; 1.0.31 through
    /// 1.0.39 build against 10.5.0, and 1.0.24 through 1.0.30 against 10.4.0. The AFTR feed's
    /// 1.0.14-beta.2 that once sat here does not exist under this id.
    /// </remarks>
    public const string ComponentsVersion = "1.0.40";

    /// <summary>
    /// The Fallout CLI package id. The tool ships under two ids: fallout.globaltool carries the
    /// publicly listed 10.x line, fallout.cli carries 10.3.41-10.3.47 and the unlisted 11.x line.
    /// Both expose the same 'fallout' shim, so nothing that invokes it needs to change.
    /// </summary>
    public const string GlobalToolPackageId = "fallout.globaltool";

    /// <summary>
    /// Version of the Fallout CLI written into .config/dotnet-tools.json in place of nuke.globaltool.
    /// Kept on <see cref="FalloutCommonVersion"/>'s line: fallout.cli has no 10.5.1 build, so pinning
    /// that id at this version fails 'dotnet tool restore'.
    /// </summary>
    public const string GlobalToolVersion = "10.5.1";

    public const string TargetFramework = "net10.0";

    /// <summary>
    /// The .NET SDK written into global.json, with rollForward latestFeature.
    /// </summary>
    /// <remarks>
    /// Migrations used to pin NuGet.Packaging in build/_build.csproj to match the NuGet.Frameworks
    /// this SDK's MSBuild binds; that pin is now removed, and NuGet.Packaging comes from
    /// Fallout.Common alone. Fallout.Common 10.5.1 brings 7.9.0, and a Fallout build on SDK 11.0.100
    /// (NuGet.Frameworks 8.0.0.0) compiles cleanly with it.
    /// </remarks>
    public const string SdkVersion = "11.0.100";

    /// <summary>The package the old NuGet.Frameworks pin was written against; migrate removes it.</summary>
    public const string RetiredNuGetPackagingPin = "NuGet.Packaging";

    public const string GitVersionToolPackageId = "gitversion.tool";

    /// <summary>
    /// GitVersion.Tool version for PackageDownload and the tool manifest. Stays on the 6.x line while
    /// <see cref="FalloutCommonVersion"/> does: Fallout.Common 10.5.1's GitVersion wrapper passes
    /// Windows-style switches (/output json, /nofetch, /updateassemblyinfo) and reads PreReleaseTag
    /// from the JSON. GitVersion 7 accepts only POSIX switches (--output, --no-fetch), renames
    /// PreReleaseTag to PreReleaseLabel and nests GitVersion.yml under calculation:/output:, so a
    /// 7.x pin breaks every build that asks for a version. Move to 7 only with a Fallout that speaks it.
    /// </summary>
    public const string GitVersionToolVersion = "6.8.2";

    public const string ReportGeneratorVersion = "5.5.11";

    /// <summary>Legacy Nuke configuration directory, replaced by <see cref="FalloutConfigDirectory"/>.</summary>
    public const string NukeConfigDirectory = ".nuke";

    public const string FalloutConfigDirectory = ".fallout";
}

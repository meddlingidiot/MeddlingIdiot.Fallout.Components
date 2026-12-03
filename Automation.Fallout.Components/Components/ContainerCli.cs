using System.Diagnostics;
using Fallout.Common.IO;
using Fallout.Common.Tooling;

namespace Automation.Fallout.Components.Components;

/// <summary>
/// The Docker CLI, as the container components call it.
/// </summary>
/// <remarks>
/// The components drive <c>docker</c> and <c>docker compose</c> as commands rather than through
/// Fallout's generated settings classes. What lands in the build log is then exactly what a person
/// would type to reproduce a failure, and Compose — which Fallout does not wrap — works the same
/// way as everything else.
/// </remarks>
internal static class ContainerCli
{
    /// <summary>
    /// Runs <c>docker</c> and fails the build on a non-zero exit. Docker and BuildKit write their
    /// progress to stderr, so stderr is logged as information: the exit code is what decides.
    /// </summary>
    public static IReadOnlyCollection<Output> Docker(string arguments, AbsolutePath workingDirectory)
    {
        var process = ProcessTasks.StartProcess(
            "docker", arguments, workingDirectory,
            logger: (_, line) => Serilog.Log.Information(line));

        process.AssertZeroExitCode();
        return process.Output;
    }

    /// <summary>
    /// Runs <c>docker</c> and returns its exit code and stdout, without failing. Gives up after
    /// <paramref name="timeout"/> and reports exit code -1: an engine that is half-started (Docker
    /// Desktop still initialising) accepts the connection and then never answers.
    /// </summary>
    public static (int ExitCode, string Output) TryDocker(
        string arguments, AbsolutePath workingDirectory, TimeSpan? timeout = null)
    {
        var process = ProcessTasks.StartProcess(
            "docker", arguments, workingDirectory,
            timeout: (int)(timeout ?? TimeSpan.FromMinutes(2)).TotalMilliseconds,
            logOutput: false, logInvocation: false);

        if (!process.WaitForExit())
        {
            return (-1, "");
        }

        var stdout = string.Join(Environment.NewLine,
            process.Output.Where(o => o.Type == OutputType.Std).Select(o => o.Text));

        return (process.ExitCode, stdout);
    }

    /// <summary>
    /// Fails fast, with a message that says what to do, when no Docker engine is reachable. The
    /// usual cause on a developer machine is Docker Desktop not running, and the CLI's own error
    /// for that is a named-pipe path nobody recognises.
    /// </summary>
    public static void AssertDockerAvailable(AbsolutePath workingDirectory)
    {
        var (exitCode, version) = TryDocker("info --format {{.ServerVersion}}", workingDirectory, TimeSpan.FromSeconds(20));

        if (exitCode != 0 || string.IsNullOrWhiteSpace(version))
        {
            throw new Exception(
                "No Docker engine answered within 20 seconds. On a developer machine, start Docker Desktop and " +
                "wait for it to say the engine is running; on CI, use a runner with Docker (ubuntu-latest has it).");
        }

        Serilog.Log.Information("Docker engine {Version}", version.Trim());
    }

    /// <summary>
    /// <c>docker login</c> with the password on stdin, so it never appears in a process listing
    /// or the build log.
    /// </summary>
    public static void Login(string registry, string user, string token)
    {
        var startInfo = new ProcessStartInfo("docker", $"login {registry} --username {user} --password-stdin")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = Process.Start(startInfo) ?? throw new Exception("Could not start docker login.");
        process.StandardInput.Write(token);
        process.StandardInput.Close();

        var error = process.StandardError.ReadToEnd();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new Exception($"docker login to {registry} failed: {error.Trim()}");
        }

        Serilog.Log.Information("Logged in to {Registry} as {User}", registry, user);
    }

    /// <summary>
    /// Polls <paramref name="url"/> until it answers 200 or <paramref name="timeout"/> passes.
    /// Returns false on timeout rather than throwing, so the caller can gather logs first.
    /// </summary>
    public static bool WaitForHealthy(string url, TimeSpan timeout)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var deadline = DateTime.UtcNow + timeout;
        var attempt = 0;

        while (DateTime.UtcNow < deadline)
        {
            attempt++;

            try
            {
                using var response = http.GetAsync(url).GetAwaiter().GetResult();

                if ((int)response.StatusCode == 200)
                {
                    Serilog.Log.Information("{Url} is healthy after {Attempts} attempt(s)", url, attempt);
                    return true;
                }

                Serilog.Log.Information("{Url} answered {Status}; waiting", url, (int)response.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Serilog.Log.Information("{Url} not answering yet ({Error}); waiting", url, ex.Message);
            }

            Thread.Sleep(TimeSpan.FromSeconds(3));
        }

        return false;
    }

    /// <summary>Quotes a path or value for a command line.</summary>
    public static string Quote(string value) => $"\"{value}\"";
}

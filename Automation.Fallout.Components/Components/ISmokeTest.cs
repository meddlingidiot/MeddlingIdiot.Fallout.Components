using System.Net;
using Automation.Fallout.Components.Parameters;
using Fallout.Common;

namespace Automation.Fallout.Components.Components;

/// <summary>One request a deployed app must answer as expected.</summary>
/// <param name="Path">Relative to <see cref="ISmokeTest.SmokeBaseUrl"/>, e.g. <c>/healthz</c>.</param>
/// <param name="ExpectedStatus">The status that means "working".</param>
/// <param name="Method">GET by default.</param>
/// <param name="LocationStartsWith">For a redirect, where it must point; checked when set.</param>
public sealed record SmokeCheck(
    string Path,
    HttpStatusCode ExpectedStatus,
    string Method = "GET",
    string? LocationStartsWith = null);

/// <summary>
/// Checks a deployed app answers the requests the consuming build lists, after a local or remote
/// deploy.
/// </summary>
/// <remarks>
/// The component only runs the checks. Which requests matter is the app's business, so the
/// consuming build declares <see cref="SmokeChecks"/>. Redirects are not followed: a redirect to
/// the sign-in page is often exactly the answer that proves authorization came up. Every check
/// runs, and the build fails once at the end listing every one that did not answer as expected.
/// </remarks>
public interface ISmokeTest : IHasComposeDeploy
{
    [Parameter("Base URL to smoke-test, e.g. http://localhost:5090 or https://example.com")]
    string? SmokeBaseUrl => TryGetValue(() => SmokeBaseUrl);

    /// <summary>The requests to make. Empty means the target does nothing.</summary>
    IReadOnlyList<SmokeCheck> SmokeChecks => [];

    Target SmokeTest => t => t
        .TryAfter<IDeployComposeLocal>(x => x.DeployLocal)
        .TryAfter<IDeployComposeRemote>(x => x.DeployRemote)
        .Description("Check the deployed app answers as expected")
        .Executes(() =>
        {
            if (SmokeChecks.Count == 0)
            {
                Serilog.Log.Information("No smoke checks declared");
                return;
            }

            var baseUrl = SmokeBaseUrl?.TrimEnd('/') ??
                          throw new Exception("--smoke-base-url is required, e.g. http://localhost:5090.");

            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(30),
            };

            var failures = new List<string>();

            foreach (var check in SmokeChecks)
            {
                var url = baseUrl + check.Path;

                try
                {
                    using var request = new HttpRequestMessage(new HttpMethod(check.Method), url);
                    using var response = http.SendAsync(request).GetAwaiter().GetResult();

                    var status = (int)response.StatusCode;
                    var location = response.Headers.Location?.ToString();

                    var ok = response.StatusCode == check.ExpectedStatus
                             && (check.LocationStartsWith is null
                                 || location?.Contains(check.LocationStartsWith, StringComparison.OrdinalIgnoreCase) == true);

                    Serilog.Log.Information("{Result} {Method} {Url} -> {Status}{Location}",
                        ok ? "PASS" : "FAIL", check.Method, url, status,
                        location is null ? "" : $" ({location})");

                    if (!ok)
                    {
                        failures.Add($"{check.Method} {check.Path}: expected {(int)check.ExpectedStatus}" +
                                     (check.LocationStartsWith is null ? "" : $" to {check.LocationStartsWith}") +
                                     $", got {status}{(location is null ? "" : $" to {location}")}");
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    Serilog.Log.Information("FAIL {Method} {Url} -> {Error}", check.Method, url, ex.Message);
                    failures.Add($"{check.Method} {check.Path}: {ex.Message}");
                }
            }

            if (failures.Count > 0)
            {
                throw new Exception($"{failures.Count} smoke check(s) failed:{Environment.NewLine}" +
                                    string.Join(Environment.NewLine, failures));
            }
        });
}

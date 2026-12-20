using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Distribution;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class CandidateVerifier(IConfiguration configuration, ISovereignRelease? release, IEgress? egress = null, ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    public async Task<CandidateVerificationReport> VerifyAsync(string repoRoot, CancellationToken cancellationToken = default)
    {
        var candidateUrl = $"http://localhost:{configuration.GetValue(CandidateHosting.CandidatePortKey, CandidateHosting.DefaultCandidatePort)}";
        var baselineUrl = configuration["IntoChatOS:Candidate:BaselineUrl"] ?? $"http://localhost:{configuration.GetValue("IntoChatOS:Http:UiPort", 5080)}";
        var steps = new List<string>();
        var warnings = new List<string>();
        var buildExit = await BuildCandidateAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        steps.Add($"build-candidate: {(buildExit == 0 ? "ok" : $"exit {buildExit}")}");

        var egressClient = egress ?? throw new InvalidOperationException("Candidate verification needs the declared candidate-verification egress client.");
        using var http = egressClient.Client(CandidateVerificationExtensions.CandidateEgressClient);
        http.Timeout = TimeSpan.FromSeconds(20);
        var candidateHealth = await ProbeAsync(http, candidateUrl, cancellationToken).ConfigureAwait(false);
        var baselineHealth = await ProbeAsync(http, baselineUrl, cancellationToken).ConfigureAwait(false);
        steps.Add($"candidate-health:{(candidateHealth ? "up" : "down")}");
        steps.Add($"baseline-health:{(baselineHealth ? "up" : "down")}");

        var liveSpans = IntoChat.Aspire.AspireLiveTelemetry.SnapshotSpans();
        var errorSpans = liveSpans.Count(static s => string.Equals(s.Status, "Error", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(s.Error));
        steps.Add(string.Create(CultureInfo.InvariantCulture, $"otlp-live-error-spans:{errorSpans}"));
        if (errorSpans > 0)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Detected {errorSpans} OTLP error trace span(s) during candidate verification window."));
        }

        var (candOk, candScore, candKnots) = await EvaluateCandidateAsync(http, candidateUrl, candidateHealth, steps, warnings, cancellationToken).ConfigureAwait(false);
        var (baseScore, baseKnots) = await EvaluateBaselineAsync(http, baselineUrl, baselineHealth, steps, warnings, cancellationToken).ConfigureAwait(false);
        var passed = buildExit == 0 && candOk && errorSpans == 0 && (!candidateHealth || candScore >= 0);
        var summary = passed
            ? string.Create(CultureInfo.InvariantCulture, $"candidate verified at {candidateUrl}: score {candScore} vs baseline {baseScore}, knots {candKnots} vs {baseKnots}.")
            : string.Create(CultureInfo.InvariantCulture, $"candidate verification failed at {candidateUrl}: score {candScore} vs baseline {baseScore}.");
        return new CandidateVerificationReport(passed, summary, candidateUrl, candScore, baseScore, candKnots, baseKnots, [.. steps], [.. warnings]);
    }

    private static async Task<(bool Ok, int Score, int Knots)> EvaluateCandidateAsync(
        HttpClient http,
        string candidateUrl,
        bool candidateHealth,
        List<string> steps,
        List<string> warnings,
        CancellationToken ct)
    {
        if (!candidateHealth)
        {
            warnings.Add($"kernel-candidate is not running at {candidateUrl}; start it with the dashboard (it is WithExplicitStart) before re-running verify-candidate.");
            return (false, 0, 0);
        }

        var simulation = await RunMcpSimulationAsync(http, candidateUrl, ct).ConfigureAwait(false);
        steps.Add($"mcp-simulation:{(simulation.Ok ? "ok" : "refused")}");
        if (!simulation.Ok)
        {
            warnings.Add("MCP simulation refused: " + simulation.Detail);
        }

        var (score, knots) = await ScorecardAsync(http, candidateUrl, ct).ConfigureAwait(false);
        steps.Add(string.Create(CultureInfo.InvariantCulture, $"candidate-scorecard:score={score},knots={knots}"));
        return (simulation.Ok, score, knots);
    }

    private static async Task<(int Score, int Knots)> EvaluateBaselineAsync(
        HttpClient http,
        string baselineUrl,
        bool baselineHealth,
        List<string> steps,
        List<string> warnings,
        CancellationToken ct)
    {
        if (!baselineHealth)
        {
            warnings.Add($"stable baseline at {baselineUrl} is not running; comparison uses an empty baseline.");
            return (0, 0);
        }

        var (score, knots) = await ScorecardAsync(http, baselineUrl, ct).ConfigureAwait(false);
        steps.Add(string.Create(CultureInfo.InvariantCulture, $"baseline-scorecard:score={score},knots={knots}"));
        return (score, knots);
    }

    private async Task<int> BuildCandidateAsync(string repoRoot, CancellationToken ct)
    {
        if (release is not null && configuration.GetValue<bool>("IntoChatOS:Candidate:BuildThroughRelease"))
        {
            var options = new DistributionOptions { RepoRoot = repoRoot, Platform = ClientPlatformTargets.Parse("sovereign-x64"), Configuration = "Release" };
            _ = await release.AssertPackagingInputsAsync(options, ct).ConfigureAwait(false);
        }

        var project = Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj");
        _logger.LogInformation("Building the candidate kernel {Project}...", project);
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in (string[])["build", project, "-c", "Release", "--nologo", "-v", "q"]) { psi.ArgumentList.Add(arg); }

        using var process = Process.Start(psi);
        if (process is null) { return 1; }

        var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        var error = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            var detail = error + output;
            _logger.LogWarning("Candidate build failed: {Error}", detail.Length > 600 ? detail[..600] : detail);
        }

        return process.ExitCode;
    }

    private static async Task<bool> ProbeAsync(HttpClient http, string baseUrl, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(baseUrl + "/health", ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    private static async Task<(bool Ok, string Detail)> RunMcpSimulationAsync(HttpClient http, string baseUrl, CancellationToken ct)
    {
        try
        {
            var initParams = new JsonObject { ["protocolVersion"] = "2025-03-26", ["clientInfo"] = new JsonObject { ["name"] = "verify-candidate", ["version"] = "1.0" }, ["capabilities"] = new JsonObject() };
            var init = await PostRpcAsync(http, baseUrl, "initialize", initParams, ct).ConfigureAwait(false);
            if (!init.Ok)
            {
                return (false, init.Detail);
            }

            var tools = await PostRpcAsync(http, baseUrl, "tools/list", new JsonObject(), ct).ConfigureAwait(false);
            return tools.Ok ? (true, "initialized") : (false, tools.Detail);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return (false, error.Message);
        }
    }

    private static async Task<(int Score, int Knots)> ScorecardAsync(HttpClient http, string baseUrl, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(baseUrl + "/ai/gi/scorecard", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (0, 0);
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var score = json.RootElement.TryGetProperty("score", out var s) && s.TryGetInt32(out var value) ? value : 0;
            var knots = json.RootElement.TryGetProperty("knotCount", out var k) && k.TryGetInt32(out var kv) ? kv : 0;
            return (score, knots);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return (0, 0);
        }
    }

    private static async Task<(bool Ok, string Detail)> PostRpcAsync(HttpClient http, string baseUrl, string method, JsonObject parameters, CancellationToken ct)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters };
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/mcp")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? (true, text) : (false, $"{(int)response.StatusCode} {text}");
    }
}

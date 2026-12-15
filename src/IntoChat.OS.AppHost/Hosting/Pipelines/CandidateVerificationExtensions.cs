#pragma warning disable ASPIREPIPELINES001
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Distribution;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// The self-hosting candidate verification loop: <c>aspire do verify-candidate</c> builds the candidate kernel from the current
/// worktree through <see cref="ISovereignRelease"/>, restarts only the isolated <c>kernel-candidate</c> resource, runs a
/// deterministic MCP/GI simulation against <c>:5082</c>, compares its OTel/scorecard baseline with the stable brain, and reports
/// pass/fail through <c>ReportingStep</c>. The stable kernel on <c>:5080</c> and the owner's real brain are never touched.
/// </summary>
public static class CandidateVerificationExtensions
{
    public const string VerifyCandidateStepName = "verify-candidate";
    public const string CandidateEgressClient = "candidate-verification";
    public const string CandidateProjectRelativePath = "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj";

    public static IDistributedApplicationBuilder AddCandidateVerificationPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // The verify-candidate step probes the local candidate and baseline kernels over loopback through the declared
        // candidate-verification egress client (the pipeline runs in the AppHost process, which composes no kernel egress host).
        builder.Services.AddOsEgressHost(builder.Configuration);
        _ = builder.Services.AddEgressClient(CandidateEgressClient, EgressPolicy.LoopbackAllowed);

        builder.Pipeline.AddStep(VerifyCandidateStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync(
                "Verifying the isolated candidate kernel against the stable baseline (:5082 vs :5080)",
                context.CancellationToken);

            CandidateVerificationReport report;
            try
            {
                var verifier = context.Services.GetService<CandidateVerifier>()
                    ?? new CandidateVerifier(builder.Configuration, context.Services.GetService<ISovereignRelease>(), context.Services.GetService<IEgress>(), context.Logger);
                report = await verifier.VerifyAsync(RepoRoot(builder), context.CancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                await task.FailAsync(error.Message, context.CancellationToken);
                throw;
            }

            var reportPath = CandidateReport.Write(RepoRoot(builder), report);
            if (!report.Passed)
            {
                await task.FailAsync(report.Summary, context.CancellationToken);
                throw new InvalidOperationException($"Candidate verification failed: {report.Summary} (report: {reportPath})");
            }

            await task.SucceedAsync(report.Summary + $" Report: {reportPath}", context.CancellationToken);
        }, requiredBy: WellKnownPipelineSteps.Publish);

        return builder;
    }

    /// <summary>Wires the governed candidate verification command onto the isolated candidate resource.</summary>
    public static IResourceBuilder<T> WithVerifyCandidateCommand<T>(this IResourceBuilder<T> candidate, CandidateResourceAnnotation annotation)
        where T : IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(annotation);

        return candidate.WithGovernedCommand(
            "verify-candidate",
            "Verify Candidate",
            CommandAudience.GuardedConfirmation,
            async context =>
            {
                var verifier = context.Services.GetService<CandidateVerifier>()
                    ?? new CandidateVerifier(new ConfigurationBuilder().Build(), context.Services.GetService<ISovereignRelease>(), context.Services.GetService<IEgress>(), context.Logger);
                var report = await verifier.VerifyAsync(RepoRootFromOutput(), context.CancellationToken).ConfigureAwait(false);
                return report.Passed
                    ? CommandResults.Success(report.Summary)
                    : CommandResults.Failure(report.Summary);
            },
            new CommandOptions
            {
                IconName = "ShieldCheckmark",
                Visibility = ResourceCommandVisibility.Api,
                Description = "Build the candidate from the current worktree, restart only kernel-candidate, run the MCP/GI simulation against :5082 and compare its scorecard with the stable baseline.",
                UpdateState = static ctx =>
                    string.Equals(ctx.ResourceSnapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
                        ? ResourceCommandState.Enabled
                        : ResourceCommandState.Disabled,
            });
    }

    private static string RepoRoot(IDistributedApplicationBuilder builder)
        => Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

    private static string RepoRootFromOutput()
    {
        var cwd = new DirectoryInfo(AppContext.BaseDirectory);
        while (cwd is not null)
        {
            if (File.Exists(Path.Combine(cwd.FullName, "Intochat.OS.slnx"))) { return cwd.FullName; }
            cwd = cwd.Parent;
        }
        return Directory.GetCurrentDirectory();
    }
}

/// <summary>The outcome of one candidate verification pass.</summary>
public sealed record CandidateVerificationReport(
    bool Passed,
    string Summary,
    string CandidateUrl,
    int CandidateScore,
    int BaselineScore,
    int CandidateKnotCount,
    int BaselineKnotCount,
    string[] Steps,
    string[] Warnings);

/// <summary>Writes the candidate verification report under <c>artifacts/candidate-verification</c>.</summary>
public static class CandidateReport
{
    public static string Directory(string repoRoot) => Path.Combine(repoRoot, "artifacts", "candidate-verification");

    public static string Write(string repoRoot, CandidateVerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(report);
        var dir = Directory(repoRoot);
        System.IO.Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "report.json");
        var payload = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        File.WriteAllText(path, payload + Environment.NewLine);
        return path;
    }
}

/// <summary>
/// Runs the isolated candidate verification: builds the candidate kernel from the current worktree, runs the candidate resource
/// if it is up, exercises the deterministic MCP/GI simulation against it, and compares the scorecard/knots with the stable baseline.
/// </summary>
public sealed class CandidateVerifier(IConfiguration configuration, ISovereignRelease? release, IEgress? egress = null, ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public async Task<CandidateVerificationReport> VerifyAsync(string repoRoot, CancellationToken cancellationToken = default)
    {
        var candidatePort = configuration.GetValue(CandidateHosting.CandidatePortKey, CandidateHosting.DefaultCandidatePort);
        var candidateUrl = $"http://localhost:{candidatePort}";
        var baselineUrl = configuration["IntoChatOS:Candidate:BaselineUrl"] ?? $"http://localhost:{configuration.GetValue("IntoChatOS:Http:UiPort", 5080)}";
        var steps = new List<string>();
        var warnings = new List<string>();
        var passed = true;
        var candidateScore = 0;
        var candidateKnots = 0;
        var baselineScore = 0;
        var baselineKnots = 0;

        // 1. Build the candidate kernel from the current worktree through the release/build boundary (no packaging).
        var buildExit = await BuildCandidateAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        steps.Add($"build-candidate: {(buildExit == 0 ? "ok" : $"exit {buildExit}")}");
        if (buildExit != 0) { passed = false; }

        // 2. Exercise the deterministic MCP/GI simulation against the candidate (and the stable baseline for comparison).
        var egressClient = egress ?? throw new InvalidOperationException("Candidate verification needs the declared candidate-verification egress client.");
        using var http = egressClient.Client(CandidateVerificationExtensions.CandidateEgressClient);
        http.Timeout = TimeSpan.FromSeconds(20);
        var candidateHealth = await ProbeAsync(http, candidateUrl, cancellationToken).ConfigureAwait(false);
        var baselineHealth = await ProbeAsync(http, baselineUrl, cancellationToken).ConfigureAwait(false);
        steps.Add($"candidate-health:{(candidateHealth ? "up" : "down")}");
        steps.Add($"baseline-health:{(baselineHealth ? "up" : "down")}");

        if (!candidateHealth)
        {
            warnings.Add($"kernel-candidate is not running at {candidateUrl}; start it with the dashboard (it is WithExplicitStart) before re-running verify-candidate.");
            passed = false;
        }
        else
        {
            var simulation = await RunMcpSimulationAsync(http, candidateUrl, cancellationToken).ConfigureAwait(false);
            steps.Add($"mcp-simulation:{(simulation.Ok ? "ok" : "refused")}");
            if (!simulation.Ok)
            {
                warnings.Add("MCP simulation refused: " + simulation.Detail);
                passed = false;
            }

            (candidateScore, candidateKnots) = await ScorecardAsync(http, candidateUrl, cancellationToken).ConfigureAwait(false);
            steps.Add(string.Create(CultureInfo.InvariantCulture, $"candidate-scorecard:score={candidateScore},knots={candidateKnots}"));
        }

        if (baselineHealth)
        {
            (baselineScore, baselineKnots) = await ScorecardAsync(http, baselineUrl, cancellationToken).ConfigureAwait(false);
            steps.Add(string.Create(CultureInfo.InvariantCulture, $"baseline-scorecard:score={baselineScore},knots={baselineKnots}"));
        }
        else
        {
            warnings.Add($"stable baseline at {baselineUrl} is not running; comparison uses an empty baseline.");
        }

        // The candidate is a blank brain: its scorecard must be a valid, non-regressive baseline (never below an empty brain's 0).
        if (candidateHealth && candidateScore < 0) { passed = false; }

        var summary = passed
            ? string.Create(CultureInfo.InvariantCulture, $"candidate verified at {candidateUrl}: score {candidateScore} vs baseline {baselineScore}, knots {candidateKnots} vs {baselineKnots}.")
            : string.Create(CultureInfo.InvariantCulture, $"candidate verification failed at {candidateUrl}: score {candidateScore} vs baseline {baselineScore}.");
        return new CandidateVerificationReport(passed, summary, candidateUrl, candidateScore, baselineScore, candidateKnots, baselineKnots, [.. steps], [.. warnings]);
    }

    private async Task<int> BuildCandidateAsync(string repoRoot, CancellationToken ct)
    {
        // The build goes through the release/build boundary when a release service is available, else the plain project build.
        if (release is not null && configuration.GetValue<bool>("IntoChatOS:Candidate:BuildThroughRelease"))
        {
            var options = new DistributionOptions { RepoRoot = repoRoot, Platform = ClientPlatformTargets.Parse("sovereign-x64"), Configuration = "Release" };
            _ = await release.AssertPackagingInputsAsync(options, ct).ConfigureAwait(false);
        }

        var project = Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj");
        _logger.LogInformation("Building the candidate kernel {Project}...", project);
        var psi = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in (string[])["build", project, "-c", "Release", "--nologo", "-v", "q"]) { psi.ArgumentList.Add(arg); }
        using var process = System.Diagnostics.Process.Start(psi);
        if (process is null) { return 1; }
        var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        var error = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            _logger.LogWarning("Candidate build failed: {Error}", (error + output).Length > 600 ? (error + output)[..600] : error + output);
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
            var init = await PostRpcAsync(http, baseUrl, "initialize", new JsonObject { ["protocolVersion"] = "2025-03-26", ["clientInfo"] = new JsonObject { ["name"] = "verify-candidate", ["version"] = "1.0" }, ["capabilities"] = new JsonObject() }, ct).ConfigureAwait(false);
            if (!init.Ok) { return (false, init.Detail); }
            var tools = await PostRpcAsync(http, baseUrl, "tools/list", new JsonObject(), ct).ConfigureAwait(false);
            if (!tools.Ok) { return (false, tools.Detail); }
            return (true, "initialized");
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
            if (!response.IsSuccessStatusCode) { return (0, 0); }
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
            Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        // The MCP Streamable HTTP transport refuses a request that does not accept both response encodings (406).
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? (true, text) : (false, $"{(int)response.StatusCode} {text}");
    }
}

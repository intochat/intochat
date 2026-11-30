using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

public sealed class EngineerLiveVerifierFacts : IDisposable
{
    private static readonly string Apps = SolutionPaths.Directory("IntoChat.OS.Apps");
    private static readonly string Workspace = SolutionPaths.Directory("IntoChat.OS.Modules.Workspace");
    private static readonly string Aspire = SolutionPaths.Directory("IntoChat.Aspire");
    private static readonly string AppHost = SolutionPaths.Directory("IntoChat.OS.AppHost");
    private static readonly string Ai = SolutionPaths.Directory("IntoChat.OS.Modules.AI");
    private static readonly string Ui = SolutionPaths.Directory("IntoChat.OS.UI");

    private static readonly DigitalBrain.BrainId Owner = new("owner");

    private readonly string _worktree;

    public EngineerLiveVerifierFacts()
    {
        _worktree = Path.Combine(Path.GetTempPath(), "intochat-live-verifier-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_worktree);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_worktree))
            {
                Directory.Delete(_worktree, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public void AChangeToAComponentScreenPlansAReadOfItsApp()
    {
        string[] changed = [$"{Aspire}/Screens/AspireApp.cs"];

        Assert.True(EngineerLiveVerifier.TouchesUiSurface(changed));
        Assert.Contains(EngineerLiveVerifier.DeriveVerificationPlan(changed, Owner).Calls, call => Reads(call, "app.aspire"));
    }

    [Fact]
    public void AChangeToComponentCodeOutsideScreensIsNotAUiChange()
    {
        string[] changed = [$"{Aspire}/Neurons/Telemetry/AspireNeuron.cs"];

        Assert.False(EngineerLiveVerifier.TouchesUiSurface(changed));
        Assert.Empty(EngineerLiveVerifier.DeriveVerificationPlan(changed, Owner).Calls);
    }

    [Theory]
    [InlineData("Settings/SettingsApp.cs", "app.settings", true)]
    [InlineData("IntoChat.OS.Apps/Orleans/OrleansApp.cs", "app.orleans", false)]
    public void AChangeToAShellAppStillPlansAReadOfItsApp(string path, string target, bool underApps)
    {
        var full = underApps ? $"{Apps}/{path}" : path;
        Assert.True(EngineerLiveVerifier.TouchesUiSurface([full]));
        Assert.Contains(EngineerLiveVerifier.DeriveVerificationPlan([full], Owner).Calls, call => Reads(call, target));
    }

    [Theory]
    [InlineData("Neurons/Telemetry/AspireNeuron.cs")]
    [InlineData("Contracts/IAspire.cs")]
    [InlineData("AspireModule.cs")]
    public void AChangeToComponentCodeAddsNoCallBeyondTheAppsListingEveryPlanRuns(string relativePath)
        => Assert.Empty(EngineerLiveVerifier.DeriveVerificationPlan([$"{Aspire}/{relativePath}"], Owner).Calls);

    [Fact]
    public void AChangeToComponentHostingPlansWhatAnAppHostChangePlans()
    {
        var hosting = EngineerLiveVerifier.DeriveVerificationPlan([$"{Aspire}/Hosting/AspireModuleHosting.cs"], Owner).Calls;
        var appHost = EngineerLiveVerifier.DeriveVerificationPlan([$"{AppHost}/Program.cs"], Owner).Calls;

        Assert.Equal(appHost, hosting);
    }

    [Fact]
    public void AChangeToAModuleAddsNoCallBeyondTheAppsListingEveryPlanRuns()
        => Assert.Empty(EngineerLiveVerifier.DeriveVerificationPlan([$"{Ai}/Devices/DevicesModule.cs"], Owner).Calls);

    // A read of app through the app contract, under the owner's brain, answering anything that is not an error.
    private static bool Reads(NeuronExpectation call, string app)
        => call.Contract == VerificationChecks.AppContract
            && call.Key == new DigitalBrain.NeuronId(Owner, app, app).FullKey()
            && call.Method == "Read"
            && call.Arguments == "[]"
            && call.Expected == "*";

    [Fact]
    public void AChangeToTheUiKitIsAUiChange()
        => Assert.True(EngineerLiveVerifier.TouchesUiSurface([$"{Ui}/Kit.cs"]));

    [Fact]
    public async Task VerifyLiveAsync_WithNoConfiguredEndpointOrCandidate_RefusesPlaceboPass()
    {
        using var verifier = new EngineerLiveVerifier();

        var report = await verifier.VerifyLiveAsync(
            _worktree,
            "Ensure placebo verification is disabled",
            [Apps + "/Calculator/CalculatorApp.cs"],
            Ct);

        Assert.False(report.Succeeded);
        Assert.False(report.HostHealthy);
        Assert.False(report.McpProbesPassed);
        Assert.Contains(
            "live verification requires a candidate host or configured live endpoint; placebo verification is disabled",
            report.Summary,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(report.Probes, static p => p.Name == "in-process-worktree-host");
        Assert.DoesNotContain(report.Probes, static p => p.Name == "mcp-contract-probe");
        Assert.Contains(report.Probes, static p => p.Name == "candidate-host-required" && !p.Passed);
    }

    [Fact]
    public async Task VerifyLiveAsync_WhenCandidateReportsStartupExceptionOrErrorSpan_FailsWithErrorDetail()
    {
        // Case 1: Candidate throws a startup exception.
        using (var crashingVerifier = new EngineerLiveVerifier(
            sandboxes: new([new FakeCandidateSandbox((_, _) => throw new InvalidOperationException("Candidate kernel crashed during boot: missing binding"))])))
        {
            var crashReport = await crashingVerifier.VerifyLiveAsync(
                _worktree,
                "Verify startup exception fails live verification",
                [Apps + "/Engineer/EngineerApp.cs"],
                Ct);

            Assert.False(crashReport.Succeeded);
            Assert.False(crashReport.HostHealthy);
            Assert.True(crashReport.ErrorSpanCount >= 1);
            Assert.Contains("Candidate kernel crashed during boot", crashReport.Summary, StringComparison.Ordinal);
            Assert.Contains(crashReport.Probes, static p => p.Name == "candidate-host-startup" && !p.Passed);
        }

        // Case 2: Candidate returns a report containing an error span (even if Succeeded was optimistically set).
        using (var errorSpanVerifier = new EngineerLiveVerifier(
            sandboxes: new([new FakeCandidateSandbox((req, _) =>
            {
                Assert.NotNull(req.Probe);
                return Task.FromResult(new EngineerLiveReport(
                    Succeeded: false,
                    HostHealthy: true,
                    McpProbesPassed: true,
                    PlaywrightPassed: true,
                    Http4xxCount: 0,
                    Http5xxCount: 0,
                    ErrorSpanCount: 1,
                    ErrorLogCount: 0,
                    Probes: [new EngineerLiveProbe("candidate-otel-spans", "otel", false, 500, "Error span 'calculator.divide' (DivideByZeroException)")],
                    TraceSummaries: ["span calculator.divide status=ERROR"],
                    Summary: "Candidate reported 1 error span: calculator.divide (DivideByZeroException)"));
            })])))
        {
            var spanReport = await errorSpanVerifier.VerifyLiveAsync(
                _worktree,
                "Verify error span fails live verification",
                [Apps + "/Calculator/CalculatorApp.cs"],
                Ct);

            Assert.False(spanReport.Succeeded);
            Assert.True(spanReport.ErrorSpanCount >= 1);
            Assert.Contains("DivideByZeroException", spanReport.Summary, StringComparison.Ordinal);
        }

        // Case 3: Candidate passes health/MCP, but a local OTel error span is captured on the same trace.
        using var localSpanVerifier = new EngineerLiveVerifier(
            sandboxes: new([FakeCandidateSandbox.Healthy("Candidate healthy")]));

        localSpanVerifier.ClearCapturedSpans();
        using (var errActivity = EngineerTelemetry.Source.StartActivity("engineer.candidate-probe-error"))
        {
            errActivity?.SetTag("brain.trace_id", "trace-err-span");
            errActivity?.SetStatus(ActivityStatusCode.Error, "Injected error span");
        }

        var report = await localSpanVerifier.VerifyLiveAsync(new LiveVerificationRequest(_worktree, "Verify local OTel error span fails verification", [Workspace + "/Flows/EngineerFlow.cs"], TraceId: "trace-err-span"), Ct);

        Assert.False(report.Succeeded);
        Assert.True(report.ErrorSpanCount >= 1);
        Assert.Contains(report.Probes, static p => p.Name == "otel-activity-spans" && !p.Passed);
    }

    // The sandbox boots and hands the candidate to the verifier's probe: GET /health, the plan the changed files derive
    // (here app.calculator's Read) over the candidate's MCP server, and the candidate's own error spans.
    [Fact]
    public async Task VerifyLiveAsync_WhenCandidatePassesHealthMcpAndZeroErrorSpans_Succeeds()
    {
        var requested = new List<string>();
        using var http = new HttpClient(new RecordingHandler(requested));
        var mcpCalls = new List<string>();
        var mcp = new IntoChat.OS.Tests.Support.Fakes.FakeCandidateMcp { Answer = (tool, args) => { mcpCalls.Add($"{tool} {args}"); return null; } };
        var spanQueries = new List<string>();
        var target = new LiveTarget("candidate-abc1234", "abc1234", "http://127.0.0.1:6200", "http://127.0.0.1:6200",
            (span, _) => { spanQueries.Add(span); return Task.FromResult(0); });
        using var provider = new ServiceCollection()
            .AddSingleton<IWorkspaceSandbox>(new FakeCandidateSandbox((req, ct) => req.Probe(target, ct)))
            .AddSingleton<WorkspaceSandboxRouter>()
            .AddSingleton(http)
            .AddSingleton<IntoChat.OS.Host.Brains.IIntoChatOSBrains>(mcp)
            .BuildServiceProvider();
        using var verifier = new EngineerLiveVerifier(services: provider);

        verifier.ClearCapturedSpans();
        var report = await verifier.VerifyLiveAsync(new LiveVerificationRequest(_worktree, "Verify healthy candidate succeeds", [Apps + "/Calculator/CalculatorApp.cs"], TraceId: "trace-ok-cand"), Ct);

        Assert.Contains("http://127.0.0.1:6200/health", requested);
        Assert.Contains(mcp.Connected, static url => url == "http://127.0.0.1:6200/brains/owner/mcp");
        Assert.Contains(mcpCalls, static c => c.StartsWith("neurons_call", StringComparison.Ordinal) && c.Contains("app.calculator", StringComparison.Ordinal) && c.Contains("Read", StringComparison.Ordinal));
        Assert.Contains("error", spanQueries);
        Assert.Contains(report.Probes, static p => p.Name == "candidate-otel-spans" && p.Passed);

        Assert.True(report.Succeeded, report.Summary);
        Assert.True(report.HostHealthy);
        Assert.True(report.McpProbesPassed);
        Assert.Equal(0, report.ErrorSpanCount);
        Assert.Equal(0, report.Http4xxCount);
        Assert.Equal(0, report.Http5xxCount);
    }

    private sealed class RecordingHandler(List<string> requested) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requested.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"Healthy\"}") });
        }
    }

    [Fact]
    public async Task VerifyLiveAsync_CapturesErrorSpansFromComponentActivitySources()
    {
        using var verifier = new EngineerLiveVerifier(
            sandboxes: new([FakeCandidateSandbox.Healthy("Candidate healthy")]));

        verifier.ClearCapturedSpans();
        using var componentSource = new ActivitySource("IntoChat.SampleComponent");
        using (var errActivity = componentSource.StartActivity("component.probe-error"))
        {
            errActivity?.SetTag("brain.trace_id", "trace-component-err");
            errActivity?.SetStatus(ActivityStatusCode.Error, "Injected component error span");
        }

        var report = await verifier.VerifyLiveAsync(new LiveVerificationRequest(_worktree, "Verify component ActivitySource error span is captured", [$"{Aspire}/Neurons/Telemetry/AspireNeuron.cs"], TraceId: "trace-component-err"), Ct);

        Assert.False(report.Succeeded);
        Assert.True(report.ErrorSpanCount >= 1);
        Assert.Contains(report.Probes, static p => p.Name == "otel-activity-spans" && !p.Passed);
    }
}

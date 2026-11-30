using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Flows;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using DigitalBrain.Units;
using IntoChat.Aspire;
using IntoChat.Aspire.Candidates;
using IntoChat.OS.Tests.Unit.Components.Aspire;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Desktop;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Tools;
using IntoChat.OS.Tests.Support.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

public sealed class Wave2Plane1Plane2ConsolidationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string SafeNotificationsScript = """
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using IntoChat.Sdk;

        public static class OrchestrationScript
        {
            public static async Task<OrchestrationResult> RunAsync(ISandboxBrain os, string inputJson, CancellationToken ct)
            {
                await os.Notifications.NotifyAsync("Digest", "Daily summary ready", NotificationPriority.Normal, ct);
                return new OrchestrationResult(
                    Status: "succeeded",
                    Summary: "Sent daily digest",
                    Artifacts: [new OrchestrationArtifact("digest.txt", "text", "ok")],
                    Metrics: new Dictionary<string, double> { ["sent"] = 1 });
            }
        }
        """;

    private const string ForbiddenProcessScript = """
        using System.Diagnostics;
        using System.Threading;
        using System.Threading.Tasks;
        using IntoChat.Sdk;

        public static class OrchestrationScript
        {
            public static Task<OrchestrationResult> RunAsync(ISandboxBrain os, string inputJson, CancellationToken ct)
            {
                Process.Start("calc");
                return Task.FromResult(new OrchestrationResult("succeeded", "should never run"));
            }
        }
        """;

    [Fact]
    public void InoRoutesToICodeOrchestrationAndCodeBlockRunAndEngineerAppAreDeleted()
    {
        var def = InoAgentDefinition.For(new UserSettingsState { DisplayName = "Owner" });

        Assert.Contains(typeof(ICodeOrchestration).FullName!, def.Contracts);
        Assert.DoesNotContain(def.Contracts, static c => c.Contains("ICodeBlockRun", StringComparison.Ordinal));
        Assert.Contains("code_orchestration_run_async", def.Instructions, StringComparison.Ordinal);
        Assert.Contains("code_orchestration_crystallize_async", def.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("codeblock_run_start", def.Instructions, StringComparison.Ordinal);

        var schemas = ToolSchemas.Of(typeof(ICodeOrchestration));
        Assert.Contains(schemas, static s => s.Name == "code_orchestration_run_async");
        Assert.Contains(schemas, static s => s.Name == "code_orchestration_crystallize_async");

        // CodeBlockRunNeuron and EngineerApp are completely removed from shipped assemblies.
        Assert.Null(typeof(AppsModule).Assembly.GetType("IntoChat.OS.Modules.Apps.CodeBlocks.CodeBlockRunNeuron"));
        Assert.Null(typeof(ICodeOrchestration).Assembly.GetType("IntoChat.OS.Modules.Apps.CodeBlocks.ICodeBlockRun"));
        Assert.Null(typeof(CreatorApp).Assembly.GetType("IntoChat.OS.Apps.Engineer.EngineerApp"));
        Assert.Null(typeof(CreatorApp).Assembly.GetType("IntoChat.OS.Apps.Engineer.EngineerWorkspaceState"));
        Assert.DoesNotContain(ComponentManifests.All, static m => m.Id.Value == "app.engineer");

        // CreatorApp is demoted from default Dock / primary user navigation to opt-in Developer / DevUI.
        var creatorManifest = Assert.Single(ComponentManifests.All, static m => m.Id.Value == "app.creator");
        Assert.NotNull(creatorManifest.Face);
        Assert.Null(creatorManifest.Face!.Dock);
        Assert.Equal("Developer", creatorManifest.Face.Category);
        Assert.DoesNotContain("creator", new DesktopAppState().PinnedApps ?? []);
    }

    [Fact]
    public async Task CodeOrchestrationSynapseFailsClosedWhenAstSanitizerIsUnavailableOrFlagsForbiddenSymbols()
    {
        var brain = new BrainId("owner");
        var sandbox = new RecordingSandboxBridge();

        // 1. Missing/unavailable AST sanitizer must fail closed immediately without touching sandbox.
        var unavailableServices = new ServiceCollection()
            .AddSingleton(new AppPackageCompiler())
            .AddSingleton<ICodeOrchestrationAstSanitizer>(UnavailableCodeOrchestrationAstSanitizer.Instance)
            .AddSingleton<ISandboxRuntimeBridge>(sandbox)
            .AddSingleton<IWorkspaceSandbox>(sandbox)
            .AddSingleton<WorkspaceSandboxRouter>()
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o => o.Services = unavailableServices).Register<CodeOrchestrationSynapse>())
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            var neuron = os.Get<ICodeOrchestration>(new NeuronId(brain, CodeOrchestrationSynapse.Alias, "code-orchestration/no-sanitizer"));
            _ = await neuron.RunAsync("No sanitizer", "Run script", preauthoredScript: SafeNotificationsScript, ct: Ct);
            await os.Idle();
            var view = await neuron.ReadAsync(Ct);

            Assert.NotNull(view);
            Assert.Equal(FlowStatus.Failed, view!.Status);
            Assert.NotNull(view.Error);
            Assert.Contains("AST000", view.Error, StringComparison.Ordinal);
            Assert.Equal(0, sandbox.ExecuteCalls);
        }

        // 2. Real AST sanitizer rejects forbidden Process.Start symbol fail-closed.
        var strictServices = new ServiceCollection()
            .AddSingleton(new AppPackageCompiler())
            .AddSingleton<ICodeOrchestrationAstSanitizer>(new CodeOrchestrationAstSanitizer())
            .AddSingleton<ISandboxRuntimeBridge>(sandbox)
            .AddSingleton<IWorkspaceSandbox>(sandbox)
            .AddSingleton<WorkspaceSandboxRouter>()
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o => o.Services = strictServices).Register<CodeOrchestrationSynapse>())
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", brain)))
        {
            var neuron = os.Get<ICodeOrchestration>(new NeuronId(brain, CodeOrchestrationSynapse.Alias, "code-orchestration/forbidden-ast"));
            _ = await neuron.RunAsync("Forbidden process", "Launch process", preauthoredScript: ForbiddenProcessScript, ct: Ct);
            await os.Idle();
            var view = await neuron.ReadAsync(Ct);

            Assert.NotNull(view);
            Assert.Equal(FlowStatus.Failed, view!.Status);
            Assert.NotNull(view.Error);
            Assert.Equal(0, sandbox.ExecuteCalls);
        }
    }

    [Fact]
    public async Task CrystallizeAsyncDeploysViaUnitDeployerWithLeastPrivilegeScopedContractsInsideSandbox()
    {
        var brain = new BrainId("owner");
        var sandbox = new RecordingSandboxBridge();
        var unitDeployer = new RecordingSynapseHost();

        var services = new ServiceCollection()
            .AddSingleton(new AppPackageCompiler())
            .AddSingleton<ICodeOrchestrationAstSanitizer>(new CodeOrchestrationAstSanitizer())
            .AddSingleton<ISandboxRuntimeBridge>(sandbox)
            .AddSingleton<IWorkspaceSandbox>(sandbox)
            .AddSingleton<WorkspaceSandboxRouter>()
            .AddSingleton<ISynapseHost>(unitDeployer)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = services).Register<CodeOrchestrationSynapse>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));

        var neuron = os.Get<ICodeOrchestration>(new NeuronId(brain, CodeOrchestrationSynapse.Alias, "code-orchestration/crystallize-ok"));
        _ = await neuron.RunAsync(
            title: "Daily Digest",
            goal: "Send daily digest notification",
            inputJson: "{}",
            allowedContracts: ["notifications"],
            preauthoredScript: SafeNotificationsScript,
            ct: Ct);
        await os.Idle();
        var run = await neuron.ReadAsync(Ct);

        Assert.NotNull(run);
        Assert.Equal(FlowStatus.Completed, run!.Status);
        Assert.Equal(1, sandbox.ExecuteCalls);

        var pin = await neuron.CrystallizeAsync("daily.digest", "Daily Digest App", Ct);

        Assert.True(pin.Succeeded, pin.Error);
        Assert.Equal("pinned-daily-digest", pin.AppKey);
        Assert.Equal("daily.digest", pin.Alias);
        Assert.Equal("Daily Digest App", pin.Title);
        Assert.Equal("apps/daily.digest/view", pin.LiveViewPath);
        Assert.Equal("owner/daily.digest/default", pin.EventTarget);
        Assert.Equal("IntoChat.OS.Sandbox", pin.ExecutionTarget);
        Assert.Equal(["notifications"], pin.ScopedContracts);
        Assert.DoesNotContain(pin.ScopedContracts, static c => c.Contains('*', StringComparison.Ordinal));

        // Verify IntoChat.OS.Sandbox DeployScopedPackageAsync received least-privilege ScopedContracts (never */*).
        Assert.Equal(1, sandbox.ScopedDeployCalls);
        Assert.Equal(["notifications"], sandbox.LastDeployedContracts);
        Assert.Equal("pinned-daily-digest", sandbox.LastDeployedAppKey);

        // Verify UnitDeployer (ISynapseHost) received the crystallized unit registration.
        Assert.Equal(1, unitDeployer.DeployCalls);
        Assert.Equal("daily.digest", unitDeployer.LastSourceKey);
    }

    [Fact]
    public async Task EngineerLiveVerifierWiresToTheCandidateRuntimeFailsClosedAndScrubsHostCustodySecrets()
    {
        const string sampleFile = "Flows/EngineerFlow.cs";

        // 1. A candidate sandbox with no Workdir boots nothing: it answers no verify, and the live verifier fails closed
        //    (never placebo green).
        var unconfiguredSandbox = new ScriptedCandidateSandbox(workspace: null);
        Assert.Null(unconfiguredSandbox.CandidateHost);
        Assert.Null(await ((IWorkspaceSandbox)unconfiguredSandbox).Verify(
            new CandidateLiveVerificationRequest(Path.GetTempPath(), "Check fail-closed", [sampleFile], static (_, _) => throw new InvalidOperationException("never probed")),
            Ct));
        using (var unconfiguredVerifier = Verifier(unconfiguredSandbox, http: null, brains: null))
        {
            Assert.False(unconfiguredVerifier.Configured);
            var unconfiguredReport = await unconfiguredVerifier.VerifyLiveAsync(Path.GetTempPath(), "Check fail-closed", [sampleFile], Ct);
            Assert.False(unconfiguredReport.Succeeded);
            Assert.False(unconfiguredReport.HostHealthy);
            Assert.Contains(unconfiguredReport.Probes, static p => p.Name == "candidate-host-required" && !p.Passed);
            Assert.Empty(unconfiguredSandbox.Calls);
        }

        // 2. A wired candidate sandbox configures EngineerLiveVerifier, boots directly from CommitSha (no double-Prepare),
        //    gates it, probes /health and runs the plan's checks against /brains/{brainId}/mcp (neurons_context + neurons_list).
        var git = new FakeCandidateGit();
        var fakeHost = new ScriptedCandidateSandbox(Workspace(git));
        var okHttp = new HttpClient(new StubHttpHandler(HttpStatusCode.OK, "{\"status\":\"Healthy\"}"));
        var mcp = new FakeCandidateMcp();
        Assert.Equal(nameof(ScriptedCandidateSandbox), fakeHost.CandidateHost);
        using (var liveVerifier = Verifier(fakeHost, okHttp, mcp))
        {
            Assert.True(liveVerifier.Configured);
            var passReport = await liveVerifier.VerifyLiveAsync(
                new LiveVerificationRequest(Path.GetTempPath(), "Verify candidate host path", [sampleFile], CommitSha: "0123456789abcdef", BrainId: "owner"),
                Ct);

            Assert.True(passReport.Succeeded, passReport.Summary);
            Assert.True(passReport.HostHealthy);
            Assert.True(passReport.McpProbesPassed);
            Assert.Equal(["publish:0123456789ab", "run:0123456789ab", "healthy:0123456789ab", "remove:0123456789ab"], fakeHost.Calls);
            Assert.Contains("gate 0123456789ab", git.Calls);
            Assert.Contains(passReport.Probes, static p => p.Name == "candidate-host-health" && p.Passed);
            Assert.Contains(passReport.Probes, static p => p.Name == "candidate-http-health" && p.Passed && p.Detail.Contains("/health", StringComparison.Ordinal));
            Assert.Contains(mcp.Connected, static url => url == "http://127.0.0.1:51999/brains/owner/mcp");
            Assert.Contains("neurons_context", mcp.Calls);
            Assert.Contains("neurons_list", mcp.Calls);
        }

        // 2b. An MCP tool error fails closed even when /health returns 200.
        var errorMcpHost = new ScriptedCandidateSandbox(Workspace());
        var errorMcp = new FakeCandidateMcp { Answer = static (tool, _) => tool == "neurons_list" ? new ToolResult(true, "tool failed", []) : null };
        using (var errorVerifier = Verifier(errorMcpHost, okHttp, errorMcp))
        {
            var errorMcpReport = await errorVerifier.VerifyLiveAsync(
                new LiveVerificationRequest(Path.GetTempPath(), "MCP error fails closed", [sampleFile], CommitSha: "3334567890ab", BrainId: "owner"),
                Ct);
            Assert.False(errorMcpReport.Succeeded);
            Assert.False(errorMcpReport.McpProbesPassed);
            Assert.Contains("remove:3334567890ab", errorMcpHost.Calls);
        }

        // 3. Failing candidate host fails closed and still cleans up the candidate.
        var failingHost = new ScriptedCandidateSandbox(Workspace(), healthy: false);
        using (var failingVerifier = Verifier(failingHost, okHttp, new FakeCandidateMcp()))
        {
            var failReport = await failingVerifier.VerifyLiveAsync(
                new LiveVerificationRequest(Path.GetTempPath(), "Verify failing candidate fails closed", [sampleFile], CommitSha: "abcdef012345"),
                Ct);

            Assert.False(failReport.Succeeded);
            Assert.False(failReport.HostHealthy);
            Assert.Contains(failReport.Probes, static p => p.Name == "candidate-host-startup" && !p.Passed && p.Detail.Contains("'healthy'", StringComparison.Ordinal));
            Assert.Contains("remove:abcdef012345", failingHost.Calls);
        }

        // 3b. No HttpClient and no brain client fails closed, and the candidate is still removed.
        var noHttpHost = new ScriptedCandidateSandbox(Workspace());
        using (var noHttpVerifier = Verifier(noHttpHost, http: null, brains: null))
        {
            var noHttpReport = await noHttpVerifier.VerifyLiveAsync(
                new LiveVerificationRequest(Path.GetTempPath(), "No http client", [sampleFile], CommitSha: "1234567890ab"),
                Ct);
            Assert.False(noHttpReport.Succeeded);
            Assert.False(noHttpReport.HostHealthy);
            Assert.False(noHttpReport.McpProbesPassed);
            Assert.False(noHttpReport.PlaywrightPassed);
            Assert.Contains("remove:1234567890ab", noHttpHost.Calls);
        }

        // 4. CandidateProcesses scrubs host custody keys and presence tokens before spawning candidate process.
        ProcessStartInfo? capturedStartInfo = null;
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-proc-scrub-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);
        try
        {
            var procHost = new CandidateProcesses(
                processes: new NoOpProcessRunner(),
                workdir: _ => Task.FromResult(tempRoot),
                secrets: _ => Task.FromResult(new CandidateSecrets(new Dictionary<string, string>
                {
                    [IntoChatOSNames.MasterKeyEnvironmentVariable] = "LEAKED-HOST-MASTER-KEY",
                    ["INTOCHAT_PRESENCE_TOKEN"] = "LEAKED-PRESENCE-TOKEN",
                    [PresenceProof.TokenHashEnvironmentVariable] = "LEAKED-PRESENCE-HASH",
                    ["OPENAI_API_KEY"] = "sk-candidate-model-key",
                })),
                launcher: startInfo =>
                {
                    capturedStartInfo = startInfo;
                    return new CandidateProcessHandle(
                        pid: 4242,
                        hasExited: () => true,
                        exitCode: () => 0,
                        stdout: () => "",
                        stderr: () => "",
                        kill: _ => { },
                        waitForExit: _ => Task.CompletedTask);
                },
                http: okHttp);

            var running = await procHost.Run("abcdef1", 51999, Ct);
            Assert.NotNull(capturedStartInfo);
            Assert.NotEqual("LEAKED-HOST-MASTER-KEY", capturedStartInfo!.Environment[IntoChatOSNames.MasterKeyEnvironmentVariable]);
            Assert.False(capturedStartInfo.Environment.ContainsKey("INTOCHAT_PRESENCE_TOKEN"));
            Assert.False(capturedStartInfo.Environment.ContainsKey(PresenceProof.TokenHashEnvironmentVariable));
            Assert.Equal("sk-candidate-model-key", capturedStartInfo.Environment["OPENAI_API_KEY"]);
            await procHost.Remove("abcdef1", Ct);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EngineerLiveVerifierRunsPlaywrightAgainstLiveUiBeforeTeardownAndCleansUpOnFailure()
    {
        const string uiFile = "ui/lib/src/nodes/app_shell.dart";
        const string expectedUiUrl = "http://127.0.0.1:51999/";
        using var okHttp = new HttpClient(new StubHttpHandler(HttpStatusCode.OK, "{\"status\":\"Healthy\"}"));

        // 1. Passing UI change: Playwright navigates to the live candidate's UI BEFORE the candidate is removed.
        var passTimeline = new List<string>();
        var passHost = new ScriptedCandidateSandbox(Workspace(), timeline: passTimeline);
        var passSession = new RecordingBrowserPageSession(passTimeline, throwOnNavigate: null);
        using (var verifier = Verifier(passHost, okHttp, new FakeCandidateMcp(), passSession))
        {
            var report = await verifier.VerifyLiveAsync(
                new LiveVerificationRequest(Path.GetTempPath(), "Verify UI Playwright runs before candidate teardown", [uiFile], CommitSha: "aa1122334455", BrainId: "owner"),
                Ct);

            Assert.True(report.Succeeded, report.Summary);
            Assert.True(report.PlaywrightPassed);
            Assert.Equal([expectedUiUrl], passSession.NavigatedUrls);
            Assert.Contains(report.Probes, static p => p.Name == "playwright-page-session" && p.Passed);
            Assert.Contains(report.Probes, static p => p.Name == "candidate-ui-root" && p.Passed);
            Assert.Equal(
                ["publish:aa1122334455", "run:aa1122334455", "healthy:aa1122334455", $"playwright.navigate:{expectedUiUrl}", "remove:aa1122334455"],
                passTimeline);
        }

        // 2. Failing Playwright NavigateAsync: Playwright still ran before Remove, report fails, and Remove runs in finally.
        var failTimeline = new List<string>();
        var failHost = new ScriptedCandidateSandbox(Workspace(), timeline: failTimeline);
        var failSession = new RecordingBrowserPageSession(failTimeline, throwOnNavigate: new InvalidOperationException("Browser crashed during navigation"));
        using (var verifier = Verifier(failHost, okHttp, new FakeCandidateMcp(), failSession))
        {
            var report = await verifier.VerifyLiveAsync(
                new LiveVerificationRequest(Path.GetTempPath(), "Verify candidate teardown runs when Playwright throws", [uiFile], CommitSha: "bb1122334455", BrainId: "owner"),
                Ct);

            Assert.False(report.Succeeded);
            Assert.False(report.PlaywrightPassed);
            Assert.Equal([expectedUiUrl], failSession.NavigatedUrls);
            Assert.Contains(report.Probes, static p => p.Name == "playwright-page-session" && !p.Passed);
            Assert.Equal(
                ["publish:bb1122334455", "run:bb1122334455", "healthy:bb1122334455", $"playwright.navigate:{expectedUiUrl}", "remove:bb1122334455"],
                failTimeline);
        }

        // 3. A probe that throws inside the sandbox's Verify still tears the candidate down and fails closed.
        var hookTimeline = new List<string>();
        var hookHost = new ScriptedCandidateSandbox(Workspace(), timeline: hookTimeline);
        var hookReport = await ((IWorkspaceSandbox)hookHost).Verify(
            new CandidateLiveVerificationRequest(
                Path.GetTempPath(),
                "Verify a throwing probe cleans up",
                [uiFile],
                (target, _) =>
                {
                    hookTimeline.Add($"probe:{target.UiUrl}/");
                    throw new InvalidOperationException("Playwright hook exploded");
                },
                CommitSha: "cc1122334455",
                BrainId: "owner"),
            Ct);

        Assert.NotNull(hookReport);
        Assert.False(hookReport.Succeeded);
        Assert.False(hookReport.PlaywrightPassed);
        Assert.Contains(hookReport.Probes, static p => p.Name == "candidate-host-startup" && !p.Passed && p.Detail.Contains("Playwright hook exploded", StringComparison.Ordinal));
        Assert.Equal(
            ["publish:cc1122334455", "run:cc1122334455", "healthy:cc1122334455", $"probe:{expectedUiUrl}", "remove:cc1122334455"],
            hookTimeline);
    }

    private static EngineerLiveVerifier Verifier(IWorkspaceSandbox sandbox, HttpClient? http, IntoChat.OS.Host.Brains.IIntoChatOSBrains? brains, IBrowserPageSession? session = null)
    {
        var services = new ServiceCollection().AddSingleton(sandbox).AddSingleton<WorkspaceSandboxRouter>();
        if (http is not null) { services.AddSingleton(http); }
        if (brains is not null) { services.AddSingleton(brains); }
        if (session is not null) { services.AddSingleton(session); }
        return new EngineerLiveVerifier(services: services.BuildServiceProvider());
    }

    private sealed class RecordingSandboxBridge : ISandboxRuntimeBridge
    {
        public int ExecuteCalls { get; private set; }
        public int ScopedDeployCalls { get; private set; }
        public string[] LastDeployedContracts { get; private set; } = [];
        public string? LastDeployedAppKey { get; private set; }

        public Task<SandboxDeploymentResult> DeployPackageAsync(string brainId, AppPackage package, byte[] assemblyBytes, string? stateJson, string? settingsJson, CancellationToken cancellationToken = default)
            => Task.FromResult(new SandboxDeploymentResult(true, null, [], [], [CodeOrchestrationScriptWrapper.Command], null));

        public Task<SandboxDeploymentResult> DeployScopedPackageAsync(BrainId brainId, AppPackage package, byte[] assemblyBytes, string? stateJson, string? settingsJson, IReadOnlyList<string> allowedContracts, CancellationToken cancellationToken = default)
        {
            ScopedDeployCalls++;
            LastDeployedAppKey = package.Key;
            LastDeployedContracts = [.. allowedContracts];
            return Task.FromResult(new SandboxDeploymentResult(true, null, [], [], [CodeOrchestrationScriptWrapper.Command], null));
        }


        public Task<SandboxDispatchResult?> Run(SandboxScript script, CancellationToken ct)
        {
            ExecuteCalls++;
            return Task.FromResult<SandboxDispatchResult?>(new SandboxDispatchResult(
                Handled: true,
                ResultJson: JsonSerializer.Serialize(new
                {
                    status = "succeeded",
                    summary = "Sent daily digest",
                    artifacts = new[] { new { name = "digest.txt", kind = "text", content = "ok" } },
                    metrics = new Dictionary<string, double> { ["sent"] = 1 },
                }),
                UpdatedStateJson: null,
                UpdatedView: null,
                Error: null,
                ExecutionTarget: "local-unit-host"));
        }

        public Task<SandboxDispatchResult> DispatchSignalAsync(string brainId, string appKey, string signalName, string payloadJson, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SandboxDispatchResult> DispatchScheduleAsync(string brainId, string appKey, string cron, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SandboxDispatchResult> DispatchCommandAsync(string brainId, string appKey, string command, string? payloadJson = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DigitalBrain.UI.View?> RenderAsync(string brainId, string appKey, CancellationToken cancellationToken = default) => Task.FromResult<DigitalBrain.UI.View?>(null);
        public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RecordingSynapseHost : ISynapseHost
    {
        public int DeployCalls { get; private set; }
        public string? LastSourceKey { get; private set; }

        public Task<DeployOutcome> Deploy(BrainId brain, SynapseSource source, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindingsPerAlias, CancellationToken ct)
        {
            DeployCalls++;
            LastSourceKey = source.SourceKey;
            return Task.FromResult(new DeployOutcome(DeployStatus.Deployed, "sha256:unit-hash", [], new Dictionary<string, InstallOutcome>(), null));
        }

        public Task<DeployOutcome> Retire(BrainId brain, string sourceKey, CancellationToken ct)
            => Task.FromResult(new DeployOutcome(DeployStatus.Retired, null, [], new Dictionary<string, InstallOutcome>(), null));

        public Task<IReadOnlyList<DeployedSource>> List(BrainId brain, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<DeployedSource>>([]);
    }

    private static CandidateWorkspace Workspace(FakeCandidateGit? git = null)
        => new(git ?? new FakeCandidateGit(), _ => Task.FromResult(Path.Combine(Path.GetTempPath(), "intochat-wave2", ".intochat-os")));

    private sealed class StubHttpHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class RecordingBrowserPageSession(List<string> timeline, Exception? throwOnNavigate) : IBrowserPageSession
    {
        public List<string> NavigatedUrls { get; } = [];
        public bool Connected => true;
        public string? Url => NavigatedUrls.LastOrDefault();
        public string? Title => "IntoChat Candidate";

        public Task<BrowserObservation> NavigateAsync(string url, CancellationToken ct)
        {
            NavigatedUrls.Add(url);
            timeline.Add($"playwright.navigate:{url}");
            if (throwOnNavigate is not null) { throw throwOnNavigate; }
            return Task.FromResult(new BrowserObservation(url, "IntoChat Candidate", "Candidate UI ready", []));
        }

        public Task<BrowserObservation> SnapshotAsync(CancellationToken ct)
        {
            timeline.Add("playwright.snapshot");
            return Task.FromResult(new BrowserObservation(Url ?? string.Empty, "IntoChat Candidate", "Candidate UI ready", []));
        }

        public Task<BrowserObservation> ClickAsync(string selector, CancellationToken ct) => SnapshotAsync(ct);
        public Task<BrowserObservation> FillAsync(string selector, string value, CancellationToken ct) => SnapshotAsync(ct);
        public Task<string> EvaluateAsync(string expression, CancellationToken ct) => Task.FromResult("{}");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NoOpProcessRunner : IProcessRunner
    {
        public Task<HostProcessResult> RunAsync(string file, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
            => Task.FromResult(new HostProcessResult(0, "", ""));

        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }
}

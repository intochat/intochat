using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Testing;
using IntoChat.Aspire;
using IntoChat.Aspire.Candidates;
using IntoChat.OS.Tests.Unit.Components.Aspire;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.AI;
using IntoChat.OS.Tests.Support.Fakes.Devices;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Modules.Devices.Tests.Unit.Link;

public sealed class ConnectedEngineeringPlane2Facts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AllowConnectedEngineeringDefaultsFailClosedAndIsStrictlySeparateFromAllowClientCodeSandbox()
    {
        // 1. Policy defaults to false on every platform (fail-closed).
        foreach (var platform in Enum.GetValues<ClientDevicePlatform>())
        {
            Assert.False(ClientComputeConsentPolicy.DefaultAllowConnectedEngineering(platform));
        }

        Assert.False(ClientComputeConsentPolicy.DefaultAllowConnectedEngineering("Microsoft Windows 11"));
        Assert.False(ClientComputeConsentPolicy.DefaultAllowConnectedEngineering("macOS 15"));
        Assert.False(ClientComputeConsentPolicy.DefaultAllowConnectedEngineering("Ubuntu Linux"));
        Assert.False(ClientComputeConsentPolicy.DefaultAllowConnectedEngineering("Android 15"));

        // 2. Wire record defaults AllowConnectedEngineering to false even when AllowClientCodeSandbox == true.
        var adv = new ComputeCapabilityAdvertisement(
            MachineId: "pc-1",
            DeviceName: "Vlad PC",
            ConsentMode: ComputeConsentMode.AutoAll,
            SandboxReady: true,
            SandboxRuntime: "unit-host",
            OsDescription: "Windows",
            MaxConcurrency: 2,
            HeartbeatAt: DateTimeOffset.UtcNow,
            AllowClientCodeSandbox: true,
            AdvertisedCapabilities: [ClientComputeConsentPolicy.CodeSandboxCapability]);

        Assert.False(adv.AllowConnectedEngineering);
        Assert.False(ClientComputeConsentPolicy.IsEligibleForConnectedEngineering(adv.AllowConnectedEngineering, adv.AdvertisedCapabilities));

        // 3. ConnectedComputeNode with AllowClientCodeSandbox == true + AutoAll is eligible for Plane 1, NOT Plane 2.
        var node = new ConnectedComputeNode(
            BrainId: OwnerBrain.Value,
            MachineId: "pc-1",
            DeviceName: "Vlad PC",
            ConsentMode: ComputeConsentMode.AutoAll,
            SandboxReady: true,
            SandboxRuntime: "unit-host",
            Status: ComputeNodeStatus.Online,
            LastHeartbeatAt: DateTimeOffset.UtcNow,
            AllowClientCodeSandbox: true,
            AdvertisedCapabilities: [ClientComputeConsentPolicy.CodeSandboxCapability]);

        Assert.True(node.IsEligibleForSovereignCompute);
        Assert.False(node.AllowConnectedEngineering);
        Assert.False(node.AdvertisesConnectedEngineering);
        Assert.False(node.IsEligibleForConnectedEngineering);

        // 4. Even if capability string is injected, AllowConnectedEngineering == false stays fail-closed.
        var spoofedCap = node with { AdvertisedCapabilities = [ClientComputeConsentPolicy.ConnectedEngineeringCapability] };
        Assert.False(spoofedCap.IsEligibleForConnectedEngineering);

        // 5. Explicitly setting AllowConnectedEngineering == true + capability authorizes Plane 2 even when Plane 1 is OFF.
        var plane2Only = node with
        {
            AllowClientCodeSandbox = false,
            SandboxReady = false,
            ConsentMode = ComputeConsentMode.ExplicitToggle,
            AllowConnectedEngineering = true,
            AdvertisedCapabilities = [ClientComputeConsentPolicy.ConnectedEngineeringCapability],
        };
        Assert.False(plane2Only.IsEligibleForSovereignCompute);
        Assert.True(plane2Only.IsEligibleForConnectedEngineering);

        // 6. Consent store keeps Plane 1 and Plane 2 completely independent.
        var store = new ClientCodeSandboxConsentStore(initialAllow: true);
        Assert.True(store.AllowClientCodeSandbox);
        Assert.False(store.AllowConnectedEngineering);

        store.Set(false);
        Assert.False(store.AllowClientCodeSandbox);
        Assert.False(store.AllowConnectedEngineering);

        store.SetAllowConnectedEngineering(true);
        Assert.False(store.AllowClientCodeSandbox);
        Assert.True(store.AllowConnectedEngineering);

        store.Set(true);
        store.SetAllowConnectedEngineering(false);
        Assert.True(store.AllowClientCodeSandbox);
        Assert.False(store.AllowConnectedEngineering);

        // 7. ComputeCapabilityOptions defaults AllowConnectedEngineering to false.
        Assert.False(new ComputeCapabilityOptions().AllowConnectedEngineering);
    }

    [Fact]
    public async Task DeviceWorkerRefusesPlane2EngineeringWhenConsentDisabledEvenIfCodeSandboxIsEnabled()
    {
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true, initialAllowConnectedEngineering: false);
        var executor = new RecordingEngineeringExecutor();

        await using var harness = await OpenWorkerAsync(consent, executor);
        harness.Server.EnqueueEngineering(NewEngineeringRequest("eng-refused", "run-refused"));

        await harness.Worker.Tick(Ct);

        // Executor was never invoked.
        Assert.Equal(0, executor.StreamingCalls);
        Assert.Equal(0, executor.UnaryCalls);

        // Advertised capability heartbeat reports AllowConnectedEngineering == false and omits IEngineerRuns.
        Assert.NotNull(harness.Server.LastCapability);
        Assert.True(harness.Server.LastCapability!.AllowClientCodeSandbox);
        Assert.False(harness.Server.LastCapability.AllowConnectedEngineering);
        Assert.DoesNotContain(ClientComputeConsentPolicy.ConnectedEngineeringCapability, harness.Server.LastCapability.AdvertisedCapabilities ?? []);

        // Refusal response was reported back to cloud.
        Assert.Null(harness.Server.Tunnel.Result("eng-refused"));
        var result = harness.Server.EngineeringResult("eng-refused");
        Assert.NotNull(result);
        Assert.False(result!.Ok);
        Assert.StartsWith("consent-disabled", result.Error, StringComparison.Ordinal);
        Assert.Equal(harness.MachineId, result.ExecutedByMachineId);
    }

    [Fact]
    public async Task DeviceWorkerStreamsNdjsonProgressAndReturnsShaLockedChangeSetAndReceiptWhenConsented()
    {
        var consent = new ClientCodeSandboxConsentStore(initialAllow: false, initialAllowConnectedEngineering: true);
        const string expectedSha = "0123456789abcdef0123456789abcdef01234567";
        var workTree = new FakeWorkTree(expectedSha);
        var harnessImpl = new FakeEngineeringHarness();
        var fakeCandidateHost = new ScriptedCandidateSandbox(Workspace(), port: 52100);
        using var okHttp = new HttpClient(new StubLiveHttpHandler());
        using var liveVerifier = LiveVerifier(fakeCandidateHost, okHttp);

        // The local run's @engineer seat drives the same workbench rules as any run: the external harness edits its ratified slice,
        // an approval before the build is refused, then commit, build, live, self-review and request_approval.
        var script = new EngineerSpecialistScript("run-ok")
            .RunExternalHarness(0, "t1")
            .Commit(0, "Applied fix")
            .RequestApproval(0)
            .Build(0)
            .VerifyLive(0)
            .SelfReview(0)
            .RequestApproval(0)
            .Done("Fixed on the Paired PC.");
        await using var desktop = await Desktop.StartAsync(workTree, script, harnessImpl, liveVerifier);

        await using var workerHarness = await OpenWorkerAsync(consent, desktop.Executor());
        workerHarness.Server.EnqueueEngineering(NewEngineeringRequest("eng-ok", "run-ok"));

        await workerHarness.Worker.Tick(Ct);

        // Heartbeat advertises AllowConnectedEngineering == true + IEngineerRuns even with AllowClientCodeSandbox == false.
        Assert.NotNull(workerHarness.Server.LastCapability);
        Assert.False(workerHarness.Server.LastCapability!.AllowClientCodeSandbox);
        Assert.True(workerHarness.Server.LastCapability.AllowConnectedEngineering);
        Assert.Contains(ClientComputeConsentPolicy.ConnectedEngineeringCapability, workerHarness.Server.LastCapability.AdvertisedCapabilities ?? []);

        // NDJSON chunks streamed for each step of the local run, ending paused at approval-gate.
        var chunks = workerHarness.Server.EngineeringStream("eng-ok");
        Assert.True(
            chunks.Select(static c => c.Stage).Distinct().SequenceEqual([EngineerFlow.Work, EngineerFlow.ApprovalGate]),
            string.Join(" | ", chunks.Select(static c => $"{c.Stage}: {c.Progress} {c.Error}")));

        var terminal = chunks.Last();
        Assert.True(terminal.Done);
        Assert.Equal("approval-gate", terminal.Stage);
        Assert.NotNull(terminal.Result);

        var response = terminal.Result!;
        Assert.True(response.Ok, response.Error);
        Assert.True(response.PausedAtApprovalGate);
        Assert.Equal(workerHarness.MachineId, response.ExecutedByMachineId);
        Assert.NotNull(response.ChangeSet);
        Assert.NotNull(response.Receipt);
        Assert.Equal(expectedSha, response.ChangeSet!.CommitSha);
        Assert.Equal(expectedSha, response.Receipt!.CommitSha);
        Assert.True(response.Receipt.BuildVerified);
        Assert.True(response.Receipt.LiveVerified);
        Assert.Null(response.Receipt.PushedRef);
        Assert.Null(response.Receipt.PullRequestUrl);

        // The seat ran under the workbench gates: the early approval was refused by the build gate and changed nothing.
        script.Script.ShouldBeFinished();
        Assert.Equal(1, harnessImpl.ExecuteCount);
        var approvals = script.Results(EngineerSpecialistScript.Workbench + "request_approval");
        Assert.Equal(2, approvals.Count);
        Assert.Contains("\"isError\":true", approvals[0], StringComparison.Ordinal);
        Assert.Contains("build-and-test has not run for the head commit", approvals[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"isError\":true", approvals[1], StringComparison.Ordinal);

        // Paired PC NEVER pushes or opens PR directly, and raises no local confirmation — human approval stays in Cloud Ino.
        Assert.Equal(0, workTree.PushCalls);
        Assert.Equal(0, workTree.PrCalls);
        Assert.Empty(await desktop.PendingConfirmations());
        Assert.Contains($"publish:{expectedSha[..12]}", fakeCandidateHost.Calls);
        Assert.Contains($"remove:{expectedSha[..12]}", fakeCandidateHost.Calls);
    }

    [Fact]
    public async Task DeviceWorkerNeverReRunsAnEngineeringCallTheRelayNoLongerHolds()
    {
        var consent = new ClientCodeSandboxConsentStore(initialAllow: false, initialAllowConnectedEngineering: true);
        var executor = new RecordingEngineeringExecutor();

        await using var harness = await OpenWorkerAsync(consent, executor);
        harness.Server.Return404ForEngineeringStream = true;
        harness.Server.EnqueueEngineering(NewEngineeringRequest("eng-404", "run-404"));

        await harness.Worker.Tick(Ct);

        // The relay answered 404 (the call expired or is not this PC's) before reading the stream: nothing ran and no
        // unary fallback re-runs the engineering job behind the relay's back.
        Assert.Equal(0, executor.StreamingCalls);
        Assert.Equal(0, executor.UnaryCalls);
        Assert.Null(harness.Server.EngineeringResult("eng-404"));
    }

    [Fact]
    public async Task EngineerRunsNeuronRoutesToTier1PairedPcAndFallsBackWhenItGoesOffline()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        const string sha = "abcdef0123456789abcdef0123456789abcdef01";

        ConnectedEngineeringRequest? capturedRequest = null;
        var transport = new ScriptedEngineeringTransport(
            probe: static (_, _, _) => Task.FromResult(true),
            executeEngineering: (_, node, req, _, _) =>
            {
                capturedRequest = req;
                return Task.FromResult<ConnectedEngineeringResponse?>(new ConnectedEngineeringResponse(
                    Ok: true,
                    RunId: req.RunId,
                    FlowId: $"owner/flow.engineer/{req.RunId}",
                    Stage: "approval-gate",
                    PausedAtApprovalGate: true,
                    ChangeSet: new ConnectedEngineeringChangeSet(
                        CommitSha: sha,
                        BaseSha: "1111111111111111111111111111111111111111",
                        BranchName: "ino/engineer-tier1",
                        Repository: req.RepoSlug,
                        ChangedFiles: ["Flows/Demo.cs"],
                        Additions: 5,
                        Deletions: 1,
                        UnifiedDiff: "+// tier1"),
                    Receipt: new EngineerVerificationReceipt(
                        CommitSha: sha,
                        PullRequestUrl: null,
                        PushedRef: null,
                        BuildVerified: true,
                        LiveVerified: true,
                        CandidateHostKind: "ConnectedPC/LocalSlotCandidateSandbox",
                        VerificationSummary: "LiveVerify=True"),
                    ExecutedByMachineId: node.MachineId));
            });

        var router = new ConnectedComputeRouter(clock: clock, transport: transport);

        // 1. Node with ONLY AllowClientCodeSandbox == true is NOT eligible for Tier 1 Plane 2.
        await router.RecordHeartbeatAsync(
            OwnerBrain,
            new ComputeCapabilityAdvertisement(
                MachineId: "pc-sandbox-only",
                DeviceName: "Sandbox Only PC",
                ConsentMode: ComputeConsentMode.AutoAll,
                SandboxReady: true,
                SandboxRuntime: "unit-host",
                OsDescription: "Windows",
                MaxConcurrency: 2,
                HeartbeatAt: clock.GetUtcNow(),
                AllowClientCodeSandbox: true,
                AdvertisedCapabilities: [ClientComputeConsentPolicy.CodeSandboxCapability],
                AllowConnectedEngineering: false),
            Ct);

        Assert.Equal(ComputeExecutionTarget.CloudSandbox, (await router.ResolveRouteAsync(EngineeringComputeLanes.Engineering, OwnerBrain, Ct)).Target);

        // 2. Register an eligible online Paired PC advertising AllowConnectedEngineering == true -> Tier 1 selected!
        await router.RecordHeartbeatAsync(
            OwnerBrain,
            new ComputeCapabilityAdvertisement(
                MachineId: "pc-eng-1",
                DeviceName: "Vlad Workstation",
                ConsentMode: ComputeConsentMode.ExplicitToggle,
                SandboxReady: false,
                SandboxRuntime: "unit-host",
                OsDescription: "Windows",
                MaxConcurrency: 2,
                HeartbeatAt: clock.GetUtcNow(),
                AllowClientCodeSandbox: false,
                AdvertisedCapabilities: [ClientComputeConsentPolicy.ConnectedEngineeringCapability],
                AllowConnectedEngineering: true),
            Ct);

        var tier1 = await router.ResolveRouteAsync(EngineeringComputeLanes.Engineering, OwnerBrain, Ct);
        Assert.Equal(ComputeExecutionTarget.ConnectedClient, tier1.Target);
        Assert.Equal("pc-eng-1", tier1.Node?.MachineId);

        // 3. Cloud EngineerRunsNeuron routes StartEngineerRun to Tier 1 Paired PC with PauseAtApprovalGate == true.
        await using var services = new ServiceCollection()
            .AddSingleton<IConnectedComputeRouter>(router)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = services).Register<EngineerRunsNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(OwnerBrain.Value));
        var summary = await runs.StartEngineerRun(
            new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Tier 1 telemetry"),
            Ct);

        Assert.True(summary.Ok, summary.SummaryText);
        Assert.Equal("ConnectedPC", summary.Backend);
        Assert.Equal(FlowStatus.Waiting, summary.Status);
        Assert.Equal("approval-gate", summary.CurrentStage);
        Assert.Equal(sha, summary.WinningCommitSha);
        Assert.NotNull(summary.Receipt);
        Assert.Equal(sha, summary.Receipt!.CommitSha);
        Assert.True(summary.Receipt.BuildVerified);
        Assert.True(summary.Receipt.LiveVerified);
        Assert.Null(summary.PullRequestUrl);
        Assert.Null(summary.PushedRef);
        Assert.NotNull(capturedRequest);
        Assert.True(capturedRequest!.PauseAtApprovalGate);

        // 4. When the Paired PC goes offline, engineering routes back to the cloud sandbox.
        await router.MarkOfflineAsync(OwnerBrain, "pc-eng-1", Ct);
        Assert.Equal(ComputeExecutionTarget.CloudSandbox, (await router.ResolveRouteAsync(EngineeringComputeLanes.Engineering, OwnerBrain, Ct)).Target);
    }

    [Fact]
    public async Task CloudBrainRelayClientEnforces16MiBStreamCapAndIdleAndTotalTimeouts()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-plane2-relay-b1-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
            var credentials = new DeviceCredentials(new TestXorProtector(), Path.Combine(tempDir, "link.bin"));
            using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                await credentials.Write(new LinkSecrets(
                    new Uri("https://cloud.test"),
                    "cred-b1",
                    "cred-b1.access",
                    clock.GetUtcNow().AddHours(1),
                    "cred-b1.refresh",
                    clock.GetUtcNow().AddDays(30),
                    key.ExportPkcs8PrivateKey()), Ct);
            }

            // 1. NDJSON stream exceeding 16 MiB fails closed cleanly.
            var oversizedLine = JsonSerializer.Serialize(
                new RemoteSynapseChunk(
                    "eng-big",
                    0,
                    JsonSerializer.Serialize(new EngineeringStreamChunk(Progress: new string('x', 60_000)), EngineeringWireJson.Default.EngineeringStreamChunk),
                    Done: false,
                    Error: null),
                DeviceWireJson.Default.RemoteSynapseChunk) + "\n";
            var oversizedLineBytes = Encoding.UTF8.GetBytes(oversizedLine);
            using var oversizedHandler = new CustomStreamHttpHandler(_ => new RepeatingChunkStream(oversizedLineBytes, repeatCount: 300));
            using var oversizedHttp = new HttpClient(oversizedHandler);
            var oversizedCloud = new CloudClient(oversizedHttp, credentials, clock);
            var oversizedRelay = new CloudBrainRelayClient(oversizedHttp, oversizedCloud, credentials, clock: clock);

            var oversizedResult = await new RelayConnectedComputeTransport(oversizedRelay, oversizedRelay, clock: clock).ExecuteAsync(
                EngineeringComputeLanes.Engineering,
                OwnerBrain,
                Node("pc-1"),
                NewEngineeringRequest("eng-big", "run-big"),
                Ct);

            Assert.NotNull(oversizedResult);
            Assert.False(oversizedResult!.Ok);
            Assert.StartsWith("stream-size-limit-exceeded", oversizedResult.Error, StringComparison.Ordinal);

            // 2. Idle timeout aborts hung NDJSON stream and returns null for Tier 2/3 fallback.
            var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var idleHandler = new CustomStreamHttpHandler(_ => new HangingReadStream(readStarted));
            using var idleHttp = new HttpClient(idleHandler);
            var idleCloud = new CloudClient(idleHttp, credentials, clock);
            var idleRelay = new CloudBrainRelayClient(
                idleHttp,
                idleCloud,
                credentials,
                clock: clock,
                streamIdleTimeout: TimeSpan.FromSeconds(5));

            var idleTask = new RelayConnectedComputeTransport(idleRelay, idleRelay, clock: clock).ExecuteAsync(
                EngineeringComputeLanes.Engineering,
                OwnerBrain,
                Node("pc-1"),
                NewEngineeringRequest("eng-idle", "run-idle"),
                Ct);

            await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            clock.Advance(TimeSpan.FromSeconds(6));
            var idleResult = await idleTask.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.Null(idleResult);

            // 3. Total hard-cap timeout aborts stream even when idle timeout is longer.
            var totalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var totalHandler = new CustomStreamHttpHandler(_ => new HangingReadStream(totalStarted));
            using var totalHttp = new HttpClient(totalHandler);
            var totalCloud = new CloudClient(totalHttp, credentials, clock);
            var totalRelay = new CloudBrainRelayClient(
                totalHttp,
                totalCloud,
                credentials,
                clock: clock,
                streamIdleTimeout: TimeSpan.FromSeconds(120));

            var totalTask = new RelayConnectedComputeTransport(totalRelay, totalRelay, clock: clock).ExecuteAsync(
                EngineeringComputeLanes.Engineering,
                OwnerBrain,
                Node("pc-1"),
                NewEngineeringRequest("eng-total", "run-total") with { TimeoutSeconds = 15 },
                Ct);

            await totalStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            clock.Advance(TimeSpan.FromSeconds(16));
            var totalResult = await totalTask.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.Null(totalResult);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LocalConnectedEngineeringExecutorFailsClosedOnLiveVerifyHardcodesTheGateAndCleansUpOnCancelAndTimeout()
    {
        const string validSha = "0123456789abcdef0123456789abcdef01234567";
        static EngineerSpecialistScript Ships(string runId) => new EngineerSpecialistScript(runId)
            .RunExternalHarness(0, "t1")
            .Commit(0, "Applied fix")
            .Build(0)
            .VerifyLive(0)
            .SelfReview(0)
            .RequestApproval(0)
            .Done("Fixed on the Paired PC.");

        // 1. No live environment on this PC: the run records live-verify as not available, which a Cloud run would show the approver;
        //    the Paired PC refuses to hand such a commit to Cloud and cleans its worktree.
        var unconfiguredWorkTree = new FakeWorkTree(validSha);
        var noLiveScript = Ships("run-nolive");
        await using (var desktop = await Desktop.StartAsync(unconfiguredWorkTree, noLiveScript, new FakeEngineeringHarness(), live: null))
        {
            var unconfiguredResponse = await desktop.Executor().ExecuteAsync(NewEngineeringRequest("eng-nolive", "run-nolive"), Ct);
            Assert.False(unconfiguredResponse.Ok);
            Assert.True(
                unconfiguredResponse.Error?.StartsWith("live-verify-unconfigured", StringComparison.Ordinal) == true,
                unconfiguredResponse.Error + "\n" + await desktop.Inspect("run-nolive") + "\n" + Transcript(noLiveScript));
            Assert.Null(unconfiguredResponse.ChangeSet);
            Assert.Null(unconfiguredResponse.Receipt);
            Assert.Equal(1, unconfiguredWorkTree.CleanupCalls);
        }

        // 2. A failing live check: the live gate refuses request_approval, nothing is ready, and the Paired PC returns no ChangeSet.
        var redWorkTree = new FakeWorkTree(validSha);
        using var redHttp = new HttpClient(new StubLiveHttpHandler());
        using var redLive = LiveVerifier(new ScriptedCandidateSandbox(Workspace(), healthy: false, port: 52101), redHttp);
        var redScript = Ships("run-redlive");
        await using (var desktop = await Desktop.StartAsync(redWorkTree, redScript, new FakeEngineeringHarness(), redLive))
        {
            var redResponse = await desktop.Executor().ExecuteAsync(NewEngineeringRequest("eng-redlive", "run-redlive"), Ct);
            Assert.False(redResponse.Ok);
            Assert.False(string.IsNullOrWhiteSpace(redResponse.Error));
            Assert.Null(redResponse.ChangeSet);
            Assert.Null(redResponse.Receipt);
            Assert.Contains("live verification failed for the head commit", Assert.Single(redScript.Results(EngineerSpecialistScript.Workbench + "request_approval")), StringComparison.Ordinal);
            Assert.Equal(1, redWorkTree.CleanupCalls);
        }

        // 3. Hardcodes PausedAtApprovalGate == true even when the request sets PauseAtApprovalGate == false; nothing is confirmed
        //    or pushed locally and the worktree stays for Cloud.
        var okWorkTree = new FakeWorkTree(validSha);
        var fakeCandidateHost = new ScriptedCandidateSandbox(Workspace(), port: 52100);
        using var okHttp = new HttpClient(new StubLiveHttpHandler());
        using var liveVerifier = LiveVerifier(fakeCandidateHost, okHttp);
        await using (var desktop = await Desktop.StartAsync(okWorkTree, Ships("run-gate"), new FakeEngineeringHarness(), liveVerifier))
        {
            var okResponse = await desktop.Executor().ExecuteAsync(NewEngineeringRequest("eng-gate", "run-gate") with { PauseAtApprovalGate = false }, Ct);
            Assert.True(okResponse.Ok, okResponse.Error);
            Assert.True(okResponse.PausedAtApprovalGate);
            Assert.Equal("approval-gate", okResponse.Stage);
            Assert.Empty(await desktop.PendingConfirmations());
            Assert.Equal(0, okWorkTree.PushCalls);
            Assert.Equal(0, okWorkTree.CleanupCalls);
        }

        // 4. Cleans up the worktree when the caller cancels mid-execution.
        var cancelWorkTree = new FakeWorkTree(validSha);
        var cancelHarnessEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelHarness = new BlockingEngineeringHarness(cancelHarnessEntered);
        await using (var desktop = await Desktop.StartAsync(cancelWorkTree, Ships("run-cancel"), cancelHarness, liveVerifier))
        using (cancelHarness)
        {
            using var callerCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var cancelTask = desktop.Executor().ExecuteAsync(NewEngineeringRequest("eng-cancel", "run-cancel"), callerCts.Token);
            await cancelHarnessEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            await callerCts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelTask);
            Assert.Equal(1, cancelWorkTree.CleanupCalls);
        }

        // 5. Enforces the TimeoutSeconds execution cap via TimeProvider and cleans up the worktree on timeout.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var timeoutWorkTree = new FakeWorkTree(validSha);
        var timeoutHarnessEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeoutHarness = new BlockingEngineeringHarness(timeoutHarnessEntered);
        await using (var desktop = await Desktop.StartAsync(timeoutWorkTree, Ships("run-timeout"), timeoutHarness, liveVerifier))
        using (timeoutHarness)
        {
            var timeoutTask = desktop.Executor(clock: clock).ExecuteAsync(NewEngineeringRequest("eng-timeout", "run-timeout") with { TimeoutSeconds = 15 }, Ct);

            await timeoutHarnessEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            clock.Advance(TimeSpan.FromSeconds(16));
            var timeoutResponse = await timeoutTask.WaitAsync(TimeSpan.FromSeconds(5), Ct);

            Assert.False(timeoutResponse.Ok);
            Assert.StartsWith("timeout:", timeoutResponse.Error, StringComparison.Ordinal);
            Assert.Equal(1, timeoutWorkTree.CleanupCalls);
        }
    }

    // The Paired PC runs engineering only for a brain it is linked to, with connected engineering allowed by the person, and only
    // on behalf of that brain's verified owner. Otherwise it refuses before a run starts: no seat is said anything, no worktree is
    // prepared, and nothing is handed to Cloud.
    [Theory]
    [InlineData("not-linked")]
    [InlineData("not-allowed")]
    [InlineData("no-verified-owner")]
    public async Task LocalConnectedEngineeringExecutorRefusesWithoutAConnectedLinkThatAllowsEngineeringAndAVerifiedOwner(string refusal)
    {
        var workTree = new FakeWorkTree("0123456789abcdef0123456789abcdef01234567");
        var link = refusal switch
        {
            "not-linked" => PairedLink.NotJoined,
            "not-allowed" => PairedLink.ConnectedWithoutEngineering,
            _ => PairedLink.ConnectedWithEngineering,
        };
        IIdentityClient identity = refusal == "no-verified-owner"
            ? new BrainOwnerIdentity("someone-elses-brain", "someone-else")
            : new BrainOwnerIdentity(OwnerBrain.Value, OwnerBrain.Value);
        var script = new EngineerSpecialistScript($"run-{refusal}").Read().Done("Should never be seated.");
        await using var desktop = await Desktop.StartAsync(workTree, script, new FakeEngineeringHarness(), live: null, link, identity);

        var response = await desktop.Executor().ExecuteAsync(NewEngineeringRequest($"eng-{refusal}", $"run-{refusal}"), Ct);

        Assert.False(response.Ok);
        Assert.Null(response.ChangeSet);
        Assert.Null(response.Receipt);
        Assert.Contains(
            refusal == "no-verified-owner" ? "has no verified owner on this PC" : "is not served by a connected device link that allows connected engineering",
            response.Error,
            StringComparison.Ordinal);
        Assert.Empty(script.Script.Calls);
        Assert.Equal(0, workTree.PrepareCalls);
        Assert.Empty(await desktop.PendingConfirmations());
    }

    [Theory]
    [InlineData("not-a-hex-sha", true, true, true, null, null, "run-b3")]
    [InlineData("0123456789abcdef", true, true, true, null, null, "run-b3")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef01", false, true, true, null, null, "run-b3")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef01", true, false, true, null, null, "run-b3")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef01", true, true, false, null, null, "run-b3")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef01", true, true, true, "refs/heads/ino/rogue", null, "run-b3")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef01", true, true, true, null, "https://github.com/org/repo/pull/1", "run-b3")]
    [InlineData("abcdef0123456789abcdef0123456789abcdef01", true, true, true, null, null, "wrong-run-id")]
    public async Task EngineerRunsNeuronFailsClosedOnInvalidOrPolicyViolatingConnectedPcReceipt(
        string commitSha,
        bool buildVerified,
        bool liveVerified,
        bool pausedAtApprovalGate,
        string? pushedRef,
        string? pullRequestUrl,
        string responseRunId)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var transport = new ScriptedEngineeringTransport(
            probe: static (_, _, _) => Task.FromResult(true),
            executeEngineering: (_, node, req, _, _) => Task.FromResult<ConnectedEngineeringResponse?>(new ConnectedEngineeringResponse(
                Ok: true,
                RunId: responseRunId,
                FlowId: $"owner/flow.engineer/{req.RunId}",
                Stage: "approval-gate",
                PausedAtApprovalGate: pausedAtApprovalGate,
                ChangeSet: new ConnectedEngineeringChangeSet(
                    CommitSha: commitSha,
                    BaseSha: "1111111111111111111111111111111111111111",
                    BranchName: "ino/engineer-b3",
                    Repository: req.RepoSlug,
                    ChangedFiles: ["Flows/Demo.cs"],
                    Additions: 1,
                    Deletions: 0,
                    UnifiedDiff: "+// b3"),
                Receipt: new EngineerVerificationReceipt(
                    CommitSha: commitSha,
                    PullRequestUrl: pullRequestUrl,
                    PushedRef: pushedRef,
                    BuildVerified: buildVerified,
                    LiveVerified: liveVerified,
                    CandidateHostKind: "ConnectedPC/LocalSlotCandidateSandbox",
                    VerificationSummary: "LiveVerify"),
                ExecutedByMachineId: node.MachineId)));

        var router = new ConnectedComputeRouter(clock: clock, transport: transport);

        await router.RecordHeartbeatAsync(
            OwnerBrain,
            new ComputeCapabilityAdvertisement(
                MachineId: "pc-b3",
                DeviceName: "Test PC",
                ConsentMode: ComputeConsentMode.ExplicitToggle,
                SandboxReady: false,
                SandboxRuntime: "unit-host",
                OsDescription: "Windows",
                MaxConcurrency: 2,
                HeartbeatAt: clock.GetUtcNow(),
                AllowClientCodeSandbox: false,
                AdvertisedCapabilities: [ClientComputeConsentPolicy.ConnectedEngineeringCapability],
                AllowConnectedEngineering: true),
            Ct);

        await using var services = new ServiceCollection()
            .AddSingleton<IConnectedComputeRouter>(router)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = services).Register<EngineerRunsNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(OwnerBrain.Value));
        var summary = await runs.StartEngineerRun(
            new EngineerDelegationRequest(RepoSlug: "os", Goal: "Validate receipt fail-closed", RunId: "run-b3"),
            Ct);

        Assert.False(summary.Ok);
        Assert.Equal(FlowStatus.Failed, summary.Status);
        Assert.Contains("fail-closed refusal", summary.SummaryText, StringComparison.OrdinalIgnoreCase);
    }

    private static ConnectedEngineeringRequest NewEngineeringRequest(string jobId, string runId) => new(
        JobId: jobId,
        BrainId: OwnerBrain.Value,
        RunId: runId,
        RepoSlug: "os",
        Goal: "Fix bug on Paired PC",
        PauseAtApprovalGate: true);

    private static async Task<WorkerTestHarness> OpenWorkerAsync(
        ClientCodeSandboxConsentStore consent,
        ILocalEngineeringExecutor engineeringExecutor)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-plane2-worker-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var server = new FakeEngineeringCloudHandler();
        var http = new HttpClient(server);
        var credentials = new DeviceCredentials(new TestXorProtector(), Path.Combine(tempDir, "link.bin"));
        using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            await credentials.Write(new LinkSecrets(
                new Uri("https://cloud.test"),
                "cred-p2",
                "cred-p2.access",
                clock.GetUtcNow().AddHours(1),
                "cred-p2.refresh",
                clock.GetUtcNow().AddDays(30),
                key.ExportPkcs8PrivateKey()), Ct);
        }

        var machine = new MachineId(Path.Combine(tempDir, "machine-id"));
        var cloud = new CloudClient(http, credentials, clock);
        var options = new StaticOptionsMonitor<DevicesOptions>(new DevicesOptions
        {
            Compute = new ComputeCapabilityOptions
            {
                ConsentMode = ComputeConsentMode.ExplicitToggle,
                AllowClientCodeSandbox = consent.AllowClientCodeSandbox,
                AllowConnectedEngineering = consent.AllowConnectedEngineering,
            },
        });

        var worker = new DeviceWorker(
            cloud,
            credentials,
            [],
            machine,
            NullLogger<DeviceWorker>.Instance,
            clock: clock,
            deviceNameProvider: static () => "Test Desktop",
            options: options,
            consentStore: consent,
            resourceConsent: consent,
            engineeringConsent: consent,
            localEngineeringExecutor: engineeringExecutor);

        return new WorkerTestHarness(tempDir, machine.Value, server, http, worker);
    }

    // How the person linked the Desktop PC to the owner's brain.
    private enum PairedLink
    {
        ConnectedWithEngineering,
        ConnectedWithoutEngineering,
        NotJoined,
    }

    // Cloud's answer to the device link's status check: the link is live and not revoked.
    private sealed class CircleStatusHandler(string machineId) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(request.RequestUri?.AbsolutePath == CircleRoutes.Status
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new CircleStatusResponse("circle-owner", "Owner", "owner", false, false, machineId), DeviceWireJson.Default.CircleStatusResponse),
                        Encoding.UTF8,
                        "application/json"),
                }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    // The Desktop PC's own runtime: flow.engineer with its collaborators in DI, the scripted @engineer seat on the shared agent engine,
    // and the executor that starts the local run on it.
    private sealed class Desktop : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly TestOS _os;
        private readonly IWorkTree _workTree;

        private Desktop(ServiceProvider services, TestOS os, IWorkTree workTree, string root)
        {
            _services = services;
            _os = os;
            _workTree = workTree;
            Root = root;
        }

        public string Root { get; }

        // The PC is linked to the owner's brain with connected engineering allowed unless `link` says otherwise, and its directory
        // verifies the owner of that brain unless `identity` says otherwise.
        public static async Task<Desktop> StartAsync(
            IWorkTree workTree,
            EngineerSpecialistScript script,
            IEngineeringHarness harness,
            ILiveVerifier? live,
            PairedLink link = PairedLink.ConnectedWithEngineering,
            IIdentityClient? identity = null)
        {
            var root = Path.Combine(Path.GetTempPath(), "intochat-plane2-desktop-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(root);
            TestOS? bound = null;
            var services = new ServiceCollection();
            services.AddSingleton<INeuronProxies>(_ => bound!.Proxies);
            services.AddSingleton(_ => bound!.Edge);
            services.AddSingleton<DigitalBrain.Access.ICallerAmbient>(_ => bound!.Callers);
            // The PC's own device link: the real link neuron over this PC's credentials, answered by Cloud's link status.
            var machine = new MachineId(Path.Combine(root, "machine-id"));
            var credentials = new DeviceCredentials(new TestXorProtector(), Path.Combine(root, "link.bin"));
            if (link != PairedLink.NotJoined)
            {
                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                await credentials.Write(new LinkSecrets(
                    new Uri("https://cloud.test"),
                    "cred-desktop",
                    "cred-desktop.access",
                    DateTimeOffset.UtcNow.AddHours(1),
                    "cred-desktop.refresh",
                    DateTimeOffset.UtcNow.AddDays(30),
                    key.ExportPkcs8PrivateKey()), Ct);
            }

            services.AddSingleton(machine);
            services.AddSingleton(credentials);
            services.AddSingleton(new CloudClient(new HttpClient(new CircleStatusHandler(machine.Value)), credentials, TimeProvider.System));
            services.AddSingleton(identity ?? new BrainOwnerIdentity(OwnerBrain.Value, OwnerBrain.Value));
            services.AddSingleton(workTree);
            services.AddSingleton<IEngineerPlanner>(new FakeEngineerPlanner());
            services.AddSingleton(harness);
            services.AddSingleton<IWorkspaceSandbox>(new FakeBuildVerifier(succeeded: true));
            if (live is not null)
            {
                services.AddSingleton(live);
            }

            services.AddEngineering();
            new FakeSet().Llm(script.Script).Apply(services);
            var provider = services.BuildServiceProvider();
            var os = TestOS.Local(o => o.Services = provider);
            bound = os;
            os.Register(typeof(IntoChat.OS.Modules.AI.AIModule).Assembly);
            os.RegisterCatalog();
            if (link != PairedLink.NotJoined)
            {
                os.SeedStoredState(
                    new NeuronId(OwnerBrain, "devices.link", "device-link"),
                    JsonSerializer.Serialize(
                        new DeviceLinkRecord
                        {
                            State = LinkState.Connected,
                            Server = "https://cloud.test/",
                            DeviceName = "Test Desktop",
                            AllowConnectedEngineering = link == PairedLink.ConnectedWithEngineering,
                        },
                        JsonSerializerOptions.Web));
            }

            return new Desktop(provider, os, workTree, root);
        }

        public LocalConnectedEngineeringExecutor Executor(MachineId? machine = null, TimeProvider? clock = null)
            => new(_os.Proxies, _workTree, machine, edge: _os.Edge, identity: _os.Services.GetRequiredService<IIdentityClient>(), clock: clock);

        // What the brain's owner sees of the local run on this PC.
        public async Task<string> Inspect(string runId)
        {
            using var owner = _os.Edge.Enter(_os.Edge.Person(OwnerBrain.Value, OwnerBrain.Value, OwnerBrain));
            var run = await _os.Get<IEngineerRuns>(IEngineerRuns.Key(OwnerBrain.Value)).InspectEngineerRun($"{OwnerBrain.Value}/{IEngineerRuns.EngineerFlow}/{runId}", Ct);
            var head = await _os.Get<IntoChat.OS.Modules.Apps.Flows.IFlowStarter>(NeuronId.Parse(run.FlowId)).Head();
            return $"{run.Status} {run.CurrentStage} sel={run.SelectedCandidateIndex} sha={run.WinningCommitSha} {run.SummaryText}\n{head.InnerJson}";
        }

        public async Task<IReadOnlyList<DigitalBrain.Confirmation.ConfirmationRequested>> PendingConfirmations()
        {
            using var owner = _os.Edge.Enter(_os.Edge.Person(OwnerBrain.Value, OwnerBrain.Value, OwnerBrain));
            return (await _os.Get<DigitalBrain.Confirmation.IConfirmationInbox>(new NeuronId(OwnerBrain, "runtime.confirmations", DigitalBrain.Confirmation.IConfirmations.ConfirmationsNeuronKey)).Read()).Pending;
        }

        public async ValueTask DisposeAsync()
        {
            await _os.DisposeAsync();
            await _services.DisposeAsync();
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    private sealed class WorkerTestHarness(
        string tempDir,
        string machineId,
        FakeEngineeringCloudHandler server,
        HttpClient http,
        DeviceWorker worker) : IAsyncDisposable
    {
        public string MachineId { get; } = machineId;
        public FakeEngineeringCloudHandler Server { get; } = server;
        public DeviceWorker Worker { get; } = worker;

        public ValueTask DisposeAsync()
        {
            Worker.Dispose();
            http.Dispose();
            Server.Dispose();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }

    private static ConnectedComputeNode Node(string machineId) => new(
        BrainId: OwnerBrain.Value,
        MachineId: machineId,
        DeviceName: machineId,
        ConsentMode: ComputeConsentMode.ExplicitToggle,
        SandboxReady: false,
        SandboxRuntime: "unit-host",
        Status: ComputeNodeStatus.Online,
        LastHeartbeatAt: DateTimeOffset.UnixEpoch,
        AllowConnectedEngineering: true,
        AdvertisedCapabilities: [ClientComputeConsentPolicy.ConnectedEngineeringCapability]);

    private sealed class FakeEngineeringCloudHandler : HttpMessageHandler
    {
        public FakeTunnelRelay Tunnel { get; } = new();
        public ComputeCapabilityAdvertisement? LastCapability { get; private set; }
        public bool Return404ForEngineeringStream { get; set; }

        public void EnqueueEngineering(ConnectedEngineeringRequest req) => Tunnel.EnqueueEngineering(req);

        // The terminal answer, whether the PC posted it unary or as its stream's last chunk.
        public ConnectedEngineeringResponse? EngineeringResult(string jobId)
            => Tunnel.ResultPayload(jobId, EngineeringWireJson.Default.ConnectedEngineeringResponse)
                ?? EngineeringStream(jobId).LastOrDefault(static c => c.Done)?.Result;

        public IReadOnlyList<EngineeringStreamChunk> EngineeringStream(string jobId)
            => Tunnel.ChunkPayloads(jobId, EngineeringWireJson.Default.EngineeringStreamChunk);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;

            if (request.Method == HttpMethod.Put && path == DeviceRoutes.Models)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (request.Method == HttpMethod.Put && path == DeviceRoutes.ComputeCapability)
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                LastCapability = JsonSerializer.Deserialize(body, DeviceWireJson.Default.ComputeCapabilityAdvertisement);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (Return404ForEngineeringStream
                && request.Method == HttpMethod.Post
                && path.StartsWith(CircleRoutes.Prefix + "/tunnel/", StringComparison.Ordinal)
                && path.EndsWith("/stream", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return await Tunnel.TryHandle(request, cancellationToken) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private sealed class RecordingEngineeringExecutor : IStreamingLocalEngineeringExecutor
    {
        public int StreamingCalls { get; private set; }
        public int UnaryCalls { get; private set; }

        public Task<ConnectedEngineeringResponse> ExecuteAsync(ConnectedEngineeringRequest request, CancellationToken ct = default)
        {
            UnaryCalls++;
            return Task.FromResult(new ConnectedEngineeringResponse(Ok: true, RunId: request.RunId, Stage: "approval-gate", PausedAtApprovalGate: true));
        }

        public async IAsyncEnumerable<EngineeringStreamChunk> ExecuteStreamingAsync(
            ConnectedEngineeringRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            StreamingCalls++;
            yield return new EngineeringStreamChunk(
                Stage: "approval-gate",
                Progress: "done",
                Done: true,
                Result: new ConnectedEngineeringResponse(Ok: true, RunId: request.RunId, Stage: "approval-gate", PausedAtApprovalGate: true));
            await Task.CompletedTask;
        }
    }

    private sealed class ScriptedEngineeringTransport(
        Func<BrainId, ConnectedComputeNode, CancellationToken, Task<bool>> probe,
        Func<BrainId, ConnectedComputeNode, ConnectedEngineeringRequest, Func<EngineeringStreamChunk, Task>?, CancellationToken, Task<ConnectedEngineeringResponse?>> executeEngineering)
        : IConnectedComputeTransport
    {
        public Task<bool> ProbeAsync(BrainId brainId, ConnectedComputeNode node, CancellationToken ct = default)
            => probe(brainId, node, ct);

        public async Task<TResponse?> ExecuteAsync<TRequest, TResponse>(
            ComputeLane<TRequest, TResponse> lane,
            BrainId brainId,
            ConnectedComputeNode node,
            TRequest request,
            CancellationToken ct = default)
            where TRequest : class
            where TResponse : class
            => request is ConnectedEngineeringRequest engineering
                ? await executeEngineering(brainId, node, engineering, null, ct) as TResponse
                : null;
    }

    private sealed class FakeWorkTree(string commitSha) : IWorkTree
    {
        public int PushCalls { get; private set; }
        public int PrCalls { get; private set; }
        public int CleanupCalls { get; private set; }
        public int PrepareCalls { get; private set; }

        public IReadOnlyList<RegisteredRepository> ListRepositories() => [new RegisteredRepository("os", Path.GetTempPath())];
        public void RegisterRepository(RegisteredRepository repository) { }
        public RegisteredRepository ResolveRepository(RepositoryId repositoryId) => new(repositoryId.Value, Path.GetTempPath());

        public Task<WorkTreeLease> PrepareAsync(RepositoryId repositoryId, string runId, string goal, BranchName? baseBranch = null, CancellationToken ct = default)
            => Task.FromResult(Prepared(new WorkTreeLease(
                RunId: runId,
                RepositoryId: repositoryId.Value,
                SourceRepoPath: Path.GetTempPath(),
                TreePath: Path.GetTempPath(),
                RealGitDirPath: Path.GetTempPath(),
                GitPointerSha256Hex: "deadbeef",
                BaseBranch: baseBranch?.Value ?? "master",
                BaseCommitSha: "1111111111111111111111111111111111111111",
                BranchName: $"ino/pc-{runId}")));

        private WorkTreeLease Prepared(WorkTreeLease lease)
        {
            PrepareCalls++;
            return lease;
        }

        public Task<ChangeSet> VerifyAndCommitAsync(WorkTreeLease lease, string commitMessage, CancellationToken ct = default)
            => Task.FromResult(ChangeSet.Create(
                CommitSha.Parse(commitSha),
                [RepoPath.Parse("Flows/Demo.cs")],
                "+// fixed on Paired PC",
                additions: 1,
                deletions: 0));

        public Task<string> PushAsync(WorkTreeLease lease, CommitSha approvedSha, CancellationToken ct = default)
        {
            PushCalls++;
            throw new InvalidOperationException("Paired PC relay must pause at approval-gate and never push directly.");
        }

        public Task<string?> CreateDraftPullRequestAsync(WorkTreeLease lease, string prTitle, string prBody, CancellationToken ct = default)
        {
            PrCalls++;
            throw new InvalidOperationException("Paired PC relay must pause at approval-gate and never open PR directly.");
        }

        public Task<PublishedPrResult> PublishAsync(WorkTreeLease lease, CommitSha approvedSha, string prTitle, string prBody, CancellationToken ct = default)
            => throw new InvalidOperationException("Paired PC relay must pause at approval-gate.");

        public Task CleanupAsync(WorkTreeLease lease, CancellationToken ct = default)
        {
            CleanupCalls++;
            return Task.CompletedTask;
        }
    }

    // Blocks inside the external harness until the fact is done with it; disposing it lets the desktop runtime stop.
    private sealed class BlockingEngineeringHarness(TaskCompletionSource entered) : IEngineeringHarness, IDisposable
    {
        private readonly CancellationTokenSource _release = new();

        public EngineeringHarnessKind Kind => EngineeringHarnessKind.InoNative;
        public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);

        public async Task<EngineeringHarnessResult> ExecuteAsync(EngineeringHarnessRequest request, Func<OperationProgressed, Task>? onProgress = null, CancellationToken ct = default)
        {
            entered.TrySetResult();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _release.Token);
            await Task.Delay(Timeout.InfiniteTimeSpan, linked.Token);
            throw new UnreachableException();
        }

        public void Dispose()
        {
            _release.Cancel();
            _release.Dispose();
        }
    }

    private sealed class CustomStreamHttpHandler(Func<HttpRequestMessage, Stream> streamFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StreamContent(streamFactory(request));
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-ndjson") { CharSet = "utf-8" };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class RepeatingChunkStream(byte[] chunk, int repeatCount) : Stream
    {
        private int _emitted;
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_emitted >= repeatCount)
            {
                return 0;
            }

            var remaining = chunk.Length - _offset;
            var toCopy = Math.Min(count, remaining);
            Buffer.BlockCopy(chunk, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            if (_offset >= chunk.Length)
            {
                _offset = 0;
                _emitted++;
            }

            return toCopy;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_emitted >= repeatCount)
            {
                return ValueTask.FromResult(0);
            }

            var remaining = chunk.Length - _offset;
            var toCopy = Math.Min(buffer.Length, remaining);
            chunk.AsMemory(_offset, toCopy).CopyTo(buffer);
            _offset += toCopy;
            if (_offset >= chunk.Length)
            {
                _offset = 0;
                _emitted++;
            }

            return ValueTask.FromResult(toCopy);
        }
    }

    private sealed class HangingReadStream(TaskCompletionSource readStarted) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            readStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    // Every call the scripted seat made and what it read back, for a failure message.
    private static string Transcript(EngineerSpecialistScript script)
        => string.Join("\n", script.Script.Calls.Select(static c => $"{c.Name} -> {c.ResultText}"));

    private sealed class FakeEngineerPlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(string repositoryId, string goal, IReadOnlyList<string> allowedExtensions, int maxChangedFiles, CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(
                goal,
                "Minimal surgical fix",
                "Approved",
                [],
                [new EngineerTaskItem("t1", "Apply fix", "csharp", ["Flows/Demo.cs"], [], "Update Flows/Demo.cs")]));
    }

    private sealed class FakeEngineeringHarness : IEngineeringHarness
    {
        private int _executeCount;

        public int ExecuteCount => Volatile.Read(ref _executeCount);
        public EngineeringHarnessKind Kind => EngineeringHarnessKind.InoNative;
        public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);

        public Task<EngineeringHarnessResult> ExecuteAsync(EngineeringHarnessRequest request, Func<OperationProgressed, Task>? onProgress = null, CancellationToken ct = default)
            => Task.FromResult(Record(new EngineeringHarnessResult(
                Succeeded: true,
                Harness: Kind,
                Summary: "Applied fix",
                ModelId: "local-test",
                TouchedFiles: ["Flows/Demo.cs"],
                DeletedFiles: [],
                CompletedSlices: request.RatifiedPlan.Slices,
                ProgressEvents: [])));

        private EngineeringHarnessResult Record(EngineeringHarnessResult result)
        {
            Interlocked.Increment(ref _executeCount);
            return result;
        }
    }

    private sealed class FakeBuildVerifier(bool succeeded) : IWorkspaceSandbox
    {
        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
            => Task.FromResult<EngineerBuildReport?>(new EngineerBuildReport(
                succeeded,
                succeeded,
                succeeded,
                succeeded,
                succeeded ? 0 : 1,
                0,
                succeeded ? 1 : 0,
                succeeded ? 0 : 1,
                [],
                120,
                succeeded ? "Build & tests passed." : "Build failed."));
    }

    private static CandidateWorkspace Workspace() => new(new FakeCandidateGit(), _ => Task.FromResult(Path.Combine(Path.GetTempPath(), "intochat-plane2", ".intochat-os")));

    private static EngineerLiveVerifier LiveVerifier(IWorkspaceSandbox candidates, HttpClient http)
        => new(services: new ServiceCollection()
            .AddSingleton(candidates).AddSingleton<WorkspaceSandboxRouter>()
            .AddSingleton(http).AddSingleton<IntoChat.OS.Host.Brains.IIntoChatOSBrains>(new FakeCandidateMcp())
            .BuildServiceProvider());

    private sealed class StubLiveHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"Healthy"}""", Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class TestXorProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => [.. plaintext];
        public byte[] Unprotect(byte[] ciphertext) => [.. ciphertext];
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}

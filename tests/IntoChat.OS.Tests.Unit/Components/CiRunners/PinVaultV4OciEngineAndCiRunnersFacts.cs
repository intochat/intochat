using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.Aspire.Screens;
using IntoChat.CiRunners;
using IntoChat.CiRunners.Hosting;
using IntoChat.ComputeFabric.Domain;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Apps.Tests.Unit.Settings;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.OciEngine;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Release.Distribution;
using IntoChat.SoftwareEngineering;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.CiRunners;

public sealed class CiRunnerModuleOnTestOS : ModuleOnTestOSFacts<CiRunnerModule>;

public sealed class PinVaultV4OciEngineAndCiRunnersFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PinVaultStatusReader_ParsesRustSchemaV2_And_LegacySchemaV1_MergingLiveRamState()
    {
        using var scope = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var receiverVault = new PinnedSecretReceiverVault();
        receiverVault.StoreSecret("ci-github-token", "ghp_secret_never_serialized"u8);

        const string SchemaV2Json = """
            {
              "version": 2,
              "vault_exists": true,
              "entry_count": 2,
              "legacy_count": 1,
              "entries": [
                {
                  "name": "ci-github-token",
                  "format": "pin-vault4",
                  "receiver_present": true,
                  "receiver_command": "ci-runners",
                  "kind": "github-pat",
                  "description": "GitHub Actions runner token",
                  "tags": ["ci-runners", "owner:hanzhad"],
                  "expects": "github-token",
                  "receiver_target": "ci-runners:hanzhad"
                },
                {
                  "name": "legacy-ssh-key",
                  "format": "pin-vault2",
                  "receiver_present": false,
                  "kind": "ssh"
                }
              ]
            }
            """;

        var readerV2 = new PinVaultStatusReader(
            receiverVault,
            statusJsonReader: _ => Task.FromResult<string?>(SchemaV2Json));

        var snapV2 = await readerV2.ReadAsync(Ct, forceRefresh: true);
        Assert.Equal(2, snapV2.Version);
        Assert.True(snapV2.VaultExists);
        Assert.Equal(2, snapV2.EntryCount);
        Assert.Equal(1, snapV2.LegacyCount);
        Assert.Equal(2, snapV2.Entries.Length);

        var ciEntry = snapV2.Entries.Single(static e => e.Name == "ci-github-token");
        Assert.True(ciEntry.UnlockedInRam);
        Assert.Equal("pin-vault4", ciEntry.Format);
        Assert.True(ciEntry.ReceiverPresent);
        Assert.Equal("ci-runners", ciEntry.ReceiverCommand);
        Assert.Equal("github-pat", ciEntry.Kind);
        Assert.Equal("GitHub Actions runner token", ciEntry.Description);
        Assert.NotNull(ciEntry.Tags);
        Assert.Equal(["ci-runners", "owner:hanzhad"], ciEntry.Tags!);
        Assert.Equal("github-token", ciEntry.Expects);
        Assert.Equal("ci-runners:hanzhad", ciEntry.ReceiverTarget);

        var legacyEntry = snapV2.Entries.Single(static e => e.Name == "legacy-ssh-key");
        Assert.False(legacyEntry.UnlockedInRam);
        Assert.Equal("pin-vault2", legacyEntry.Format);
        Assert.False(legacyEntry.ReceiverPresent);

        // Verify legacy Schema v1 still parses cleanly and merges RAM state.
        const string SchemaV1Json = """
            {"version":1,"entries":[{"name":"ci-github-token","receiver_present":true}]}
            """;
        var snapV1 = PinVaultStatusReader.ParseStatusJson(SchemaV1Json, receiverVault);
        Assert.Equal(1, snapV1.Version);
        Assert.True(snapV1.VaultExists);
        Assert.Equal(1, snapV1.EntryCount);
        Assert.Equal(0, snapV1.LegacyCount);
        Assert.True(Assert.Single(snapV1.Entries).UnlockedInRam);
    }

    [Fact]
    public void PinVaultBinaryResolver_And_OuterEnvAdapters_ApplyPlatformContracts()
    {
        var winCandidates = PinVaultBinaryResolver.GetCandidatePaths(
            "pin-vault",
            isWindows: true,
            isMacOs: false,
            localAppData: @"C:\Users\alice\AppData\Local",
            appBaseDirectory: @"C:\IntoChat",
            pathEnvironment: @"C:\Tools");
        Assert.Contains(@"C:\Users\alice\AppData\Local\pin-vault\bin\pin-vault.exe", winCandidates);
        Assert.Contains(@"C:\IntoChat\runtime\bin\pin-vault.exe", winCandidates);
        Assert.Contains(@"C:\Tools\pin-vault.exe", winCandidates);

        var macCandidates = PinVaultBinaryResolver.GetCandidatePaths(
            "pin-vault-gui",
            isWindows: false,
            isMacOs: true,
            appBaseDirectory: "/Applications/IntoChat",
            pathEnvironment: "/usr/bin");
        Assert.Contains("/Applications/PinVault.app/Contents/MacOS/pin-vault-gui", macCandidates);
        Assert.Contains("/opt/homebrew/bin/pin-vault-gui", macCandidates);
        Assert.Contains("/usr/local/bin/pin-vault-gui", macCandidates);

        var linuxCandidates = PinVaultBinaryResolver.GetCandidatePaths(
            "pin-vault",
            isWindows: false,
            isMacOs: false,
            userProfile: "/home/sovereign",
            appBaseDirectory: "/opt/intochat",
            pathEnvironment: "/bin");
        Assert.Contains("/usr/local/bin/pin-vault", linuxCandidates);
        Assert.Contains("/usr/bin/pin-vault", linuxCandidates);
        Assert.Contains(Path.Combine("/home/sovereign", ".local", "bin", "pin-vault"), linuxCandidates);

        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        new MacOsKeychainPinVaultAdapter().ApplyEnvironment(env, "/Users/alice/.pin-vault");
        Assert.Equal("io.intochat.os.pinvault", env["PIN_VAULT_KEYCHAIN_SERVICE"]);
        Assert.Equal("/Users/alice/.pin-vault", env["PIN_VAULT_HOME"]);

        new WindowsDpapiPinVaultAdapter().ApplyEnvironment(env, @"C:\Users\alice\AppData\Local\pin-vault");
        Assert.Equal("dpapi", env["PIN_VAULT_OUTER_BACKEND"]);
        Assert.False(env.ContainsKey("PIN_VAULT_KEYCHAIN_SERVICE"));

        new SovereignCustodyWrapPinVaultAdapter("/usr/lib/intochat/IntoChat.OS.Kernel").ApplyEnvironment(env, "/var/lib/intochat/pin-vault");
        Assert.Equal("/usr/lib/intochat/IntoChat.OS.Kernel --custody-wrap", env["PIN_VAULT_WRAP"]);
        Assert.False(env.ContainsKey("PIN_VAULT_OUTER_BACKEND"));
    }

    [Fact]
    public async Task PinVaultProvisioner_ConstructsRepeatableReceiverArgs_And_ExecutesMigrateAndGuiUnlock()
    {
        var intoChatSpec = PinVaultProvisioner.ForIntoChatReceiver(
            "openai-api-key",
            "/usr/lib/intochat/IntoChat.OS.Kernel",
            kind: "api-key",
            description: "OpenAI primary key",
            tags: ["ai", "openai"]);
        var intoChatArgs = PinVaultProvisioner.BuildAddArguments(intoChatSpec);
        Assert.Equal(
            [
                "add", "openai-api-key", "--stdin",
                "--receiver-cmd", "/usr/lib/intochat/IntoChat.OS.Kernel",
                "--receiver-arg", "--pin-receiver",
                "--receiver-arg", "openai-api-key",
                "--kind", "api-key",
                "--description", "OpenAI primary key",
                "--tag", "ai",
                "--tag", "openai",
                "--expects", "token",
                "--receiver-target", "intochat:openai-api-key",
            ],
            intoChatArgs);

        var ciSpec = PinVaultProvisioner.ForCiRunnersOwner("ci-hanzhad", "hanzhad");
        var ciArgs = PinVaultProvisioner.BuildAddArguments(ciSpec);
        Assert.Equal(
            [
                "add", "ci-hanzhad", "--stdin",
                "--receiver-cmd", "ci-runners",
                "--receiver-arg", "unlock",
                "--receiver-arg", "--owner",
                "--receiver-arg", "hanzhad",
                "--receiver-arg", "--stdin",
                "--kind", "github-pat",
                "--description", "GitHub Actions runner registration token for hanzhad",
                "--tag", "ci-runners",
                "--tag", "owner:hanzhad",
                "--expects", "github-token",
                "--receiver-target", "ci-runners:hanzhad",
            ],
            ciArgs);

        var invocations = new List<(string Binary, string[] Args, int StdinLen, Dictionary<string, string?> Env)>();
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [PinVaultBinaryResolver.PinVaultBinaryConfigKey] = "/mock/bin/pin-vault",
                [PinVaultBinaryResolver.PinVaultGuiBinaryConfigKey] = "/mock/bin/pin-vault-gui",
                [PinVaultBinaryResolver.PinVaultHomeConfigKey] = "/mock/pin-vault-home",
            })
            .Build();

        var provisioner = new PinVaultProvisioner(
            configuration: cfg,
            outerStrategy: new SovereignCustodyWrapPinVaultAdapter("/opt/intochat/IntoChat.OS.Kernel"),
            executor: (bin, args, stdin, env, _) =>
            {
                invocations.Add((bin, [.. args], stdin?.Length ?? 0, new Dictionary<string, string?>(env, StringComparer.Ordinal)));
                return Task.FromResult((0, string.Empty, string.Empty));
            },
            fileExists: static p => p is "/mock/bin/pin-vault" or "/mock/bin/pin-vault-gui");

        var secretBytes = "ghp_super_secret_token"u8.ToArray();
        var addRes = await provisioner.AddEntryFromBytesAsync(ciSpec, secretBytes, Ct);
        Assert.True(addRes.Succeeded);
        Assert.DoesNotContain(invocations[0].Args, static a => a.Contains("ghp_super_secret_token", StringComparison.Ordinal));
        Assert.Equal(secretBytes.Length, invocations[0].StdinLen);
        Assert.Equal("/opt/intochat/IntoChat.OS.Kernel --custody-wrap", invocations[0].Env["PIN_VAULT_WRAP"]);

        var migrateRes = await provisioner.MigrateLegacyEntriesAsync(ct: Ct);
        Assert.True(migrateRes.Succeeded);
        Assert.Equal(["migrate"], invocations[1].Args);

        var unlockRes = await provisioner.UnlockWithGuiAsync(ct: Ct);
        Assert.True(unlockRes.Succeeded);
        Assert.Equal(["unlock", "--gui"], invocations[2].Args);
        Assert.Equal("/mock/bin/pin-vault-gui", invocations[2].Env["PIN_VAULT_GUI_BIN"]);
    }

    [Fact]
    public async Task VaultSection_SurfacesPinVault4FormatTagsUnlockGuiAndMigrateLegacyButton()
    {
        using var scope = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var receiverVault = new PinnedSecretReceiverVault();
        receiverVault.StoreSecret("ci-token", "never-leak-to-ui"u8);

        const string SchemaV2WithLegacy = """
            {
              "version": 2,
              "vault_exists": true,
              "entry_count": 2,
              "legacy_count": 1,
              "entries": [
                {
                  "name": "ci-token",
                  "format": "pin-vault4",
                  "receiver_present": true,
                  "kind": "github-pat",
                  "tags": ["ci-runners"],
                  "receiver_target": "ci-runners:hanzhad"
                },
                {
                  "name": "old-token",
                  "format": "pin-vault2",
                  "receiver_present": true
                }
              ]
            }
            """;

        var reader = new PinVaultStatusReader(receiverVault, statusJsonReader: _ => Task.FromResult<string?>(SchemaV2WithLegacy));
        var executedCommands = new List<string[]>();
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [PinVaultBinaryResolver.PinVaultBinaryConfigKey] = "/mock/pin-vault",
            })
            .Build();
        var provisioner = new PinVaultProvisioner(
            configuration: cfg,
            statusReader: reader,
            executor: (_, args, _, _, _) =>
            {
                executedCommands.Add([.. args]);
                return Task.FromResult((0, "", ""));
            },
            fileExists: static p => p == "/mock/pin-vault");

        await using var services = new ServiceCollection()
            .AddSingleton(receiverVault)
            .AddSingleton<ICredentialVault>(receiverVault)
            .AddSingleton(reader)
            .AddSingleton(provisioner)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = services).RegisterCatalog();
        os.RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("vault", null));

        var json = Regex.Unescape(await settings.ReadChildJsonAsync("models", new BrainId("local")));
        Assert.Contains("pin-vault4", json, StringComparison.Ordinal);
        Assert.Contains("pin-vault2", json, StringComparison.Ordinal);
        Assert.Contains("Unlock Vault (GUI)", json, StringComparison.Ordinal);
        Assert.Contains("Migrate Legacy Entries", json, StringComparison.Ordinal);
        Assert.Contains("ci-runners:hanzhad", json, StringComparison.Ordinal);
        Assert.DoesNotContain("never-leak-to-ui", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MacOsLima_WindowsWsl2_SovereignKvm_And_SharedMobyOciIsolation_EnforceSingleSharedEngineAndZeroHostMounts()
    {
        // 1. MacOsLimaEngineSupervisor YAML invariant: mounts: [], kata-vz on M3/M4, sysbox-runc on M1/M2
        var m4Yaml = MacOsLimaEngineSupervisor.GenerateLimaYaml("/Users/dev/.intochat/lima/intochat-engine/sock/docker.sock", supportsNestedVirtualization: true);
        Assert.Contains("mounts: []", m4Yaml, StringComparison.Ordinal);
        Assert.Contains("nestedVirtualization: true", m4Yaml, StringComparison.Ordinal);
        Assert.Contains("kata-vz", m4Yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("~:", m4Yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("/Users", m4Yaml.Replace("/Users/dev/.intochat/lima/intochat-engine/sock/docker.sock", "", StringComparison.Ordinal), StringComparison.Ordinal);

        var m1Yaml = MacOsLimaEngineSupervisor.GenerateLimaYaml("/Users/dev/.intochat/lima/intochat-engine/sock/docker.sock", supportsNestedVirtualization: false);
        Assert.Contains("mounts: []", m1Yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("nestedVirtualization: true", m1Yaml, StringComparison.Ordinal);
        Assert.Contains("sysbox-runc", m1Yaml, StringComparison.Ordinal);

        // 2. WindowsWsl2EngineSupervisor reuses existing Windows pipe without spawning duplicate WSL2 dockerd
        var runnerCalls = new List<(string File, string[] Args)>();
        var fakeRunner = new FakeProcessRunner((file, args) =>
        {
            runnerCalls.Add((file, args));
            if (file == "docker" && args.SequenceEqual(["ps", "-q"]))
            {
                return new HostProcessResult(0, "c1\nc2\n", string.Empty);
            }

            return new HostProcessResult(0, string.Empty, string.Empty);
        });

        var wslSupervisor = new WindowsWsl2EngineSupervisor(fakeRunner, windowsPipeProbe: static () => true);
        var wslStatus = await wslSupervisor.EnsureStartedAsync(Ct);
        Assert.True(wslStatus.Running);
        Assert.Equal(WindowsWsl2EngineSupervisor.DefaultWindowsDockerPipeUri, wslStatus.DockerSocketUri);
        Assert.Equal(2, wslStatus.ActiveContainers);
        Assert.DoesNotContain(runnerCalls, static c => c.File == "wsl.exe");

        // 3. SovereignKvmMobyEngineSupervisor uses PART4 /var/lib/intochat/engine + kata runtime when /dev/kvm exists
        var kvmSupervisor = new SovereignKvmMobyEngineSupervisor(
            fakeRunner,
            kvmProbe: static () => true,
            fileExists: static path => path is "/dev/kvm" or "/var/run/docker.sock");
        Assert.Contains("--data-root=/var/lib/intochat/engine", kvmSupervisor.BuildDockerdArguments());
        var kvmStatus = await kvmSupervisor.ProbeStatusAsync(Ct);
        Assert.True(kvmStatus.Running);
        Assert.Equal("io.containerd.kata.v2", kvmStatus.IsolationRuntime);

        // 4. SharedMobyOciIsolationStrategy delegates Tier-3 OciContainer runs to IOciEngineSupervisor
        runnerCalls.Clear();
        var isolation = new SharedMobyOciIsolationStrategy(kvmSupervisor, fakeRunner);
        Assert.Equal("SharedMobyOci", isolation.Name);
        Assert.True(isolation.SupportsLocalOciContainers);
        Assert.False(isolation.OffloadsOciToMesh);

        var exitCode = await isolation.RunIsolatedAsync(
            WorkloadIsolationTier.OciContainer,
            "ghcr.io/intochat/worker:latest",
            ["dotnet", "--info"],
            environment: null,
            Ct);
        Assert.Equal(0, exitCode);
        var dockerRun = Assert.Single(runnerCalls, static c => c.File == "docker" && c.Args.Contains("run"));
        Assert.Contains("--runtime=io.containerd.kata.v2", dockerRun.Args);
        Assert.Contains("--network=none", dockerRun.Args);
        Assert.Contains("--cap-drop=ALL", dockerRun.Args);
    }

    [Fact]
    public void SovereignCiNftablesFirewall_GeneratesStrictCipodToEgress3128Ruleset()
    {
        var ruleset = SovereignCiNftablesFirewall.GenerateRuleset();
        Assert.Contains("table inet intochat_ci", ruleset, StringComparison.Ordinal);
        Assert.Contains("iifname \"cipod-*\" ip daddr 10.203.0.1 tcp dport 3128 accept", ruleset, StringComparison.Ordinal);
        Assert.Contains("10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 127.0.0.0/8, 169.254.0.0/16, 100.64.0.0/10", ruleset, StringComparison.Ordinal);
        Assert.Contains("iifname \"cipod-*\" drop", ruleset, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CiRunnerControlClient_SchedulePolicy_And_CiRunnerNeuron_LifecycleAndSignals()
    {
        var pausedWire = false;
        var activePod = true;
        string? capturedAuth = null;

        var handler = new StubHttpMessageHandler(req =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            var path = req.RequestUri!.PathAndQuery;
            if (path == "/v2/pause")
            {
                pausedWire = true;
            }
            else if (path == "/v2/resume")
            {
                pausedWire = false;
            }
            else if (path.StartsWith("/v2/logs", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("Step 1/3: Building...\nStep 3/3: Passed!", Encoding.UTF8, "text/plain"),
                };
            }

            var podSection = activePod
                ? """
                  [{"pod_id":"cipod-little-01","tier":"little","state":"running_job","repository":"hanzhad/intochat","workflow_job_name":"build-and-test","run_id":991,"inner_docker_active":true}]
                  """
                : "[]";
            var json = $$"""
                {
                  "schema_version": 2,
                  "paused": {{(pausedWire ? "true" : "false")}},
                  "token_unlocked": false,
                  "isolation_backend": "kata",
                  "cache_bytes": 1073741824,
                  "memory_available_mib": 16384,
                  "load_average_1m": 1.25,
                  "repositories": ["hanzhad/intochat"],
                  "tiers": [
                    {"tier": "little", "configured_slots": 2, "active_pods": {{(activePod ? 1 : 0)}}, "queued_jobs": 0, "memory_limit_mib": 4096},
                    {"tier": "big", "configured_slots": 1, "active_pods": 0, "queued_jobs": 1, "memory_limit_mib": 12288},
                    {"tier": "mega", "configured_slots": 1, "active_pods": 0, "queued_jobs": 0, "memory_limit_mib": 24576}
                  ],
                  "pods": {{podSection}}
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var fakeRunner = new FakeProcessRunner((_, _) =>
            new HostProcessResult(0, """{"ok":true,"backend":"kata","docker_socket":"/var/run/docker.sock"}""", string.Empty));

        using var client = new CiRunnerControlClient(
            handler: handler,
            httpEndpoint: "http://127.0.0.1:47291",
            bearerTokenProvider: static () => "ci-secret-bearer",
            processes: fakeRunner);

        var scheduler = new LocalPriorityScheduler();
        var policy = new CiRunnerSchedulePolicy(scheduler, memoryFloorMiB: 4096, pauseDuringVoiceCall: true);

        // Policy checks: low RAM & voice call preemption
        Assert.True(policy.Evaluate(memoryAvailableMiB: 2048, currentlyPaused: false, pausedAutomatically: false).ShouldPause);
        scheduler.NotifyOwnerVoiceCallActive(true);
        Assert.True(policy.Evaluate(memoryAvailableMiB: 16384, currentlyPaused: false, pausedAutomatically: false).ShouldPause);
        scheduler.NotifyOwnerVoiceCallActive(false);
        Assert.True(policy.Evaluate(memoryAvailableMiB: 16384, currentlyPaused: true, pausedAutomatically: true).ShouldAutoResume);

        using var scope = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var receiverVault = new PinnedSecretReceiverVault();
        receiverVault.StoreSecret("ci-runners-pat", "ghp_live_token"u8);
        var pinReader = new PinVaultStatusReader(
            receiverVault,
            statusJsonReader: static _ => Task.FromResult<string?>(
                """{"version":2,"vault_exists":true,"entry_count":1,"legacy_count":0,"entries":[{"name":"ci-runners-pat","format":"pin-vault4","receiver_present":true,"tags":["ci-runners"]}]}"""));

        var services = new ServiceCollection()
            .AddSingleton(client)
            .AddSingleton(policy)
            .AddSingleton(pinReader)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<CiRunnerNeuron>();
        os.Register<EngineerScreen>();
        os.Register<AspireApp>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));
        var pool = os.Brain.Get<ICiRunnerPool>(ICiRunnerPool.DefaultKey);

        var status = await pool.Status(Ct);
        Assert.Equal("Bearer ci-secret-bearer", capturedAuth);
        Assert.True(status.DaemonReachable);
        Assert.False(status.Paused);
        Assert.True(status.TokenUnlockedInRam);
        Assert.Equal("kata", status.IsolationBackend);
        Assert.Equal(3, status.Tiers.Length);
        Assert.Single(status.Pods);

        var logs = await pool.ReadJobLogs("cipod-little-01", 50, Ct);
        Assert.Contains("Step 3/3: Passed!", logs, StringComparison.Ordinal);

        var doctor = await pool.DoctorJson(Ct);
        Assert.Contains("\"ok\":true", doctor, StringComparison.Ordinal);

        var pausedSnap = await pool.Pause("maintenance", Ct);
        Assert.True(pausedSnap.Paused);

        var resumedSnap = await pool.Resume(Ct);
        Assert.False(resumedSnap.Paused);

        // Complete active pod and re-poll Status so CiJobCompleted fires cleanly
        activePod = false;
        var idleSnap = await pool.Status(Ct);
        Assert.Empty(idleSnap.Pods);

        // Verify EngineerScreen QA mode surfaces CI Runner Pool tiers and controls
        var engineer = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.engineer", "ci-test"));
        _ = await engineer.Open();
        await engineer.Dispatch(new Command(".", "swe.engineer.set-mode", System.Text.Json.JsonSerializer.SerializeToElement(new SetEngineerMode(EngineerMode.Qa))));
        await os.Idle();
        var engWire = (await engineer.Read())!.View.GetRawText();
        Assert.Contains("Self-Hosted CI Runner Pool", engWire, StringComparison.Ordinal);
        Assert.Contains("little 0/2", engWire, StringComparison.Ordinal);
        Assert.Contains("pin-vault unlocked", engWire, StringComparison.Ordinal);

        // Verify AspireApp Observatory surfaces ci_runners status
        var aspire = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.aspire", "ci-obs"));
        _ = await aspire.Open();
        await aspire.Request(new AspireRefreshObservatory());
        await os.Idle();
        var aspireWire = (await aspire.Read())!.View.GetRawText();
        Assert.Contains("ci_runners:", aspireWire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CiRunnerHosting_UsesRealGhcrOrchestratorEgressAndRunnerImagesAndDaemonArgs()
    {
        Assert.Equal("ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator", CiRunnerHosting.DefaultImage);
        Assert.Equal("ghcr.io/hanzhad/self-hosted-ci-runners/egress", CiRunnerHosting.DefaultEgressImage);
        Assert.Equal("ghcr.io/hanzhad/self-hosted-ci-runners/runner", CiRunnerHosting.DefaultRunnerImage);

        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var resourceBuilder = builder.AddSelfHostedCiRunners(o =>
        {
            o.Tag = "v1.1.0";
            o.HttpPort = 47291;
        });

        var container = resourceBuilder.Resource;
        var image = Assert.Single(container.Annotations.OfType<ContainerImageAnnotation>());
        Assert.Equal("ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator", image.Image);
        Assert.Equal("v1.1.0", image.Tag);
        Assert.Single(container.Annotations.OfType<ExplicitStartupAnnotation>());

        var argObjects = new List<object>();
        var argsCtx = new CommandLineArgsCallbackContext(argObjects, container, Ct);
        foreach (var cb in container.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
        {
            await cb.Callback(argsCtx);
        }
        Assert.Equal(["daemon", "--addr", "0.0.0.0:47291"], argObjects.Select(static x => x?.ToString() ?? string.Empty).ToArray());

        var env = new Dictionary<string, object>(StringComparer.Ordinal);
        var envCtx = new EnvironmentCallbackContext(builder.ExecutionContext, container, env, Ct);
        foreach (var cb in container.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await cb.Callback(envCtx);
        }
        Assert.Equal("ghcr.io/hanzhad/self-hosted-ci-runners/runner:v1.1.0", env["CI_RUNNER_IMAGE"]?.ToString());
        Assert.Equal("ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator:v1.1.0", env["CI_ORCHESTRATOR_IMAGE"]?.ToString());
        Assert.Equal(CiRunnerControlClient.DefaultSocketPath, env["CI_RUNNERS_SOCKET"]?.ToString());

        var runtimeArgs = new List<object>();
        var runtimeArgsCtx = new ContainerRuntimeArgsCallbackContext(runtimeArgs, Ct);
        foreach (var cb in container.Annotations.OfType<ContainerRuntimeArgsCallbackAnnotation>())
        {
            await cb.Callback(runtimeArgsCtx);
        }

        var renderedRuntimeArgs = runtimeArgs.Select(static x => x?.ToString() ?? string.Empty).ToArray();
        Assert.Contains("--tmpfs", renderedRuntimeArgs);
        Assert.Contains("/run/ci-runners:rw,noexec,nosuid,nodev,mode=0755,uid=65532,gid=65532", renderedRuntimeArgs);
    }

    [Fact]
    public async Task CompanionToolchainBootstrap_VerifiesPinnedSha256_FailsClosedOnTamper_And_ExtractsArchives()
    {
        // 1. Pinned asset table verification across win-x64, osx-arm64, linux-x64, linux-arm64
        var winAssets = CompanionToolchainBootstrap.GetPinnedAssets("win-x64");
        var winPinVault = Assert.Single(winAssets, static a => a.ToolId == "pin-vault");
        Assert.Equal("3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7", winPinVault.ExpectedSha256);
        Assert.Equal(CompanionArchiveKind.Zip, winPinVault.ArchiveKind);

        var macAssets = CompanionToolchainBootstrap.GetPinnedAssets("osx-arm64");
        Assert.Equal("56e9d69f615675006577546ef76c3862e18bcf444f4373fa87201d37a53f5f2f", macAssets.Single(static a => a.ToolId == "pin-vault").ExpectedSha256);
        Assert.Equal("07bfd8f8d618797fe88050898e3db4c58265f52df7975c1a12c561e1508be5ad", macAssets.Single(static a => a.ToolId == "self-hosted-ci-runners").ExpectedSha256);

        var linuxX64Assets = CompanionToolchainBootstrap.GetPinnedAssets("linux-x64");
        Assert.Equal("bec47265ca7d84c6ef7cb6f3fb6c8f95062ae27dcc00cdcfd79acd1c8a44f628", linuxX64Assets.Single(static a => a.ToolId == "pin-vault").ExpectedSha256);
        Assert.Equal("191aab7cda441238f476141728d350e5c840b118858268b1faa265e5fb92c368", linuxX64Assets.Single(static a => a.ToolId == "self-hosted-ci-runners").ExpectedSha256);

        var linuxArm64Assets = CompanionToolchainBootstrap.GetPinnedAssets("linux-arm64");
        Assert.Equal("299fa399d1548017b8262243ad4a074ebf5ba7d758020180a227c3c7e59f5efd", linuxArm64Assets.Single(static a => a.ToolId == "pin-vault").ExpectedSha256);
        Assert.Equal("bdd079a86e8166e809ecc1636744ccdbc4eda27823e04af9c0a8b2aed9e614d5", linuxArm64Assets.Single(static a => a.ToolId == "self-hosted-ci-runners").ExpectedSha256);

        var sums = CompanionToolchainBootstrap.ParseSha256Sums(
            "3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7  pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip\n" +
            "191aab7cda441238f476141728d350e5c840b118858268b1faa265e5fb92c368 *ci-runners-linux-amd64\n");
        Assert.Equal("3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7", sums["pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip"]);
        Assert.Equal("191aab7cda441238f476141728d350e5c840b118858268b1faa265e5fb92c368", sums["ci-runners-linux-amd64"]);

        var temp = Directory.CreateTempSubdirectory("intochat-companion-facts-");
        try
        {
            // 2. Tampered digest must fail closed and delete temporary payload
            var tamperedFile = Path.Combine(temp.FullName, "tampered.bin");
            await File.WriteAllBytesAsync(tamperedFile, "corrupted-payload"u8.ToArray(), Ct);
            Assert.Throws<InvalidOperationException>(() =>
                CompanionToolchainBootstrap.VerifySha256OrDeleteAndThrow(
                    tamperedFile,
                    "0000000000000000000000000000000000000000000000000000000000000000",
                    "tampered.bin"));
            Assert.False(File.Exists(tamperedFile));

            // 3. Zip extraction verification (pin-vault.exe + pin-vault-gui.exe)
            var zipBytes = BuildZipBytes(
                ("pin-vault-v2.1.0/pin-vault.exe", "MZ-pin-vault"u8.ToArray()),
                ("pin-vault-v2.1.0/pin-vault-gui.exe", "MZ-pin-vault-gui"u8.ToArray()));
            var zipSha = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
            var zipAsset = new CompanionAssetDescriptor(
                ToolId: "pin-vault",
                Version: "v2.1.0",
                Rid: "win-x64",
                AssetFileName: "pin-vault-win.zip",
                DownloadUrl: "https://example.test/pin-vault-win.zip",
                ExpectedSha256: zipSha,
                ArchiveKind: CompanionArchiveKind.Zip,
                ExtractedBinaryNames: ["pin-vault.exe", "pin-vault-gui.exe"]);

            // 4. Tar.Gz extraction verification (pin-vault + pin-vault-gui)
            var tarGzBytes = await BuildTarGzBytesAsync(
                [
                    ("pin-vault-v2.1.0/pin-vault", "ELF-pin-vault"u8.ToArray()),
                    ("pin-vault-v2.1.0/pin-vault-gui", "ELF-pin-vault-gui"u8.ToArray()),
                ],
                Ct);
            var tarSha = Convert.ToHexStringLower(SHA256.HashData(tarGzBytes));
            var tarAsset = new CompanionAssetDescriptor(
                ToolId: "pin-vault",
                Version: "v2.1.0",
                Rid: "linux-x64",
                AssetFileName: "pin-vault-linux.tar.gz",
                DownloadUrl: "https://example.test/pin-vault-linux.tar.gz",
                ExpectedSha256: tarSha,
                ArchiveKind: CompanionArchiveKind.TarGz,
                ExtractedBinaryNames: ["pin-vault", "pin-vault-gui"]);

            using var stubHttp = new HttpClient(new StubHttpMessageHandler(req =>
            {
                var url = req.RequestUri!.ToString();
                if (url == zipAsset.DownloadUrl)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
                }

                if (url == tarAsset.DownloadUrl)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tarGzBytes) };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            var winStage = Path.Combine(temp.FullName, "stage-win");
            var extractedWin = await CompanionToolchainBootstrap.DownloadVerifyAndStageAssetAsync(stubHttp, zipAsset, winStage, Ct);
            Assert.Equal(2, extractedWin.Length);
            Assert.Equal("MZ-pin-vault", await File.ReadAllTextAsync(Path.Combine(winStage, "pin-vault.exe"), Ct));
            Assert.Equal("MZ-pin-vault-gui", await File.ReadAllTextAsync(Path.Combine(winStage, "pin-vault-gui.exe"), Ct));

            var linuxStage = Path.Combine(temp.FullName, "stage-linux");
            var extractedLinux = await CompanionToolchainBootstrap.DownloadVerifyAndStageAssetAsync(stubHttp, tarAsset, linuxStage, Ct);
            Assert.Equal(2, extractedLinux.Length);
            Assert.Equal("ELF-pin-vault", await File.ReadAllTextAsync(Path.Combine(linuxStage, "pin-vault"), Ct));
            Assert.Equal("ELF-pin-vault-gui", await File.ReadAllTextAsync(Path.Combine(linuxStage, "pin-vault-gui"), Ct));

            // 5. PinVaultBinaryResolver resolves repo-staged artifacts/runtime-bin/<rid>/<exe>
            var fakeRepo = Path.Combine(temp.FullName, "repo");
            Directory.CreateDirectory(fakeRepo);
            await File.WriteAllTextAsync(Path.Combine(fakeRepo, "Intochat.OS.slnx"), "<Solution />", Ct);
            var winRepoBin = Path.Combine(fakeRepo, "artifacts", "runtime-bin", "win-x64");
            Directory.CreateDirectory(winRepoBin);
            var stagedCmd = Path.Combine(winRepoBin, "ci-runners.cmd");
            await File.WriteAllTextAsync(stagedCmd, CompanionToolchainBootstrap.BuildWindowsCiRunnersWrapperCmd(), Ct);

            var winCiCandidates = PinVaultBinaryResolver.GetCandidatePaths(
                "ci-runners",
                isWindows: true,
                isMacOs: false,
                appBaseDirectory: Path.Combine(fakeRepo, "artifacts", "bin", "AppHost"));
            Assert.Contains(stagedCmd, winCiCandidates);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void SelfHostedCiDogfoodWorkflows_And_EngCiRunnersConfigs_WireLittleBigMegaSlotsAndGhcrImages()
    {
        var repoRoot = DistributionOptions.FindRepoRoot();

        var ciYaml = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "ci.yaml"));
        var dotnetYaml = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "_ci-dotnet.yaml"));
        var flutterYaml = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "_ci-flutter.yaml"));
        var sovereignYaml = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "_ci-sovereign-os.yaml"));

        Assert.Contains("INTOCHAT_SELF_HOSTED_CI", ciYaml, StringComparison.Ordinal);
        Assert.Contains("use_self_hosted", ciYaml, StringComparison.Ordinal);
        Assert.Contains("[\"self-hosted\", \"Linux\", \"X64\", \"little\"]", ciYaml, StringComparison.Ordinal);
        Assert.Contains("\"ubuntu-latest\"", ciYaml, StringComparison.Ordinal);

        Assert.Contains("[\"self-hosted\", \"Linux\", \"X64\", \"little\"]", dotnetYaml, StringComparison.Ordinal);
        Assert.Contains("[\"self-hosted\", \"Linux\", \"X64\", \"big\"]", dotnetYaml, StringComparison.Ordinal);
        Assert.Contains("\"ubuntu-latest\"", dotnetYaml, StringComparison.Ordinal);

        Assert.Contains("[\"self-hosted\", \"Linux\", \"X64\", \"little\"]", flutterYaml, StringComparison.Ordinal);
        Assert.Contains("\"ubuntu-latest\"", flutterYaml, StringComparison.Ordinal);

        Assert.Contains("[\"self-hosted\", \"Linux\", \"X64\", \"mega\"]", sovereignYaml, StringComparison.Ordinal);
        Assert.Contains("\"ubuntu-24.04\"", sovereignYaml, StringComparison.Ordinal);

        var configYamlPath = Path.Combine(repoRoot, "eng", "ci-runners", "config.yaml");
        var composeYamlPath = Path.Combine(repoRoot, "eng", "ci-runners", "docker-compose.intochat.yml");
        Assert.True(File.Exists(configYamlPath));
        Assert.True(File.Exists(composeYamlPath));

        var configYaml = File.ReadAllText(configYamlPath);
        Assert.Contains("memory_floor_mib: 2048", configYaml, StringComparison.Ordinal);
        Assert.Contains("little:", configYaml, StringComparison.Ordinal);
        Assert.Contains("big:", configYaml, StringComparison.Ordinal);
        Assert.Contains("mega:", configYaml, StringComparison.Ordinal);
        Assert.Contains("pin-vault", configYaml, StringComparison.Ordinal);

        var composeYaml = File.ReadAllText(composeYamlPath);
        Assert.Contains("ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator", composeYaml, StringComparison.Ordinal);
        Assert.Contains("ghcr.io/hanzhad/self-hosted-ci-runners/egress", composeYaml, StringComparison.Ordinal);
        Assert.Contains("ghcr.io/hanzhad/self-hosted-ci-runners/runner", composeYaml, StringComparison.Ordinal);
        Assert.Contains("/run/ci-runners:rw,noexec,nosuid,nodev,mode=0755", composeYaml, StringComparison.Ordinal);
    }

    private static byte[] BuildZipBytes(params (string EntryName, byte[] Payload)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, payload) in entries)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var es = entry.Open();
                es.Write(payload);
            }
        }

        return ms.ToArray();
    }

    private static async Task<byte[]> BuildTarGzBytesAsync((string EntryName, byte[] Payload)[] entries, CancellationToken ct)
    {
        await using var ms = new MemoryStream();
        await using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        await using (var tar = new TarWriter(gz, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, payload) in entries)
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream(payload, writable: false),
                };
                await tar.WriteEntryAsync(entry, ct);
            }
        }

        return ms.ToArray();
    }

    private sealed class FakeProcessRunner(Func<string, string[], HostProcessResult> handler) : IProcessRunner
    {
        public Task<HostProcessResult> RunAsync(
            string file,
            string[] args,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment,
            CancellationToken ct)
            => Task.FromResult(handler(file, args));

        public int Detach(string file, string[] args, string workingDirectory)
        {
            _ = handler(file, args);
            return 4242;
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}

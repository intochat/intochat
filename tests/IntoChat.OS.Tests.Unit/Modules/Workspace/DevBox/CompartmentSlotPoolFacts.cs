using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.DevBox;

public sealed class CompartmentSlotPoolFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DevContainerSlotPoolClient_EnforcesBrainHolderSealsLeaseAcrossRestartAndSupportsFullLifecycle()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"intochat-slot-home-{Guid.NewGuid():N}");
        try
        {
            var transport = new FakeOrchestratorTransport();
            var sealer = new StubSecretSealer();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Home"] = tempHome })
                .Build();

            using (var client = new DevContainerSlotPoolClient(config, sealer, transport: transport))
            {
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    client.AcquireAsync("user/alice", "intochat", ct: Ct));
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    client.AcquireAsync("brain/", "intochat", ct: Ct));

                var lease = await client.AcquireAsync("brain/coder-1", "intochat", branchName: "feat/slot-routing", ct: Ct);
                Assert.Equal("slot-01", lease.SlotId);
                Assert.Equal("brain/coder-1", lease.Holder);
                Assert.Equal(CompartmentSlotState.Active, lease.State);

                // Post-acquire branch checkout ran inside the slot via exec with the hidden lease_token.
                Assert.Contains(transport.RecordedCalls, static c => c.Method == "exec");

                // Raw lease token MUST NOT appear in CompartmentSlotLease serialization.
                var leaseJson = JsonSerializer.Serialize(lease);
                Assert.DoesNotContain("secret-lease-token-999", leaseJson, StringComparison.Ordinal);

                // Exec redacts accidental token echoes and hides token from callers.
                var execRes = await client.ExecAsync("brain/coder-1", "slot-01", ["echo", "build"], ct: Ct);
                Assert.True(execRes.Ok);
                Assert.DoesNotContain("secret-lease-token-999", execRes.Stdout, StringComparison.Ordinal);
                Assert.Contains("[REDACTED]", execRes.Stdout, StringComparison.Ordinal);

                // @main --ro file read via fs slotfs.
                var mainContent = await client.ReadReadOnlyMainFileAsync("intochat", "CLAUDE.md", 1, 20, Ct);
                Assert.Equal("# Intochat Main RO", mainContent);

                // Park and operator pool snapshot.
                var parked = await client.ParkAsync("brain/coder-1", "slot-01", Ct);
                Assert.Equal(CompartmentSlotState.Parked, parked.State);

                var pool = await client.GetPoolSnapshotAsync(ct: Ct);
                Assert.True(pool.Connected);
                Assert.Equal(1, pool.ActiveSlots + pool.ParkedSlots);
                Assert.Equal("slot-01", Assert.Single(pool.Slots).SlotId);
            }

            // Simulate kernel rolling restart: new DevContainerSlotPoolClient recovers sealed lease_token without re-acquiring!
            using var restartedClient = new DevContainerSlotPoolClient(config, sealer, transport: transport);
            var execAfterRoll = await restartedClient.ExecAsync("brain/coder-1", "slot-01", ["dotnet", "--version"], ct: Ct);
            Assert.True(execAfterRoll.Ok);
            await restartedClient.ReleaseAsync("brain/coder-1", "slot-01", Ct);
            Assert.False(restartedClient.HasStoredLeaseToken("brain/coder-1", "slot-01"));
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    [Fact]
    public void TransportSelection_SupportsNamedPipeTcpBridgeAndWindowsDockerExecFallback()
    {
        var pipeCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:DevContainers:NamedPipe"] = "intochat-orch" })
            .Build();
        Assert.IsType<NamedPipeOrchestratorTransport>(DevContainerSlotPoolClient.CreateDefaultTransport(pipeCfg, null));

        var tcpCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:DevContainers:TcpBridge"] = "127.0.0.1:4321" })
            .Build();
        Assert.IsType<TcpOrchestratorTransport>(DevContainerSlotPoolClient.CreateDefaultTransport(tcpCfg, null));

        if (OperatingSystem.IsWindows())
        {
            var winCfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:DevContainers:SocketPath"] = @"C:\nonexistent\orchestrator.sock" })
                .Build();
            Assert.IsType<DockerExecOrchestratorTransport>(DevContainerSlotPoolClient.CreateDefaultTransport(winCfg, new NullProcessRunner()));
        }
    }

    [Fact]
    public async Task UnixSocketOrchestratorTransport_RoundTripsNdjsonOverRealDomainSocket()
    {
        var sockPath = Path.Combine(Path.GetTempPath(), $"orch-{Guid.NewGuid():N}.sock");
        try
        {
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(sockPath));
            listener.Listen(2);

            var serverTask = Task.Run(async () =>
            {
                using var conn = await listener.AcceptAsync(Ct);
                await using var stream = new NetworkStream(conn, ownsSocket: false);
                using var reader = new StreamReader(stream, new UTF8Encoding(false), leaveOpen: true);
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync(Ct);
                Assert.NotNull(line);
                using var doc = JsonDocument.Parse(line!);
                var reqId = doc.RootElement.GetProperty("request_id").GetString();
                await writer.WriteLineAsync($$$"""{"ok":true,"request_id":"{{{reqId}}}","payload":{"protocol_version":"v1","paused":false,"active_count":0,"ram":{"pool_limit_bytes":4096,"pool_used_bytes":0,"memory_high_bytes":3072,"admitted_peak_bytes":0},"waiting_count":0,"slots":[]}}""");
            }, Ct);

            var transport = new UnixSocketOrchestratorTransport(sockPath);
            using var client = new DevContainerSlotPoolClient(transport: transport);
            var snapshot = await client.GetPoolSnapshotAsync(ct: Ct);
            await serverTask;

            Assert.True(snapshot.Connected);
            Assert.Equal(4096, snapshot.PoolRamLimitBytes);
        }
        finally
        {
            if (File.Exists(sockPath))
            {
                File.Delete(sockPath);
            }
        }
    }

    [Fact]
    public async Task DevBoxBackendRouter_And_InoWorkbenchNeuron_RouteMainRoSlotWritesAndAutoParkOnIdle()
    {
        var transport = new FakeOrchestratorTransport();
        var client = new DevContainerSlotPoolClient(new ConfigurationBuilder().Build(), new StubSecretSealer(), transport: transport);
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 4, 0, 0, TimeSpan.Zero));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:DevContainers:IdleParkSeconds"] = "60",
                ["IntoChatOS:DevContainers:DefaultPlacement"] = nameof(DevBoxPlacementKind.OrchestratedSlot),
                ["IntoChatOS:DevContainers:DefaultProject"] = "intochat",
            })
            .Build();
        var idleTracker = new OrchestratedSlotIdleTracker(client, config, fakeClock);

        var services = new ServiceCollection();
        DevBoxModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        services.RemoveAll<ICompartmentSlotPool>();
        services.RemoveAll<IOrchestratorSlotOperations>();
        services.RemoveAll<OrchestratedSlotIdleTracker>();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<ICompartmentSlotPool>(client);
        services.AddSingleton<IOrchestratorSlotOperations>(client);
        services.AddSingleton(idleTracker);
        var sp = services.BuildServiceProvider();

        var router = sp.GetRequiredService<DevBoxBackendRouter>();
        var brainId = new BrainId("slot-agent");
        var placement = await router.ResolveInitialPlacementAsync(
            brainId,
            new DevBoxSpec(PreferredPlacement: DevBoxPlacementKind.OrchestratedSlot, RepoSlugOrUrl: "intochat"),
            Ct);
        Assert.Equal(DevBoxPlacementKind.OrchestratedSlot, placement.Kind);
        Assert.True(await router.IsPlacementReachableAsync(brainId, placement, Ct));

        // @main --ro read does NOT acquire a CoW slot.
        var mainRead = await router.DispatchAsync(
            brainId,
            placement,
            new DevBoxAgentRequest("j1", brainId.Value, "main", "read-file", RelativePath: "CLAUDE.md"),
            Ct);
        Assert.True(mainRead.Ok);
        Assert.Equal("# Intochat Main RO", mainRead.Content);
        Assert.DoesNotContain(transport.RecordedCalls, static c => c.Method == "acquire");

        // Write and exec acquire CoW slot and write via slotfs.
        var writeResp = await router.DispatchAsync(
            brainId,
            placement,
            new DevBoxAgentRequest("j2", brainId.Value, "main", "write-file", RelativePath: "src/App.cs", Content: "// slot edit"),
            Ct);
        Assert.True(writeResp.Ok);
        Assert.Contains(transport.RecordedCalls, static c => c.Method == "acquire");

        // Idle timeout -> auto-park.
        fakeClock.Advance(TimeSpan.FromSeconds(61));
        var parkedCount = await idleTracker.SweepIdleSlotsAsync(Ct);
        Assert.Equal(1, parkedCount);
        Assert.Contains(transport.RecordedCalls, static c => c.Method == "park");

        // Next exec resumes transparently from Parked state!
        var execResp = await router.DispatchAsync(
            brainId,
            placement,
            new DevBoxAgentRequest("j3", brainId.Value, "main", "exec", Executable: "dotnet", Args: ["--info"]),
            Ct);
        Assert.True(execResp.Ok);
        Assert.Contains(transport.RecordedCalls, static c => c.Method == "resume");

        // Verify InoWorkbenchNeuron orchestrated slot lifecycle end-to-end.
        await using var testOs = TestOS.Local(options =>
        {
            options.DefaultBrain = brainId;
            options.Services = sp;
        });
        testOs.Register(typeof(DevBoxModule).Assembly);

        using (testOs.Edge.Enter(testOs.Edge.Person("owner", "owner", brainId)))
        {
            var workbench = testOs.Brain.Get<IInoWorkbench>("default");
            var mainDoc = await workbench.ReadFile("CLAUDE.md", ct: Ct);
            Assert.Equal("# Intochat Main RO", mainDoc);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                workbench.RunCommand("dotnet", ["--info"], ct: Ct));

            var wt = await workbench.PrepareWorktree("implement-slot", ct: Ct);
            Assert.Equal("slot-01", wt.WorktreeId);

            await workbench.WriteFile("src/Feature.cs", "class Feature {}", wt.WorktreeId, Ct);
            var readBack = await workbench.ReadFile("src/Feature.cs", wt.WorktreeId, Ct);
            Assert.Equal("class Feature {}", readBack);

            var cmdRes = await workbench.RunCommand("dotnet", ["build"], worktreeId: wt.WorktreeId, ct: Ct);
            Assert.Equal(0, cmdRes.ExitCode);

            var commitRes = await workbench.CommitAndPushWorktree(wt.WorktreeId, "feat: slot commit", pushToRemote: false, ct: Ct);
            Assert.True(commitRes.Succeeded, commitRes.Detail);
            Assert.Equal("deadbeef1234", commitRes.CommitSha);

            Assert.True(await workbench.CleanupWorktree(wt.WorktreeId, Ct));
        }
    }

    [Fact]
    public async Task SlotProxyAuthBridge_ResolvesPinVaultUnlocksGitProxyAndInjectsOutboundApiTokensOnly()
    {
        var transport = new FakeOrchestratorTransport();
        var client = new DevContainerSlotPoolClient(transport: transport);
        var pinVault = new FakePinCredentialVault(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["github-pat"] = "ghp_super_secret_vault_token_1234",
            ["openrouter-api-key"] = "sk-or-secret-9988",
        });

        HttpRequestMessage? capturedUpstreamRequest = null;
        var stubUpstream = new HttpMessageInvoker(new StubHttpHandler(req =>
        {
            capturedUpstreamRequest = req;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"ok"}""", Encoding.UTF8, "application/json"),
            };
        }));

        await using var bridge = new SlotProxyAuthBridge(
            [pinVault],
            orchestratorOps: client,
            upstreamClientFactory: () => stubUpstream);

        var unlockResp = await bridge.UnlockGitProxyAsync(
            key: "origin",
            project: "intochat",
            secretRef: new VaultSecretRef("pinvault://github-pat"),
            kind: "forge",
            ct: Ct);
        Assert.Equal("origin", unlockResp.Key);
        Assert.Equal("ghp_super_secret_vault_token_1234", transport.LastAuthUnlockToken);

        var proxyUrl = await bridge.StartProxyAsync(port: 0, bindHost: "127.0.0.1", ct: Ct);
        using var slotHttpClient = new HttpClient();

        // Unauthenticated requests without a valid issued slot token MUST be rejected.
        using (var unauthReq = new HttpRequestMessage(HttpMethod.Post, $"{proxyUrl}/proxy/openrouter.ai/api/v1/chat/completions")
        {
            Content = new StringContent("""{"model":"deepseek"}""", Encoding.UTF8, "application/json"),
        })
        {
            using var unauthResp = await slotHttpClient.SendAsync(unauthReq, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);
        }

        var slotProxyToken = bridge.IssueSlotProxyToken("slot-01");

        // Spoofed client Authorization header MUST be stripped and replaced with PinVault secret on outbound TLS leg.
        using (var apiReq = new HttpRequestMessage(HttpMethod.Post, $"{proxyUrl}/proxy/openrouter.ai/api/v1/chat/completions")
        {
            Content = new StringContent("""{"model":"deepseek"}""", Encoding.UTF8, "application/json"),
        })
        {
            apiReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, slotProxyToken);
            apiReq.Headers.TryAddWithoutValidation("Authorization", "Bearer spoofed-in-slot-token");
            using var apiResp = await slotHttpClient.SendAsync(apiReq, Ct);
            Assert.Equal(HttpStatusCode.OK, apiResp.StatusCode);
        }

        Assert.NotNull(capturedUpstreamRequest);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", capturedUpstreamRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer sk-or-secret-9988", capturedUpstreamRequest.Headers.Authorization?.ToString());
        Assert.False(capturedUpstreamRequest.Headers.Contains(SlotProxyAuthBridge.SlotTokenHeader));

        // Non-allowlisted target host is blocked with 403 even with a valid slot token.
        using (var evilReq = new HttpRequestMessage(HttpMethod.Get, $"{proxyUrl}/proxy/evil.example/steal"))
        {
            evilReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, slotProxyToken);
            using var evilResp = await slotHttpClient.SendAsync(evilReq, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, evilResp.StatusCode);
        }

        // Revoking slot token immediately denies subsequent proxy requests.
        Assert.True(bridge.RevokeSlotProxyToken("slot-01"));
        using (var revokedReq = new HttpRequestMessage(HttpMethod.Post, $"{proxyUrl}/proxy/openrouter.ai/api/v1/chat/completions")
        {
            Content = new StringContent("""{"model":"deepseek"}""", Encoding.UTF8, "application/json"),
        })
        {
            revokedReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, slotProxyToken);
            using var revokedResp = await slotHttpClient.SendAsync(revokedReq, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedResp.StatusCode);
        }

        // Slot container env sanitizer strips all credential-bearing variables (including PinVault/MasterKey/Custody).
        var sanitized = SlotProxyAuthBridge.BuildSanitizedSlotEnvironment(new Dictionary<string, string>
        {
            ["GITHUB_TOKEN"] = "ghp_must_never_leak",
            ["OPENROUTER_API_KEY"] = "sk-or-must-never-leak",
            ["INTOCHAT_SECRET_KEY"] = "nope",
            ["PIN_VAULT_WRAP"] = "secret",
            ["INTOCHAT_MASTERKEY"] = "secret",
            ["CUSTODY_SEAL_KEY"] = "secret",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        });
        Assert.Single(sanitized);
        Assert.Equal("1", sanitized["DOTNET_CLI_TELEMETRY_OPTOUT"]);
    }

    [Fact]
    public void DockerExecOrchestratorTransport_NeverPassesLeaseTokenInArgvAndPipesNdjsonOverStdin()
    {
        var transport = new DockerExecOrchestratorTransport(
            "devcontainer-orchestrator",
            "/run/devcontainer-orchestrator/orchestrator.sock",
            new NullProcessRunner());
        var payload = JsonSerializer.SerializeToElement(
            new OrchestratorExecRequest("slot-01", "top-secret-lease-token-123", ["dotnet", "test"], "/workspaces/intochat"),
            OrchestratorIpcJsonContext.Default.OrchestratorExecRequest);

        var argv = transport.BuildCliArguments("exec", payload, out var stdinData);
        Assert.DoesNotContain(argv, static a => a.Contains("lease-token", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(argv, static a => a.Contains("top-secret-lease-token-123", StringComparison.Ordinal));
        Assert.NotNull(stdinData);
        Assert.Contains("top-secret-lease-token-123", stdinData!, StringComparison.Ordinal);
        Assert.Contains("\"method\":\"exec\"", stdinData!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EphemeralAndGymHolders_SetEphemeralAcquireAndDiscardRelease_WhileNormalDevHoldersPreserveStrictGuards()
    {
        var transport = new FakeOrchestratorTransport();
        using var client = new DevContainerSlotPoolClient(transport: transport);

        // Gym & ephemeral holders enable ephemeral acquire and discard release (and CLI flags on DockerExec transport).
        _ = await client.AcquireAsync("brain/owner/gym-0", "intochat", ct: Ct);
        await client.ReleaseAsync("brain/owner/gym-0", "slot-01", Ct);

        _ = await client.AcquireAsync("brain/owner/ephemeral-eval", "intochat", ct: Ct);
        await client.ReleaseAsync("brain/owner/ephemeral-eval", "slot-01", Ct);

        // Regular dev holders keep ephemeral: false / discard: false (ERR_UNDELIVERED_COMMITS guard intact).
        _ = await client.AcquireAsync("brain/owner/dev-1", "intochat", ct: Ct);
        await client.ReleaseAsync("brain/owner/dev-1", "slot-01", Ct);

        var acquires = transport.RecordedCalls.Where(static c => c.Method == "acquire").ToArray();
        var releases = transport.RecordedCalls.Where(static c => c.Method == "release").ToArray();
        Assert.Equal(3, acquires.Length);
        Assert.Equal(3, releases.Length);

        Assert.True(acquires[0].Payload!.Value.GetProperty("ephemeral").GetBoolean());
        Assert.True(releases[0].Payload!.Value.GetProperty("discard").GetBoolean());
        Assert.True(acquires[1].Payload!.Value.GetProperty("ephemeral").GetBoolean());
        Assert.True(releases[1].Payload!.Value.GetProperty("discard").GetBoolean());
        Assert.False(acquires[2].Payload!.Value.GetProperty("ephemeral").GetBoolean());
        Assert.False(releases[2].Payload!.Value.GetProperty("discard").GetBoolean());

        var dockerTransport = new DockerExecOrchestratorTransport(
            "devcontainer-orchestrator",
            "/run/devcontainer-orchestrator/orchestrator.sock",
            new NullProcessRunner());
        Assert.Contains("--ephemeral", dockerTransport.BuildCliArguments("acquire", acquires[0].Payload, out _));
        Assert.Contains("--discard", dockerTransport.BuildCliArguments("release", releases[0].Payload, out _));
        Assert.DoesNotContain("--ephemeral", dockerTransport.BuildCliArguments("acquire", acquires[2].Payload, out _));
        Assert.DoesNotContain("--discard", dockerTransport.BuildCliArguments("release", releases[2].Payload, out _));
    }

    [Fact]
    public void HardenedDevContainerManifest_RemovesBindMountsAndEnforcesCowAndInternalNetwork()
    {
        var repoRoot = FindRepoRoot();
        var devcontainerJson = File.ReadAllText(Path.Combine(repoRoot, ".devcontainer", "devcontainer.json"));
        var composeYml = File.ReadAllText(Path.Combine(repoRoot, ".devcontainer", "docker-compose.slot.yml"));

        Assert.DoesNotContain("type=bind", devcontainerJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/workspaces/intochat", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("intochat-nuget-cache", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("intochat-pub-cache", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("--cap-drop=ALL", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("api.nuget.org", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("storage.googleapis.com", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("pub.dev", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("learn.microsoft.com", devcontainerJson, StringComparison.Ordinal);
        Assert.Contains("github.com", devcontainerJson, StringComparison.Ordinal);

        Assert.Contains("no-new-privileges:true", composeYml, StringComparison.Ordinal);
        Assert.Contains("- ALL", composeYml, StringComparison.Ordinal);
        Assert.Contains("internal: true", composeYml, StringComparison.Ordinal);
        Assert.Contains("intochat-nuget-cache", composeYml, StringComparison.Ordinal);
        Assert.Contains("intochat-pub-cache", composeYml, StringComparison.Ordinal);
        Assert.DoesNotContain("..:/", composeYml, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Intochat.OS.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate Intochat.OS.slnx above test base directory.");
    }

    private sealed class StubSecretSealer : ISecretSealer
    {
        public SealedSecret Seal(string name, string plaintext)
            => new()
            {
                KeyId = "test-key-1",
                Cipher = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{name}|{plaintext}")),
            };

        public string Open(SealedSecret secret)
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(secret.Cipher));
            var sep = decoded.IndexOf('|');
            return sep >= 0 ? decoded[(sep + 1)..] : decoded;
        }
    }

    private sealed class FakePinCredentialVault(IReadOnlyDictionary<string, string> secrets) : ICredentialVault
    {
        public CredentialVaultProvider Provider => CredentialVaultProvider.PinVault;

        public ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken ct = default)
        {
            if (reference.TryParsePinVault(out var name) && secrets.TryGetValue(name, out var value))
            {
                return ValueTask.FromResult<string?>(value);
            }

            return ValueTask.FromResult<string?>(null);
        }

        public ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<VaultItemSummary>>(
                [.. secrets.Keys.Select(static k => new VaultItemSummary(k, k, "pin-vault", "Secret"))]);
    }

    private sealed class NullProcessRunner : IProcessRunner
    {
        public Task<HostProcessResult> RunAsync(
            string file,
            string[] args,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment,
            CancellationToken ct)
            => Task.FromResult(new HostProcessResult(0, string.Empty, string.Empty));

        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class FakeOrchestratorTransport : IDevContainerOrchestratorTransport
    {
        private readonly Dictionary<string, string> _slotFiles = new(StringComparer.Ordinal);
        private string _slotState = "active";

        public List<(string Method, JsonElement? Payload)> RecordedCalls { get; } = [];
        public string? LastAuthUnlockToken { get; private set; }

        public Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
        {
            RecordedCalls.Add((method, payload));
            switch (method)
            {
                case "acquire":
                    _slotState = "active";
                    return Ok("""{"slot_id":"slot-01","lease_token":"secret-lease-token-999","project_key":"intochat","project_label":"intochat","holder":"brain/coder-1","state":"active","ephemeral":false,"reused":false,"workspace_paths":{"intochat":"/workspaces/intochat"}}""");

                case "exec":
                    var cmdText = payload is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty("command", out var cmd)
                        ? cmd.ToString()
                        : string.Empty;
                    var stdout = cmdText.Contains("echo", StringComparison.Ordinal)
                        ? "stdout with leaked secret-lease-token-999"
                        : cmdText.Contains("\"status\"", StringComparison.Ordinal)
                            ? "M src/Feature.cs"
                            : cmdText.Contains("rev-parse", StringComparison.Ordinal)
                                ? "deadbeef1234"
                                : cmdText.Contains("name-only", StringComparison.Ordinal)
                                    ? "src/Feature.cs"
                                    : cmdText.Contains("get-url", StringComparison.Ordinal)
                                        ? string.Empty
                                        : "ok";
                    return Ok($$"""{"slot_id":"slot-01","exit_code":0,"stdout":"{{stdout}}","stderr":"","duration_ms":12}""");

                case "fs":
                    {
                        var op = payload?.GetProperty("op").GetString();
                        var target = payload?.GetProperty("target").GetString();
                        var path = payload?.TryGetProperty("path", out var p) == true ? p.GetString() : null;
                        if (op == "read" && target == "@main")
                        {
                            return Ok("""{"target":"@main","path":"CLAUDE.md","content":"# Intochat Main RO"}""");
                        }

                        if (op == "write" && path is not null)
                        {
                            _slotFiles[path] = payload?.GetProperty("content").GetString() ?? string.Empty;
                            return Ok($$"""{"target":"{{target}}","path":"{{path}}"}""");
                        }

                        if (op == "read" && path is not null && _slotFiles.TryGetValue(path, out var written))
                        {
                            return Ok(JsonSerializer.Serialize(new OrchestratorSlotFsResponse(target!, path, Content: written), OrchestratorIpcJsonContext.Default.OrchestratorSlotFsResponse));
                        }

                        return Ok("""{"target":"@main","content":""}""");
                    }

                case "park":
                    _slotState = "parked";
                    return Ok("""{"slot_id":"slot-01","state":"parked"}""");

                case "resume":
                    _slotState = "active";
                    return Ok("""{"slot_id":"slot-01","lease_token":"secret-lease-token-999","project_key":"intochat","project_label":"intochat","holder":"brain/coder-1","state":"active","ephemeral":false,"reused":true,"workspace_paths":{"intochat":"/workspaces/intochat"}}""");

                case "release":
                    _slotState = "removed";
                    return Ok("""{"slot_id":"slot-01","state":"removed","released":true}""");

                case "operator_pool":
                    return Ok($$"""{"protocol_version":"v1","paused":false,"active_count":1,"ram":{"pool_limit_bytes":4096,"pool_used_bytes":1024,"memory_high_bytes":3072,"admitted_peak_bytes":1024},"waiting_count":0,"slots":[{"slot_id":"slot-01","project_key":"intochat","project_label":"intochat","state":"{{_slotState}}","holder":"brain/coder-1"}]}""");

                case "auth_unlock":
                    LastAuthUnlockToken = payload?.GetProperty("token").GetString();
                    return Ok("""{"key":"origin","kind":"forge","project_key":"intochat","project_label":"intochat"}""");

                default:
                    throw new InvalidOperationException($"Unexpected method {method}");
            }
        }

        private static Task<OrchestratorIpcEnvelopeResponse> Ok(string jsonPayload)
        {
            using var doc = JsonDocument.Parse(jsonPayload);
            return Task.FromResult(new OrchestratorIpcEnvelopeResponse(true, "1", null, doc.RootElement.Clone()));
        }
    }
}

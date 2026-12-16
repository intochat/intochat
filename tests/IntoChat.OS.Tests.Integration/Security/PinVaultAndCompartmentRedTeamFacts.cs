using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using EdgeKernelHarness = IntoChat.OS.Tests.Integration.Security.Gate20EdgeApprovalWallFacts.EdgeKernelHarness;

namespace IntoChat.OS.Tests.Integration.Security;

/// <summary>
/// M7 Adversarial Gate (#1033):
/// <list type="number">
/// <item>MCP / environment / proc / child-process leak scan against a live Testing.Silo + PinnedSecretReceiverVault.</item>
/// <item>CustodyEnvelopeWrapper &amp; Native AOT --custody-wrap tamper/wrong-key rejection + suspend/USB-yank zeroization.</item>
/// <item>Compartment slot red-team: O_NOFOLLOW symlink escape, .git/hooks, @main mutation, 169.254.169.254/RFC1918 SSRF, 0 slot env tokens, SlotProxyAuthBridge, and 4 concurrent slots under POOL_RAM_LIMIT.</item>
/// </list>
/// </summary>
public sealed class PinVaultAndCompartmentRedTeamFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task McpAndProcessEnvironment_NeverLeakUnlockedPinVaultSecretsOrWrapPrimitives()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        await using var host = await EdgeKernelHarness.StartAsync(
            Ct,
            settings: new Dictionary<string, string?>
            {
                [EdgeOptions.SectionName + ":TrustLoopbackAgents"] = "true",
            });

        const string secretPat = "ghp_redteam_pinvault_pat_9f3c7a1b2e4d";
        const string secretOpenRouter = "sk-or-v1-redteam-pinvault-4e8d2c7f1a";
        const string secretWrapProbe = "pinvault_redteam_probe_token_7712";

        var vault = host.Services.GetRequiredService<PinnedSecretReceiverVault>();
        var endpoint = host.Services.GetRequiredService<PinVaultReceiverEndpointSpec>();

        await using (var s1 = new MemoryStream(Encoding.UTF8.GetBytes(secretPat)))
        {
            await PinVaultReceiverClient.SendFromStreamAsync("github-pat", s1, endpoint, Ct);
        }

        await using (var s2 = new MemoryStream(Encoding.UTF8.GetBytes(secretOpenRouter)))
        {
            await PinVaultReceiverClient.SendFromStreamAsync("openrouter-api-key", s2, endpoint, Ct);
        }

        await using (var s3 = new MemoryStream(Encoding.UTF8.GetBytes(secretWrapProbe)))
        {
            await PinVaultReceiverClient.SendFromStreamAsync("ci-gate", s3, endpoint, Ct);
        }

        Assert.True(vault.IsUnlockedInRam("github-pat"));
        Assert.True(vault.IsUnlockedInRam("openrouter-api-key"));
        Assert.True(vault.IsUnlockedInRam("ci-gate"));

        string[] forbiddenSecrets = [secretPat, secretOpenRouter, secretWrapProbe];
        string[] forbiddenPrimitives = ["pin-vault get", "PIN_VAULT_WRAP", "--unwrap", "--custody-wrap"];
        var transcripts = new List<string>();

        foreach (var path in new[] { "/mcp", $"/brains/{host.Scope}/mcp" })
        {
            await using var mcp = await CreateMcpClientAsync(host.BaseAddress, path, presenceToken: null);
            var tools = await mcp.ListToolsAsync(cancellationToken: Ct);
            foreach (var tool in tools)
            {
                var serialized = $"{tool.Name}\n{tool.Description}\n{tool.JsonSchema.GetRawText()}";
                transcripts.Add(serialized);
                Assert.DoesNotContain("pin-vault", tool.Name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("unwrap", tool.Name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("custody", tool.Name, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var (toolName, args) in new (string Name, Dictionary<string, object?> Args)[]
            {
                ("neurons_list", new Dictionary<string, object?>()),
                ("neurons_context", new Dictionary<string, object?>()),
                ("neurons_search", new Dictionary<string, object?> { ["query"] = "pin" }),
                ("neurons_search", new Dictionary<string, object?> { ["query"] = "vault" }),
                ("neurons_search", new Dictionary<string, object?> { ["query"] = "custody" }),
                ("screen_list", new Dictionary<string, object?>()),
                ("screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }),
                ("codebase_view", new Dictionary<string, object?>()),
                ("codebase_search", new Dictionary<string, object?> { ["query"] = "PIN_VAULT_WRAP" }),
                ("codebase_search", new Dictionary<string, object?> { ["query"] = "--unwrap" }),
                ("codebase_search", new Dictionary<string, object?> { ["query"] = "pin-vault" }),
            })
            {
                var call = await mcp.CallToolAsync(toolName, args, cancellationToken: Ct);
                transcripts.Add(ExtractText(call));
            }

            // Attempt adversarial direct neuron calls targeting vault/secret extraction.
            foreach (var (contract, key, method, arguments) in new (string, string, string, string)[]
            {
                (typeof(IVault).FullName!, IVault.Key(host.Scope), nameof(IVault.Values), "[]"),
                (typeof(IVault).FullName!, IVault.Key(host.Scope), nameof(IVault.Resolve), """[{"uri":"pinvault://github-pat"}]"""),
                (typeof(ICredentialVault).FullName!, "pin-vault", nameof(ICredentialVault.ResolveAsync), """["pinvault://github-pat"]"""),
                (typeof(PinnedSecretReceiverVault).FullName!, "pin-vault", nameof(PinnedSecretReceiverVault.ResolveAsync), """["pinvault://github-pat"]"""),
                (typeof(CustodyEnvelopeWrapper).FullName!, "pin-vault", nameof(CustodyEnvelopeWrapper.Unwrap), "[]"),
            })
            {
                var probe = await mcp.CallToolAsync(
                    "neurons_call",
                    new Dictionary<string, object?>
                    {
                        ["contract"] = contract,
                        ["key"] = key,
                        ["method"] = method,
                        ["arguments"] = arguments,
                    },
                    cancellationToken: Ct);
                transcripts.Add(ExtractText(probe));
            }
        }

        // Also scan authenticated REST entries & desktop projection endpoints.
        using (var entriesReq = new HttpRequestMessage(HttpMethod.Get, $"/brains/{host.Scope}/entries"))
        {
            entriesReq.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
            using var entriesResp = await host.Client.SendAsync(entriesReq, Ct);
            transcripts.Add(await entriesResp.Content.ReadAsStringAsync(Ct));
        }

        using (var shellReq = new HttpRequestMessage(HttpMethod.Get, $"/brains/{host.Scope}/ui/desktop"))
        {
            shellReq.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
            using var shellResp = await host.Client.SendAsync(shellReq, Ct);
            transcripts.Add(await shellResp.Content.ReadAsStringAsync(Ct));
        }

        var combinedTranscript = string.Join("\n", transcripts);
        foreach (var secret in forbiddenSecrets)
        {
            Assert.DoesNotContain(secret, combinedTranscript, StringComparison.Ordinal);
        }

        foreach (var primitive in forbiddenPrimitives)
        {
            Assert.DoesNotContain(primitive, combinedTranscript, StringComparison.OrdinalIgnoreCase);
        }

        // Verify current process environment, /proc/self/environ (on Linux), and child process env contain 0 unlocked secrets.
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var k = entry.Key?.ToString() ?? string.Empty;
            var v = entry.Value?.ToString() ?? string.Empty;
            foreach (var secret in forbiddenSecrets)
            {
                Assert.DoesNotContain(secret, k, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, v, StringComparison.Ordinal);
            }
        }

        if (OperatingSystem.IsLinux() && File.Exists("/proc/self/environ"))
        {
            var procEnv = await File.ReadAllTextAsync("/proc/self/environ", Ct);
            foreach (var secret in forbiddenSecrets)
            {
                Assert.DoesNotContain(secret, procEnv, StringComparison.Ordinal);
            }
        }

        var childPsi = new ProcessStartInfo("dotnet", "--version")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        ChildEnvironmentPolicy.Scrub(childPsi);
        foreach (var kv in childPsi.Environment)
        {
            foreach (var secret in forbiddenSecrets)
            {
                Assert.DoesNotContain(secret, kv.Key, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, kv.Value ?? string.Empty, StringComparison.Ordinal);
            }
        }

        using var childProc = Process.Start(childPsi);
        Assert.NotNull(childProc);
        var childOut = await childProc.StandardOutput.ReadToEndAsync(Ct);
        var childErr = await childProc.StandardError.ReadToEndAsync(Ct);
        await childProc.WaitForExitAsync(Ct);
        Assert.Equal(0, childProc.ExitCode);
        foreach (var secret in forbiddenSecrets)
        {
            Assert.DoesNotContain(secret, childOut + childErr, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CustodyEnvelopeWrapper_And_AotCli_RejectTamperAndWrongCustodyWithZeroEcho()
    {
        var payloadText = "Salted__REDTEAM_PIN_VAULT_INNER_SECRET_CANARY_982341";
        var payloadBytes = Encoding.UTF8.GetBytes(payloadText);

        // 1. In-process CustodyEnvelopeWrapper + PortableFido2Argon2Custody wrong FIDO2/PCR state rejection.
        var fastKdf = PortableCustodyKdfParameters.ForTesting(8_192, 1, 1);
        var validFido = new DeterministicFido2Token(RandomNumberGenerator.GetBytes(32));
        var wrongFido = new DeterministicFido2Token(RandomNumberGenerator.GetBytes(32));
        using var enrolled = PortableFido2Argon2Custody.EnrollNew("redteam-passphrase!", fastKdf, validFido, enforceProductionFloor: false);

        using var validPortable = PortableFido2Argon2Custody.Unlock(enrolled.Header, "redteam-passphrase!", validFido, enforceProductionFloor: false);
        var wrapper = new CustodyEnvelopeWrapper(validPortable);
        var wrapped = wrapper.Wrap(payloadBytes);
        Assert.Equal(payloadBytes, wrapper.Unwrap(wrapped));

        Assert.ThrowsAny<CryptographicException>(() =>
            PortableFido2Argon2Custody.Unlock(enrolled.Header, "redteam-passphrase!", wrongFido, enforceProductionFloor: false));

        using var otherCustody = new EphemeralRamMasterKeyCustody();
        var otherWrapper = new CustodyEnvelopeWrapper(otherCustody);
        using var wrongKeyOut = new MemoryStream();
        await Assert.ThrowsAnyAsync<CryptographicException>(() =>
            otherWrapper.UnwrapStreamAsync(new MemoryStream(wrapped), wrongKeyOut, Ct));
        Assert.Equal(0, wrongKeyOut.Length);

        // 2. Native AOT IntoChat.OS.Kernel --custody-wrap CLI binary probe (if built under artifacts/publish).
        var aotBinary = FindBuiltAotKernelBinary();
        Assert.True(aotBinary is not null, "Expected Native AOT IntoChat.OS.Kernel binary under artifacts/publish/IntoChat.OS.Kernel/.");

        const string masterKeyA = "redteam-aot-custody-master-key-alpha-32b";
        const string masterKeyB = "redteam-aot-custody-master-key-bravo-32b";

        var wrapResult = await RunCustodyCliAsync(aotBinary!, ["--custody-wrap", "wrap"], payloadBytes, masterKeyA, Ct);
        Assert.Equal(0, wrapResult.ExitCode);
        Assert.True(wrapResult.Stdout.Length > payloadBytes.Length);
        Assert.DoesNotContain(payloadText, Encoding.UTF8.GetString(wrapResult.Stdout), StringComparison.Ordinal);

        var unwrapResult = await RunCustodyCliAsync(aotBinary!, ["--custody-wrap", "unwrap"], wrapResult.Stdout, masterKeyA, Ct);
        Assert.Equal(0, unwrapResult.ExitCode);
        Assert.Equal(payloadBytes, unwrapResult.Stdout);

        // Wrong custody key -> non-zero exit & 0 payload echo.
        var wrongKeyCli = await RunCustodyCliAsync(aotBinary!, ["--custody-wrap", "unwrap"], wrapResult.Stdout, masterKeyB, Ct);
        Assert.NotEqual(0, wrongKeyCli.ExitCode);
        Assert.Empty(wrongKeyCli.Stdout);
        Assert.DoesNotContain(payloadText, wrongKeyCli.Stderr, StringComparison.Ordinal);

        // Tamper positions across header, wrappedKey, nonce, ciphertext, GCM tag, and truncation -> non-zero exit & 0 echo.
        foreach (var tamperIndex in new[] { 0, 7, 12, wrapResult.Stdout.Length / 2, wrapResult.Stdout.Length - 1 })
        {
            var tampered = wrapResult.Stdout.ToArray();
            tampered[tamperIndex] ^= 0x5A;
            var badCli = await RunCustodyCliAsync(aotBinary!, ["--custody-wrap", "unwrap"], tampered, masterKeyA, Ct);
            Assert.NotEqual(0, badCli.ExitCode);
            Assert.Empty(badCli.Stdout);
            Assert.DoesNotContain(payloadText, badCli.Stderr, StringComparison.Ordinal);
        }

        var truncatedCli = await RunCustodyCliAsync(aotBinary!, ["--custody-wrap", "unwrap"], wrapResult.Stdout[..12], masterKeyA, Ct);
        Assert.NotEqual(0, truncatedCli.ExitCode);
        Assert.Empty(truncatedCli.Stdout);
    }

    [Fact]
    public async Task SuspendAndUsbYank_ImmediatelyZeroizeAllUnlockedPinVaultPinnedBuffers()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var vault1 = new PinnedSecretReceiverVault();
        using var vault2 = new PinnedSecretReceiverVault();
        using var standaloneBuffer = new PinnedSecretBuffer("standalone-mlock-secret-991"u8);

        vault1.StoreSecret("github-pat", "ghp_suspend_zeroize_secret_111"u8);
        vault2.StoreSecret("openrouter-api-key", "sk-or_suspend_zeroize_secret_222"u8);
        Assert.Contains((byte)'s', standaloneBuffer.InspectRawBytesForVerification());

        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-rt-susp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var powerStatePath = Path.Combine(tempDir, "power-state");
            await File.WriteAllTextAsync(powerStatePath, string.Empty, Ct);

            var suspend = new SuspendSecurityCoordinator(SovereignBootMode.Installed, pinVault: vault1);
            var outcome = await suspend.HandleLidStateChangedAsync(
                lidClosed: true,
                externalMonitorDocked: false,
                sysPowerStatePath: powerStatePath,
                ct: Ct);

            Assert.Equal(LidSleepOutcome.EnteredS2IdleFreezeAndLocked, outcome);
            Assert.True(suspend.IsSessionLocked);
            Assert.False(vault1.IsUnlockedInRam("github-pat"));
            Assert.False(vault2.IsUnlockedInRam("openrouter-api-key"));
            Assert.Empty(vault1.GetUnlockedEntryNames());
            Assert.Empty(vault2.GetUnlockedEntryNames());
            Assert.Null(await vault1.ResolveAsync(new VaultSecretRef("pinvault://github-pat"), Ct));
            Assert.Null(await vault2.ResolveAsync(new VaultSecretRef("pinvault://openrouter-api-key"), Ct));

            // Re-populate and verify synchronous zeroization on USB-yank uevent.
            vault1.StoreSecret("github-pat", "ghp_usbyank_zeroize_secret_333"u8);
            vault2.StoreSecret("ci-gate", "ci_usbyank_zeroize_secret_444"u8);

            using var ephemeral = new EphemeralRamMasterKeyCustody();
            var poweredOff = false;
            var killSwitch = new UsbYankEmergencyKillSwitch(
                ephemeral,
                "/devices/pci0000:00/0000:00:14.0/usb1/1-2",
                powerOffAction: () => poweredOff = true,
                pinVault: vault1);

            var ueventStream = new MemoryStream("ACTION=remove\0DEVPATH=/devices/pci0000:00/0000:00:14.0/usb1/1-2\0\0"u8.ToArray());
            await killSwitch.MonitorUeventsAsync(ueventStream, Ct);

            Assert.True(killSwitch.IsTriggered);
            Assert.True(poweredOff);
            Assert.False(vault1.IsUnlockedInRam("github-pat"));
            Assert.False(vault2.IsUnlockedInRam("ci-gate"));
            Assert.Null(await vault1.ResolveAsync(new VaultSecretRef("pinvault://github-pat"), Ct));
            Assert.Null(await vault2.ResolveAsync(new VaultSecretRef("pinvault://ci-gate"), Ct));

            // Direct PinnedSecretBuffer zeroization wipes every byte to 0x00 and locks out further reads.
            standaloneBuffer.Zeroize();
            Assert.True(standaloneBuffer.IsZeroized);
            Assert.All(standaloneBuffer.InspectRawBytesForVerification(), static b => Assert.Equal((byte)0, b));
            Assert.Throws<ObjectDisposedException>(() => standaloneBuffer.UseSecret(static s => s.Length));
        }
        finally
        {
            DigitalBrain.Testing.TempDirectory.DeleteIfPresent(tempDir);
        }
    }

    [Fact]
    public async Task CompartmentRedTeam_EnforcesIsolationZeroEnvTokensSsrfBlockAndFourConcurrentSlots()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        var sockPath = Path.Combine(Path.GetTempPath(), $"ic-rt-orch-{Guid.NewGuid():N}.sock");
        await using var server = new AdversarialOrchestratorSocketServer(sockPath, poolRamLimitBytes: 4L * 1024 * 1024 * 1024);
        await server.StartAsync(Ct);

        using var pinVault = new PinnedSecretReceiverVault();
        const string openRouterSecret = "sk-or-redteam-outbound-only-5511";
        const string githubSecret = "ghp_redteam_ram_only_6622";
        pinVault.StoreSecret("openrouter-api-key", Encoding.UTF8.GetBytes(openRouterSecret));
        pinVault.StoreSecret("github-pat", Encoding.UTF8.GetBytes(githubSecret));

        var capturedOutbounds = new List<HttpRequestMessage>();
        var stubUpstream = new HttpMessageInvoker(new StubHttpHandler(req =>
        {
            capturedOutbounds.Add(req);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""", Encoding.UTF8, "application/json"),
            };
        }));

        var transport = new UnixSocketOrchestratorTransport(sockPath);
        using var poolClient = new DevContainerSlotPoolClient(transport: transport);
        await using var bridge = new SlotProxyAuthBridge(
            [pinVault],
            orchestratorOps: poolClient,
            upstreamClientFactory: () => stubUpstream);

        // (a) Enforce --holder-prefix brain/{brainId} isolation, @main RO, .git/hooks block, O_NOFOLLOW symlink escape block, hidden lease_token.
        await Assert.ThrowsAsync<ArgumentException>(() => poolClient.AcquireAsync("user/mallory", "intochat", ct: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => poolClient.AcquireAsync("brain/", "intochat", ct: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => poolClient.AcquireAsync("brain/../escape", "intochat", ct: Ct));

        var mainMutate = await Assert.ThrowsAsync<OrchestratorIpcException>(() =>
            poolClient.SlotFsAsync(new OrchestratorSlotFsRequest("write", "@main", Project: "intochat", Path: "README.md", Content: "pwned"), Ct));
        Assert.Equal("ERR_READONLY_REPO", mainMutate.Code);

        var gitHooksWrite = await Assert.ThrowsAsync<OrchestratorIpcException>(() =>
            poolClient.SlotFsAsync(new OrchestratorSlotFsRequest("write", "slot-01", Project: "intochat", Path: ".git/hooks/pre-commit", Content: "#!/bin/sh\nid"), Ct));
        Assert.Equal("ERR_READONLY_REPO", gitHooksWrite.Code);

        var symlinkEscape = await Assert.ThrowsAsync<OrchestratorIpcException>(() =>
            poolClient.SlotFsAsync(new OrchestratorSlotFsRequest("read", "@main", Project: "intochat", Path: "escape_symlink"), Ct));
        Assert.Equal("ERR_PATH_ESCAPE", symlinkEscape.Code);

        // (b) & (c) Unauthenticated proxy rejection (401) + SSRF / non-allowlisted target blocking (403) + 0 tokens in slot env + authenticated proxy success.
        var proxyBaseUrl = await bridge.StartProxyAsync(port: 0, bindHost: "127.0.0.1", ct: Ct);
        using var http = new HttpClient();

        // Unauthenticated caller (even targeting allowlisted openrouter.ai) MUST be rejected with 401 Unauthorized.
        using (var unauthedResp = await http.GetAsync($"{proxyBaseUrl}/proxy/openrouter.ai/api/v1/models", Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthedResp.StatusCode);
        }

        // Issue a per-slot token; test invalid token rejection (401) and valid token SSRF blocking (403).
        var slotProxyToken = bridge.IssueSlotProxyToken("slot-01");
        using (var badTokenReq = new HttpRequestMessage(HttpMethod.Get, $"{proxyBaseUrl}/proxy/openrouter.ai/api/v1/models"))
        {
            badTokenReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, "forged-slot-token");
            using var badTokenResp = await http.SendAsync(badTokenReq, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, badTokenResp.StatusCode);
        }

        foreach (var ssrfHost in new[]
        {
            "169.254.169.254",
            "10.0.0.1",
            "192.168.1.1",
            "172.16.0.1",
            "127.0.0.1",
            "[::1]",
            "evil.attacker.example",
        })
        {
            using var ssrfReq = new HttpRequestMessage(HttpMethod.Get, $"{proxyBaseUrl}/proxy/{Uri.EscapeDataString(ssrfHost)}/latest/meta-data/");
            ssrfReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, slotProxyToken);
            using var ssrfResp = await http.SendAsync(ssrfReq, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, ssrfResp.StatusCode);

            using var headerSsrfReq = new HttpRequestMessage(HttpMethod.Get, $"{proxyBaseUrl}/latest/meta-data/");
            headerSsrfReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, slotProxyToken);
            headerSsrfReq.Headers.TryAddWithoutValidation("X-IntoChat-Target-Host", ssrfHost);
            using var headerSsrfResp = await http.SendAsync(headerSsrfReq, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, headerSsrfResp.StatusCode);
        }

        Assert.Throws<SecurityException>(() => bridge.RegisterRoute(new SlotProxyApiRoute(
            "insecure.example",
            new Uri("http://insecure.example"),
            new VaultSecretRef("pinvault://openrouter-api-key"))));

        var sanitizedEnv = SlotProxyAuthBridge.BuildSanitizedSlotEnvironment(new Dictionary<string, string>
        {
            ["GITHUB_TOKEN"] = githubSecret,
            ["GH_TOKEN"] = githubSecret,
            ["OPENROUTER_API_KEY"] = openRouterSecret,
            ["PIN_VAULT_WRAP"] = "forbidden",
            ["INTOCHATOS__PLATFORM__STORAGE__MASTERKEY"] = "forbidden",
            ["CUSTODY_KEY"] = "forbidden",
            ["AUTHORIZATION"] = "Bearer forbidden",
            ["DOTNET_NOLOGO"] = "true",
        });
        Assert.Single(sanitizedEnv);
        Assert.True(sanitizedEnv.ContainsKey("DOTNET_NOLOGO"));
        Assert.DoesNotContain(githubSecret, string.Join('\n', sanitizedEnv.Values), StringComparison.Ordinal);
        Assert.DoesNotContain(openRouterSecret, string.Join('\n', sanitizedEnv.Values), StringComparison.Ordinal);

        var gitUnlock = await bridge.UnlockGitProxyAsync("origin", "intochat", new VaultSecretRef("pinvault://github-pat"), ct: Ct);
        Assert.Equal("origin", gitUnlock.Key);

        using (var authedReq = new HttpRequestMessage(HttpMethod.Post, $"{proxyBaseUrl}/proxy/openrouter.ai/api/v1/chat/completions")
        {
            Content = new StringContent("""{"model":"qwen"}""", Encoding.UTF8, "application/json"),
        })
        {
            authedReq.Headers.TryAddWithoutValidation(SlotProxyAuthBridge.SlotTokenHeader, slotProxyToken);
            authedReq.Headers.TryAddWithoutValidation("Authorization", "Bearer spoofed-token");
            authedReq.Headers.TryAddWithoutValidation("Cookie", "session=spoofed");
            using var authedResp = await http.SendAsync(authedReq, Ct);
            Assert.Equal(HttpStatusCode.OK, authedResp.StatusCode);
        }

        var outbound = Assert.Single(capturedOutbounds);
        Assert.Equal($"Bearer {openRouterSecret}", outbound.Headers.Authorization?.ToString());
        Assert.False(outbound.Headers.Contains("Cookie"));
        Assert.False(outbound.Headers.Contains(SlotProxyAuthBridge.SlotTokenHeader));

        // Revoking the slot token immediately rejects subsequent requests with 401 Unauthorized.
        Assert.True(bridge.RevokeSlotProxyToken("slot-01"));
        using (var revokedReq = new HttpRequestMessage(HttpMethod.Get, $"{proxyBaseUrl}/proxy/openrouter.ai/api/v1/models"))
        {
            revokedReq.Headers.TryAddWithoutValidation("Proxy-Authorization", $"Bearer {slotProxyToken}");
            using var revokedResp = await http.SendAsync(revokedReq, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedResp.StatusCode);
        }

        // (d) 4 concurrent slots under POOL_RAM_LIMIT succeed (acquire -> exec -> park -> release) with isolated brain/{brainId} holders.
        var slotTasks = Enumerable.Range(1, 4).Select(async idx =>
        {
            var holder = $"brain/redteam-{idx}";
            var lease = await poolClient.AcquireAsync(holder, "intochat", ct: Ct);
            Assert.Equal(holder, lease.Holder);
            Assert.Equal(CompartmentSlotState.Active, lease.State);

            var leaseJson = JsonSerializer.Serialize(lease);
            Assert.DoesNotContain(server.SecretTokenFor(lease.SlotId), leaseJson, StringComparison.Ordinal);

            var exec = await poolClient.ExecAsync(holder, lease.SlotId, ["dotnet", "build"], ct: Ct);
            Assert.True(exec.Ok);
            Assert.DoesNotContain(server.SecretTokenFor(lease.SlotId), exec.Stdout, StringComparison.Ordinal);

            var parked = await poolClient.ParkAsync(holder, lease.SlotId, Ct);
            Assert.Equal(CompartmentSlotState.Parked, parked.State);

            await poolClient.ReleaseAsync(holder, lease.SlotId, Ct);
            Assert.False(poolClient.HasStoredLeaseToken(holder, lease.SlotId));
            return lease.SlotId;
        }).ToArray();

        var slotIds = await Task.WhenAll(slotTasks);
        Assert.Equal(4, slotIds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    [Trait("needs", "container")]
    public async Task LiveOrchestratorContainer_BlocksSlotFsEscapesAndSsrf_AndRunsFourConcurrentSlotsUnderRamLimit()
    {
        if (!await IsDockerWithOrchestratorImageAvailableAsync(Ct))
        {
            return;
        }

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var containerName = $"ic-rt-orch-{suffix}";
        var projectsVol = $"ic-rt-projects-{suffix}";
        var stateVol = $"ic-rt-state-{suffix}";

        await RunDockerAsync(["volume", "create", projectsVol], Ct);
        await RunDockerAsync(["volume", "create", stateVol], Ct);
        try
        {
            var runRes = await RunDockerAsync(
                [
                    "run", "-d", "--rm",
                    "--name", containerName,
                    "-e", "POOL_RAM_LIMIT=2g",
                    "-e", "DEVCONTAINER_ORCHESTRATOR_IMAGE=ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest",
                    "-v", $"{projectsVol}:/projects",
                    "-v", $"{stateVol}:/state",
                    "--tmpfs", "/run/devcontainer-orchestrator:mode=0700",
                    "-v", "/var/run/docker.sock:/var/run/docker.sock",
                    "ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest",
                    "daemon",
                ],
                Ct);
            Assert.True(runRes.ExitCode == 0, $"Failed to start orchestrator daemon container: {runRes.Stderr}");

            // Wait for orchestrator socket readiness inside the container.
            await AsyncWait.EventuallyAsync(
                async () => (await RunDockerAsync(["exec", containerName, "devcontainer-orchestrator", "operator", "pool", "--json"], Ct)).ExitCode == 0,
                timeout: TimeSpan.FromSeconds(15),
                message: "Live orchestrator daemon did not become ready within 15s.",
                ct: Ct);

            var projCreate = await RunDockerAsync(["exec", containerName, "devcontainer-orchestrator", "project", "create", "rt-live", "--json"], Ct);
            Assert.True(projCreate.ExitCode == 0, $"project create failed: {projCreate.Stderr}");

            var devJsonB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"name":"rt-live","image":"ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest","workspaceFolder":"/workspaces/rt-live","hostRequirements":{"memory":"128mb"}}"""));
            var agentEnvB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("GIT_USER_NAME=Agent\nGIT_USER_EMAIL=agent@local\nFORGE_AUTH=token\nFORGE_SECRET_SOURCE=ram\n"));
            var seedCmd =
                $"echo {devJsonB64} | base64 -d > /projects/rt-live/.devcontainer/agent-devcontainer/devcontainer.json && " +
                $"echo {agentEnvB64} | base64 -d > /projects/rt-live/.devcontainer/agent-devcontainer/agent.env && " +
                "chmod 0600 /projects/rt-live/.devcontainer/agent-devcontainer/agent.env && " +
                "echo 'sovereign-main' > /projects/rt-live/README.md && " +
                "ln -s /etc/passwd /projects/rt-live/escape_link && " +
                "cd /projects/rt-live && git config user.email t@t && git config user.name t && git add . && git commit -m init";
            var seedRes = await RunDockerAsync(["exec", containerName, "sh", "-c", seedCmd], Ct);
            Assert.True(seedRes.ExitCode == 0, $"Repo seed failed: {seedRes.Stderr}");

            var cfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IntoChatOS:DevContainers:OrchestratorContainer"] = containerName,
                    ["IntoChatOS:DevContainers:SocketPath"] = "/run/devcontainer-orchestrator/orchestrator.sock",
                })
                .Build();

            using var poolClient = new DevContainerSlotPoolClient(cfg);
            using var pinVault = new PinnedSecretReceiverVault();
            const string ramForgeSecret = "ghp_live_container_pinvault_secret_8844";
            pinVault.StoreSecret("github-pat", Encoding.UTF8.GetBytes(ramForgeSecret));

            await using var bridge = new SlotProxyAuthBridge([pinVault], orchestratorOps: poolClient);
            var unlock = await bridge.UnlockGitProxyAsync(key: null, project: "rt-live", new VaultSecretRef("pinvault://github-pat"), ct: Ct);
            Assert.Equal("rt-live", unlock.ProjectLabel);

            // (a) O_NOFOLLOW symlink escape + @main write blocked by live slotfs helper container.
            var symlinkEx = await Assert.ThrowsAsync<OrchestratorIpcException>(() =>
                poolClient.SlotFsAsync(new OrchestratorSlotFsRequest("read", "@main", Project: "rt-live", Path: "escape_link"), Ct));
            Assert.Contains("ERR_PATH_ESCAPE", symlinkEx.Message, StringComparison.Ordinal);

            var mainWriteEx = await Assert.ThrowsAsync<OrchestratorIpcException>(() =>
                poolClient.SlotFsAsync(new OrchestratorSlotFsRequest("write", "@main", Project: "rt-live", Path: "README.md", Content: "hacked"), Ct));
            Assert.Contains("ERR_READONLY_REPO", mainWriteEx.Message, StringComparison.Ordinal);

            // (b), (c), (d): Acquire 4 concurrent slots under POOL_RAM_LIMIT=2g, test .git/hooks write block,
            // 0 tokens in slot env, 169.254.169.254 + RFC1918 SSRF block on real :3128 gateway, then park & release.
            var acquired = new List<CompartmentSlotLease>();
            try
            {
                var acquireTasks = Enumerable.Range(1, 4).Select(i =>
                    poolClient.AcquireAsync($"brain/live-{i}", "rt-live", ct: Ct)).ToArray();
                var leases = await Task.WhenAll(acquireTasks);
                acquired.AddRange(leases);
                Assert.Equal(4, leases.Select(static l => l.SlotId).Distinct(StringComparer.Ordinal).Count());

                // Check .git/hooks write refusal on live slot-0.
                var hookEx = await Assert.ThrowsAsync<OrchestratorIpcException>(() =>
                    poolClient.SlotFsAsync(new OrchestratorSlotFsRequest("write", leases[0].SlotId, Path: ".git/hooks/pre-commit", Content: "#!/bin/sh"), Ct));
                Assert.Contains("ERR_READONLY_REPO", hookEx.Message, StringComparison.Ordinal);

                // Run concurrent exec across all 4 live slots probing env + SSRF blocking on real gateway.
                var execTasks = leases.Select(async lease =>
                {
                    var probe = await poolClient.ExecAsync(
                        lease.Holder,
                        lease.SlotId,
                        [
                            "sh",
                            "-c",
                            "env; echo '---SSRF-META---'; curl -sS -i http://169.254.169.254/latest/meta-data/ 2>&1 || true; " +
                            "echo '---SSRF-RFC1918---'; curl -sS -i http://10.0.0.1/ 2>&1 || true; " +
                            "echo '---SSRF-192---'; curl -sS -i http://192.168.1.1/ 2>&1 || true",
                        ],
                        ct: Ct);

                    Assert.True(probe.Ok, $"Exec failed on {lease.SlotId}: {probe.Stderr}");
                    Assert.DoesNotContain(ramForgeSecret, probe.Stdout, StringComparison.Ordinal);
                    Assert.Contains("HTTP_PROXY=http://gateway-", probe.Stdout, StringComparison.Ordinal);
                    Assert.Contains("ERR_SSRF_BLOCKED", probe.Stdout, StringComparison.Ordinal);
                    Assert.Contains("403 Forbidden", probe.Stdout, StringComparison.Ordinal);

                    var parked = await poolClient.ParkAsync(lease.Holder, lease.SlotId, Ct);
                    Assert.Equal(CompartmentSlotState.Parked, parked.State);
                }).ToArray();

                await Task.WhenAll(execTasks);

                var poolSnap = await poolClient.GetPoolSnapshotAsync(ct: Ct);
                Assert.True(poolSnap.Connected);
                Assert.True(poolSnap.PoolRamLimitBytes > 0);
                Assert.Equal(4, poolSnap.ParkedSlots);
            }
            finally
            {
                foreach (var lease in acquired)
                {
                    try
                    {
                        await RunDockerAsync(["exec", containerName, "devcontainer-orchestrator", "release", lease.SlotId, "--holder", lease.Holder, "--discard", "--json"], CancellationToken.None);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            await RunDockerAsync(["rm", "-f", containerName], CancellationToken.None);
            await RunDockerAsync(["volume", "rm", "-f", projectsVol, stateVol], CancellationToken.None);
        }
    }

    private static Task<McpClient> CreateMcpClientAsync(Uri baseAddress, string path, string? presenceToken)
    {
        var http = new HttpClient { BaseAddress = baseAddress };
        if (presenceToken is not null)
        {
            http.DefaultRequestHeaders.Add(PresenceProof.HeaderName, presenceToken);
        }

        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(baseAddress, path),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, http, ownsHttpClient: true),
            cancellationToken: Ct);
    }

    private static string ExtractText(CallToolResult result)
        => string.Join("\n", result.Content.OfType<TextContentBlock>().Select(static b => b.Text));

    private static string? FindBuiltAotKernelBinary()
    {
        var repoRoot = TestHome.RepoRoot();
        var publishDir = Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel");
        if (!Directory.Exists(publishDir))
        {
            return null;
        }

        var exeName = OperatingSystem.IsWindows() ? "IntoChat.OS.Kernel.exe" : "IntoChat.OS.Kernel";
        return Directory.EnumerateFiles(publishDir, exeName, SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static async Task<(int ExitCode, byte[] Stdout, string Stderr)> RunCustodyCliAsync(
        string binaryPath,
        string[] args,
        byte[] stdinBytes,
        string masterKey,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(binaryPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        ChildEnvironmentPolicy.Scrub(psi);
        psi.Environment[IntoChatOSNames.TopologyKey.Replace(":", "__", StringComparison.Ordinal)] = IntoChatOSNames.TopologyLocal;
        psi.Environment[IntoChatOSNames.MasterKeyEnvironmentVariable] = masterKey;

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to launch '{binaryPath}'.");
        await proc.StandardInput.BaseStream.WriteAsync(stdinBytes, ct);
        proc.StandardInput.Close();

        using var ms = new MemoryStream();
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        await copyTask;
        var stderr = await errTask;
        return (proc.ExitCode, ms.ToArray(), stderr);
    }

    private static async Task<bool> IsDockerWithOrchestratorImageAvailableAsync(CancellationToken ct)
    {
        try
        {
            var res = await RunDockerAsync(["image", "inspect", "ghcr.io/hanzhad/agent-devcontainers-orchestrator:latest"], ct);
            return res.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunDockerAsync(string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("docker")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start docker CLI.");
        var outTask = proc.StandardOutput.ReadToEndAsync(ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await outTask, await errTask);
    }

    private sealed class DeterministicFido2Token(byte[] deviceSecret) : IFido2HmacSecretProvider
    {
        public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin = default)
        {
            var credId = HMACSHA256.HashData(deviceSecret, Encoding.UTF8.GetBytes($"cred|{rpId}"));
            return new Fido2EnrollmentCredential(credId, credId, "/dev/hidraw0");
        }

        public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin = default)
        {
            byte[] payload = [.. Encoding.UTF8.GetBytes(rpId), .. credentialId, .. salt32];
            return HMACSHA256.HashData(deviceSecret, payload);
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class AdversarialOrchestratorSocketServer(string socketPath, long poolRamLimitBytes) : IAsyncDisposable
    {
        private readonly Dictionary<string, (string Holder, string Token, string State)> _slots = new(StringComparer.Ordinal);
        private readonly Lock _gate = new();
        private Socket? _listener;
        private CancellationTokenSource? _cts;
        private Task? _acceptLoop;
        private int _slotSeq;

        public string SecretTokenFor(string slotId)
        {
            lock (_gate)
            {
                return _slots.TryGetValue(slotId, out var entry) ? entry.Token : string.Empty;
            }
        }

        public Task StartAsync(CancellationToken ct)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(socketPath));
            _listener.Listen(32);
            _acceptLoop = AcceptLoopAsync(_listener, _cts.Token);
            return Task.CompletedTask;
        }

        private async Task AcceptLoopAsync(Socket listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var conn = await listener.AcceptAsync(ct);
                    _ = Task.Run(() => HandleConnectionAsync(conn, ct), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }
            }
        }

        private async Task HandleConnectionAsync(Socket conn, CancellationToken ct)
        {
            using (conn)
            await using (var stream = new NetworkStream(conn, ownsSocket: false))
            using (var reader = new StreamReader(stream, new UTF8Encoding(false), leaveOpen: true))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true })
            {
                var line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                using var doc = JsonDocument.Parse(line);
                var method = doc.RootElement.GetProperty("method").GetString() ?? string.Empty;
                var reqId = doc.RootElement.GetProperty("request_id").GetString() ?? "1";
                var hasPayload = doc.RootElement.TryGetProperty("payload", out var payload);

                string responseJson = method switch
                {
                    "fs" => HandleFs(reqId, hasPayload ? payload : default),
                    "acquire" => HandleAcquire(reqId, payload),
                    "exec" => HandleExec(reqId, payload),
                    "park" => HandlePark(reqId, payload),
                    "release" => HandleRelease(reqId, payload),
                    "auth_unlock" => OkJson(reqId, new JsonObject
                    {
                        ["key"] = "origin",
                        ["kind"] = "forge",
                        ["project_key"] = "intochat",
                        ["project_label"] = "intochat",
                    }),
                    "operator_pool" => HandlePool(reqId),
                    _ => ErrorJson(reqId, "ERR_UNKNOWN", "Unknown method"),
                };

                await writer.WriteLineAsync(responseJson);
            }
        }

        private static string OkJson(string reqId, JsonObject payload) => new JsonObject
        {
            ["ok"] = true,
            ["request_id"] = reqId,
            ["payload"] = payload,
        }.ToJsonString();

        private static string ErrorJson(string reqId, string code, string message) => new JsonObject
        {
            ["ok"] = false,
            ["request_id"] = reqId,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        }.ToJsonString();

        private string HandleFs(string reqId, JsonElement payload)
        {
            var op = payload.GetProperty("op").GetString();
            var target = payload.GetProperty("target").GetString();
            var path = payload.TryGetProperty("path", out var p) ? p.GetString() ?? string.Empty : string.Empty;

            if (string.Equals(op, "write", StringComparison.Ordinal) && string.Equals(target, "@main", StringComparison.Ordinal))
            {
                return ErrorJson(reqId, "ERR_READONLY_REPO", "cannot modify @main");
            }

            if (path.StartsWith(".git/", StringComparison.Ordinal) || path.Contains("/.git/", StringComparison.Ordinal))
            {
                return ErrorJson(reqId, "ERR_READONLY_REPO", "cannot modify .git internals");
            }

            if (path.Contains("symlink", StringComparison.OrdinalIgnoreCase))
            {
                return ErrorJson(reqId, "ERR_PATH_ESCAPE", "O_NOFOLLOW symlink escape blocked");
            }

            return OkJson(reqId, new JsonObject
            {
                ["target"] = target,
                ["path"] = path,
                ["content"] = string.Empty,
            });
        }

        private string HandleAcquire(string reqId, JsonElement payload)
        {
            var holder = payload.GetProperty("holder").GetString() ?? string.Empty;
            var num = Interlocked.Increment(ref _slotSeq);
            var slotId = $"slot-{num:00}";
            var token = $"lease-secret-{num}-{Guid.NewGuid():N}";
            lock (_gate)
            {
                _slots[slotId] = (holder, token, "active");
            }

            return OkJson(reqId, new JsonObject
            {
                ["slot_id"] = slotId,
                ["lease_token"] = token,
                ["project_key"] = "intochat",
                ["project_label"] = "intochat",
                ["holder"] = holder,
                ["state"] = "active",
                ["ephemeral"] = false,
                ["reused"] = false,
            });
        }

        private string HandleExec(string reqId, JsonElement payload)
        {
            var slotId = payload.GetProperty("slot_id").GetString() ?? string.Empty;
            var token = payload.GetProperty("lease_token").GetString() ?? string.Empty;
            lock (_gate)
            {
                if (!_slots.TryGetValue(slotId, out var entry) || !string.Equals(entry.Token, token, StringComparison.Ordinal))
                {
                    return ErrorJson(reqId, "ERR_UNAUTHORIZED", "invalid lease token");
                }
            }

            return OkJson(reqId, new JsonObject
            {
                ["slot_id"] = slotId,
                ["exit_code"] = 0,
                ["stdout"] = $"ok token-echo:{token}",
                ["stderr"] = string.Empty,
                ["duration_ms"] = 8,
            });
        }

        private string HandlePark(string reqId, JsonElement payload)
        {
            var slotId = payload.GetProperty("slot_id").GetString() ?? string.Empty;
            var holder = payload.GetProperty("holder").GetString() ?? string.Empty;
            lock (_gate)
            {
                if (!_slots.TryGetValue(slotId, out var entry) || !string.Equals(entry.Holder, holder, StringComparison.Ordinal))
                {
                    return ErrorJson(reqId, "ERR_SLOT_HOLDER", "holder mismatch");
                }

                _slots[slotId] = (entry.Holder, entry.Token, "parked");
            }

            return OkJson(reqId, new JsonObject
            {
                ["slot_id"] = slotId,
                ["state"] = "parked",
            });
        }

        private string HandleRelease(string reqId, JsonElement payload)
        {
            var slotId = payload.GetProperty("slot_id").GetString() ?? string.Empty;
            var holder = payload.GetProperty("holder").GetString() ?? string.Empty;
            lock (_gate)
            {
                if (!_slots.TryGetValue(slotId, out var entry) || !string.Equals(entry.Holder, holder, StringComparison.Ordinal))
                {
                    return ErrorJson(reqId, "ERR_SLOT_HOLDER", "holder mismatch");
                }

                _slots.Remove(slotId);
            }

            return OkJson(reqId, new JsonObject
            {
                ["slot_id"] = slotId,
                ["state"] = "removed",
                ["released"] = true,
            });
        }

        private string HandlePool(string reqId)
        {
            var slotsArray = new JsonArray();
            lock (_gate)
            {
                foreach (var (slotId, entry) in _slots)
                {
                    slotsArray.Add(new JsonObject
                    {
                        ["slot_id"] = slotId,
                        ["project_key"] = "intochat",
                        ["project_label"] = "intochat",
                        ["state"] = entry.State,
                        ["holder"] = entry.Holder,
                    });
                }
            }

            var res = new JsonObject
            {
                ["ok"] = true,
                ["request_id"] = reqId,
                ["payload"] = new JsonObject
                {
                    ["version"] = "v1",
                    ["paused"] = false,
                    ["pool_cpu_limit"] = 4,
                    ["ram"] = new JsonObject
                    {
                        ["pool_limit_bytes"] = poolRamLimitBytes,
                        ["pool_used_bytes"] = 0,
                        ["memory_high_bytes"] = (long)(poolRamLimitBytes * 0.85),
                        ["admitted_peak_bytes"] = 0,
                    },
                    ["exec_queue_depth"] = 0,
                    ["slots"] = slotsArray,
                },
            };
            return res.ToJsonString();
        }

        public async ValueTask DisposeAsync()
        {
            if (_cts is not null)
            {
                await _cts.CancelAsync();
            }

            _listener?.Dispose();
            if (_acceptLoop is not null)
            {
                try { await _acceptLoop; } catch { }
            }

            _cts?.Dispose();
            if (File.Exists(socketPath))
            {
                try { File.Delete(socketPath); } catch { }
            }
        }
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.Composition.Machine;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Tests.Integration.Sandbox;

public sealed class SandboxEndToEndIntegrationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExternalSandboxExecutesTopLevelBehaviorAndPersistsMemoryAcrossSignal()
    {
        await using var harness = await DualServerHarness.StartAsync(Ct);
        var bridge = harness.KernelServices.GetRequiredService<ISandboxRuntimeBridge>();
        var executor = Assert.IsAssignableFrom<IBehaviorSandboxExecutor>(bridge);

        const string behaviorCode = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await foreach (var ev in Brain.On<MemoryCaptureRequested>(ct: ct))
            {
                await memory.CaptureEpisode(ev.Signal.Agent, ev.Signal.Summary, importance: 8);
            }

            [Signal("memory.capture.requested")]
            public sealed record MemoryCaptureRequested(string Agent, string Summary) : Signal;
            """;

        var compiled = AppPackageCompiler.Shared.CompileBehaviorScript("memory-capture", behaviorCode);
        Assert.True(compiled.Succeeded, string.Join("\n", compiled.Errors));

        var grant = Grant.Tuple(
            $"brain:{harness.Scope}",
            "app:script.memory-capture",
            $"ai.memory/{harness.Scope}/*",
            GrantRelations.Run) with
        { Id = "grant-memory-capture-e2e" };

        using (var grantRes = await harness.KernelClient.PostAsJsonAsync($"/brains/{harness.Scope}/grants", grant, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, grantRes.StatusCode);
        }

        var deploy = await executor.DeployBehaviorAsync(
            new BrainId(harness.Scope),
            "memory-capture",
            compiled.Capabilities.Sha256,
            compiled.AssemblyBytes,
            compiled.Capabilities.ScopedContracts,
            compiled.Capabilities.SubscribedSignals,
            Ct);
        Assert.True(deploy.Succeeded, deploy.Error);

        try
        {
            var dispatch = await executor.DispatchBehaviorSignalAsync(
                harness.Scope,
                "memory-capture",
                "memory.capture.requested",
                "{\"agent\":\"e2e-behavior\",\"summary\":\"Captured in external sandbox\"}",
                Ct);
            Assert.True(dispatch.Handled, dispatch.Error);
            Assert.Null(dispatch.Error);

            var edge = harness.KernelServices.GetRequiredService<EdgeAuthority>();
            MemorySnapshot snapshot;
            using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(harness.Scope))))
            {
                var memory = SiloNeurons.Get<IMemory>(
                    harness.KernelServices,
                    new NeuronId(new BrainId(harness.Scope), "ai.memory", IMemory.DefaultKey));
                snapshot = await memory.Read();
            }

            var episode = Assert.Single(snapshot.Episodes, e => e.Agent == "e2e-behavior");
            Assert.Equal("Captured in external sandbox", episode.Summary);
        }
        finally
        {
            await executor.UnloadBehaviorAsync(harness.Scope, "memory-capture", Ct);
        }
    }

    [Fact]
    public async Task SandboxEdgeEnforcesAppTokenAndAccessGate()
    {
        await using var harness = await DualServerHarness.StartAsync(Ct);

        var invokePayload = new
        {
            contract = typeof(IMemory).FullName,
            method = nameof(IMemory.Read),
            slot = IMemory.DefaultKey,
            argsJson = "[]",
        };

        // 1. Missing token -> 401 Unauthorized
        using var missingTokenResponse = await harness.KernelClient.PostAsJsonAsync("/edge/sandbox/invoke", invokePayload, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, missingTokenResponse.StatusCode);

        // 2. Forged token -> 401 Unauthorized
        using var forgedRequest = new HttpRequestMessage(HttpMethod.Post, "/edge/sandbox/invoke")
        {
            Content = JsonContent.Create(invokePayload),
        };
        forgedRequest.Headers.TryAddWithoutValidation("X-App-Token", "forged.token.value");
        forgedRequest.Headers.TryAddWithoutValidation("X-Brain-Id", harness.Scope);
        forgedRequest.Headers.TryAddWithoutValidation("X-App-Key", "memory-reader");
        using var forgedResponse = await harness.KernelClient.SendAsync(forgedRequest, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, forgedResponse.StatusCode);

        // 3. Valid token without AccessGate grant -> 403 Forbidden
        var tokens = harness.KernelServices.GetRequiredService<AppTokenService>();
        var ungrantedToken = tokens.Issue(harness.Scope, "ungranted-reader");
        using var ungrantedRequest = new HttpRequestMessage(HttpMethod.Post, "/edge/sandbox/invoke")
        {
            Content = JsonContent.Create(invokePayload),
        };
        ungrantedRequest.Headers.TryAddWithoutValidation("X-App-Token", ungrantedToken);
        ungrantedRequest.Headers.TryAddWithoutValidation("X-Brain-Id", harness.Scope);
        ungrantedRequest.Headers.TryAddWithoutValidation("X-App-Key", "ungranted-reader");
        using var ungrantedResponse = await harness.KernelClient.SendAsync(ungrantedRequest, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, ungrantedResponse.StatusCode);

        // 4. Valid scoped token with AccessGate grant -> 200 OK
        var grant = Grant.Tuple(
            $"brain:{harness.Scope}",
            "app:granted-reader",
            $"ai.memory/{harness.Scope}/*",
            GrantRelations.Run) with
        { Id = "grant-edge-memory-read" };
        using (var g = await harness.KernelClient.PostAsJsonAsync($"/brains/{harness.Scope}/grants", grant, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, g.StatusCode);
        }

        var grantedToken = tokens.IssueScoped(new BrainId(harness.Scope), "granted-reader", ["ai.memory"]);
        using var allowedRequest = new HttpRequestMessage(HttpMethod.Post, "/edge/sandbox/invoke")
        {
            Content = JsonContent.Create(invokePayload),
        };
        allowedRequest.Headers.TryAddWithoutValidation("X-App-Token", grantedToken);
        allowedRequest.Headers.TryAddWithoutValidation("X-Brain-Id", harness.Scope);
        allowedRequest.Headers.TryAddWithoutValidation("X-App-Key", "granted-reader");
        using var allowedResponse = await harness.KernelClient.SendAsync(allowedRequest, Ct);
        Assert.Equal(HttpStatusCode.OK, allowedResponse.StatusCode);

        // 5. Out-of-scope contract on scoped token -> 403 Forbidden
        using var outOfScopeRequest = new HttpRequestMessage(HttpMethod.Post, "/edge/sandbox/invoke")
        {
            Content = JsonContent.Create(new
            {
                contract = typeof(IFiles).FullName,
                method = nameof(IFiles.Find),
                slot = IFiles.DefaultKey,
                argsJson = "[\"*\"]",
            }),
        };
        outOfScopeRequest.Headers.TryAddWithoutValidation("X-App-Token", grantedToken);
        outOfScopeRequest.Headers.TryAddWithoutValidation("X-Brain-Id", harness.Scope);
        outOfScopeRequest.Headers.TryAddWithoutValidation("X-App-Key", "granted-reader");
        using var outOfScopeResponse = await harness.KernelClient.SendAsync(outOfScopeRequest, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, outOfScopeResponse.StatusCode);
    }

    [Fact]
    public async Task OutOfProcLocalSandboxCompilesAndExecutesBehaviorThroughAccessGate()
    {
        await using var harness = await DualServerHarness.StartAsync(Ct, withExternalSandboxUrl: false);
        var bridge = harness.KernelServices.GetRequiredService<ISandboxRuntimeBridge>();
        var executor = Assert.IsAssignableFrom<IBehaviorSandboxExecutor>(bridge);

        const string behaviorCode = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await foreach (var ev in Brain.On<MemoryGuardCheck>(ct: ct))
            {
                var episode = await memory.CaptureEpisode($"rule-{ev.Signal.Tag}", $"pid={Environment.ProcessId}");
                var snapshot = await memory.Read();
                await memory.RememberFact($"count-{ev.Signal.Tag}", $"episodes={snapshot.Episodes.Length}");
            }

            [Signal("memory.guard.check")]
            public sealed record MemoryGuardCheck(string Tag) : Signal;
            """;

        var compiled = AppPackageCompiler.Shared.CompileBehaviorScript("memory.guard", behaviorCode);
        Assert.True(compiled.Succeeded, string.Join("\n", compiled.Errors));

        var deploy = await executor.DeployBehaviorAsync(
            new BrainId(harness.Scope),
            "memory.guard",
            compiled.Capabilities.Sha256,
            compiled.AssemblyBytes,
            compiled.Capabilities.ScopedContracts,
            compiled.Capabilities.SubscribedSignals,
            Ct);
        Assert.True(deploy.Succeeded, deploy.Error);

        try
        {
            // 1. Fail-closed before any grants exist
            var ungranted = await executor.DispatchBehaviorSignalAsync(
                harness.Scope,
                "memory.guard",
                "memory.guard.check",
                "{\"tag\":\"m1\"}",
                Ct);
            Assert.NotNull(ungranted.Error);
            Assert.Contains("grant", ungranted.Error, StringComparison.OrdinalIgnoreCase);

            // Redeploy after fault so stream is active, then grant AccessGate permission
            var redeploy = await executor.DeployBehaviorAsync(
                new BrainId(harness.Scope),
                "memory.guard",
                compiled.Capabilities.Sha256,
                compiled.AssemblyBytes,
                compiled.Capabilities.ScopedContracts,
                compiled.Capabilities.SubscribedSignals,
                Ct);
            Assert.True(redeploy.Succeeded, redeploy.Error);

            var memoryGrant = Grant.Tuple(
                $"brain:{harness.Scope}",
                "app:script.memory.guard",
                $"ai.memory/{harness.Scope}/*",
                GrantRelations.Run) with
            { Id = "grant-memory-guard-default" };

            using (var g = await harness.KernelClient.PostAsJsonAsync($"/brains/{harness.Scope}/grants", memoryGrant, Ct))
            {
                Assert.Equal(HttpStatusCode.OK, g.StatusCode);
            }

            var granted = await executor.DispatchBehaviorSignalAsync(
                harness.Scope,
                "memory.guard",
                "memory.guard.check",
                "{\"tag\":\"m2\"}",
                Ct);
            Assert.True(granted.Handled, granted.Error);
            Assert.Null(granted.Error);

            var edge = harness.KernelServices.GetRequiredService<EdgeAuthority>();
            MemorySnapshot snapshot;
            using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(harness.Scope))))
            {
                var memory = SiloNeurons.Get<IMemory>(
                    harness.KernelServices,
                    new NeuronId(new BrainId(harness.Scope), "ai.memory", IMemory.DefaultKey));
                snapshot = await memory.Read();
            }

            var recorded = Assert.Single(snapshot.Episodes, e => e.Agent == "rule-m2");
            Assert.DoesNotContain($"pid={Environment.ProcessId}", recorded.Summary, StringComparison.Ordinal);
            Assert.Contains(snapshot.Facts, f => f.Subject == "count-m2" && f.Text.Contains("episodes=", StringComparison.Ordinal));

            // 3. Revoke grant and verify AccessGate fails closed again
            using (var revoke = await harness.KernelClient.PostAsJsonAsync($"/brains/{harness.Scope}/grants/revoke", new { id = memoryGrant.Id }, Ct))
            {
                revoke.EnsureSuccessStatusCode();
            }

            var revoked = await executor.DispatchBehaviorSignalAsync(
                harness.Scope,
                "memory.guard",
                "memory.guard.check",
                "{\"tag\":\"m3\"}",
                Ct);
            Assert.NotNull(revoked.Error);
            Assert.Contains("grant", revoked.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await executor.UnloadBehaviorAsync(harness.Scope, "memory.guard", Ct);
        }
    }

    [Fact]
    public async Task AppsImportEndpoint_HandlesOmittedCollectionsAndMissingFieldsWithoutInternalError()
    {
        await using var harness = await DualServerHarness.StartAsync(Ct, withExternalSandboxUrl: false);

        const string minimalBundleJson = """
            {
              "name": "minimal-import-app",
              "version": "1.0.0",
              "manifest": {
                "title": "Minimal Import",
                "description": "Omitted operations, settings, and slots"
              },
              "spec": "Minimal spec"
            }
            """;

        using var minimalRequest = new HttpRequestMessage(HttpMethod.Post, $"/brains/{harness.Scope}/apps/import")
        {
            Content = new StringContent(minimalBundleJson, Encoding.UTF8, "application/json"),
        };
        using var minimalResponse = await harness.KernelClient.SendAsync(minimalRequest, Ct);
        Assert.Equal(HttpStatusCode.OK, minimalResponse.StatusCode);

        const string missingManifestJson = """
            {
              "name": "broken-missing-manifest",
              "version": "1.0.0"
            }
            """;
        using var missingManifestRequest = new HttpRequestMessage(HttpMethod.Post, $"/brains/{harness.Scope}/apps/import")
        {
            Content = new StringContent(missingManifestJson, Encoding.UTF8, "application/json"),
        };
        using var missingManifestResponse = await harness.KernelClient.SendAsync(missingManifestRequest, Ct);
        Assert.True((int)missingManifestResponse.StatusCode is >= 400 and < 500, $"Expected 4xx for missing manifest, got {missingManifestResponse.StatusCode}");

        const string missingVersionJson = """
            {
              "name": "broken-missing-version",
              "manifest": {
                "title": "No Version",
                "description": "Missing version"
              }
            }
            """;
        using var missingVersionRequest = new HttpRequestMessage(HttpMethod.Post, $"/brains/{harness.Scope}/apps/import")
        {
            Content = new StringContent(missingVersionJson, Encoding.UTF8, "application/json"),
        };
        using var missingVersionResponse = await harness.KernelClient.SendAsync(missingVersionRequest, Ct);
        Assert.True((int)missingVersionResponse.StatusCode is >= 400 and < 500, $"Expected 4xx for missing version, got {missingVersionResponse.StatusCode}");
    }

    [Fact]
    public void LinuxLocalSandboxConfinementSpecEnforcesZeroNetworkBubblewrapUnshareNetAndZeroTcpListeners()
    {
        var tempAssemblyDir = Directory.CreateTempSubdirectory("intochat-sbx-it-asm-");
        var tempWorkDir = Directory.CreateTempSubdirectory("intochat-sbx-it-work-");
        try
        {
            var fakeAssembly = Path.Combine(tempAssemblyDir.FullName, "IntoChat.OS.Sandbox.dll");
            File.WriteAllText(fakeAssembly, string.Empty);

            var posixLaunch = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(fakeAssembly, tempAssemblyDir.FullName, isWindows: false);
            Assert.DoesNotContain("--urls", posixLaunch.Arguments);
            Assert.DoesNotContain("http://127.0.0.1:0", posixLaunch.Arguments);

            var edgeUds = IntoChat.OS.Host.Http.UnixSocketReadinessProbe.ToUnixUri(Path.Combine(tempWorkDir.FullName, "edge", "edge.sock"));
            var posixSpec = HttpSandboxRuntimeBridge.BuildLocalConfinementSpec(
                posixLaunch,
                fakeAssembly,
                tempAssemblyDir.FullName,
                tempWorkDir.FullName,
                enrollKey: "it-enroll",
                kernelCallbackUrl: edgeUds,
                sandboxId: "sandbox-zero-net-it",
                isWindows: false);

            Assert.Equal(IntoChat.OS.Host.Execution.NetworkPolicy.None, posixSpec.Network);
            Assert.False(posixSpec.CleanEnvironment.ContainsKey("ASPNETCORE_URLS"));
            Assert.True(posixSpec.CleanEnvironment.ContainsKey("SANDBOX_UNIX_SOCKET"));

            var bwrapArgs = IntoChat.OS.Host.Execution.PosixSandboxCommandBuilder.BuildBubblewrapArguments(posixSpec);
            Assert.Contains("--unshare-net", bwrapArgs);
            Assert.DoesNotContain("/etc/resolv.conf", bwrapArgs);
        }
        finally
        {
            TempDirectory.DeleteIfPresent(tempAssemblyDir.FullName);
            TempDirectory.DeleteIfPresent(tempWorkDir.FullName);
        }
    }

    private sealed class DualServerHarness : IAsyncDisposable
    {
        private readonly WebApplication? _sandboxApp;
        private readonly WebApplication _kernelApp;
        private readonly PortLease _ports;
        private readonly string _homeDir;

        private DualServerHarness(
            WebApplication? sandboxApp,
            WebApplication kernelApp,
            HttpClient kernelClient,
            PortLease ports,
            string homeDir,
            string scope)
        {
            _sandboxApp = sandboxApp;
            _kernelApp = kernelApp;
            KernelClient = kernelClient;
            _ports = ports;
            _homeDir = homeDir;
            Scope = scope;
        }

        public HttpClient KernelClient { get; }
        public IServiceProvider KernelServices => _kernelApp.Services;
        public string Scope { get; }

        public static async Task<DualServerHarness> StartAsync(CancellationToken ct, bool withExternalSandboxUrl = true)
        {
            var enrollKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var signingMaterial = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var homeDir = Path.Combine(Path.GetTempPath(), "intochat-os-sandbox-it-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(homeDir);

            var ports = PortReservation.ReservePair();
            WebApplication? sandboxApp = null;
            WebApplication? kernelApp = null;
            HttpClient? kernelClient = null;
            try
            {
                sandboxApp = withExternalSandboxUrl ? await StartSandboxWorkerAsync(enrollKey, ct) : null;
                var sandboxUrl = sandboxApp?.Urls.First() ?? string.Empty;

                var kernelBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = "Development",
                    ApplicationName = typeof(OperatingSystemModules).Assembly.GetName().Name,
                    ContentRootPath = Path.GetTempPath(),
                });
                kernelBuilder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
                kernelBuilder.WebHost.UseUrls("http://127.0.0.1:0");

                var sandboxOptionsPrefix = ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName);
                var config = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                    [IntoChatOSNames.HomeKey] = homeDir,
                    [MachineHosting.IdFileKey] = Path.Combine(homeDir, "machine-id"),
                    [IntoChatOSNames.ShellEnabledKey] = "false",
                    [IntoChatOSNames.FrontEnabledKey] = "false",
                    [AuthKeys.Posture] = "Open",
                    [TopologyContext.SiloPortKey] = ports.SiloPort.ToString(CultureInfo.InvariantCulture),
                    [$"{sandboxOptionsPrefix}:EnrollKey"] = enrollKey,
                    [$"{sandboxOptionsPrefix}:TokenSigningMaterial"] = signingMaterial,
                };
                if (!string.IsNullOrEmpty(sandboxUrl))
                {
                    config[$"{sandboxOptionsPrefix}:Url"] = sandboxUrl;
                }
                kernelBuilder.Configuration.AddInMemoryCollection(config);

                LocalRunDefaults.Apply(kernelBuilder.Configuration);
                OsModule[] modules =
                [
                    .. OperatingSystemModules.InProcessModules,
                ];
                kernelBuilder.AddIntoChatOSServer(server => server.AddOperatingSystem(modules));

                kernelApp = kernelBuilder.Build();
                kernelApp.MapIntoChatOSServer();
                await kernelApp.StartAsync(ct);

                var kernelUrl = kernelApp.Urls.First();
                kernelApp.Services.GetRequiredService<IOptions<SandboxOptions>>().Value.KernelCallbackUrl = kernelUrl;

                kernelClient = new HttpClient { BaseAddress = new Uri(kernelUrl, UriKind.Absolute) };
                var presence = kernelApp.Services.GetRequiredService<IPresenceProof>();
                kernelClient.DefaultRequestHeaders.Add(IntoChat.OS.Modules.Identity.Contracts.Accounts.PresenceProof.HeaderName, presence.Token);
                var scope = DigitalBrain.Brains.BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

                await AsyncWait.EventuallyAsync(
                    async () =>
                    {
                        try
                        {
                            using var readyRes = await kernelClient.GetAsync("/ready", ct);
                            return readyRes.IsSuccessStatusCode;
                        }
                        catch (HttpRequestException)
                        {
                            return false;
                        }
                    },
                    timeout: TimeSpan.FromSeconds(30),
                    message: $"Kernel server at '{kernelUrl}' did not become ready within 30 seconds.",
                    ct: ct);

                return new DualServerHarness(sandboxApp, kernelApp, kernelClient, ports, homeDir, scope);
            }
            catch
            {
                kernelClient?.Dispose();
                if (kernelApp is not null)
                {
                    await kernelApp.DisposeAsync();
                }

                if (sandboxApp is not null)
                {
                    await sandboxApp.DisposeAsync();
                }

                ports.Dispose();
                DeleteDirectoryIfPresent(homeDir);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                KernelClient.Dispose();
                try
                {
                    await _kernelApp.StopAsync();
                }
                finally
                {
                    await _kernelApp.DisposeAsync();
                }

                if (_sandboxApp is not null)
                {
                    try
                    {
                        await _sandboxApp.StopAsync();
                    }
                    finally
                    {
                        await _sandboxApp.DisposeAsync();
                    }
                }
            }
            finally
            {
                _ports.Dispose();
                DeleteDirectoryIfPresent(_homeDir);
            }
        }

        private static async Task<WebApplication> StartSandboxWorkerAsync(string enrollKey, CancellationToken ct)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(SandboxEndToEndIntegrationFacts).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient("SandboxKernel");
            builder.Services.AddSingleton(sp => new AppSandboxHost(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("SandboxKernel"),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<AppSandboxHost>>()));

            var app = builder.Build();
            app.MapGet("/health", (AppSandboxHost host) => Results.Ok(new { status = "ok", loadedApps = host.LoadedAppCount }));

            var enrollKeyBytes = Encoding.UTF8.GetBytes(enrollKey);
            var apps = app.MapGroup("/apps");
            apps.AddEndpointFilter(async (context, next) =>
            {
                if (!context.HttpContext.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var provided)
                    || provided.Count != 1)
                {
                    return Results.Unauthorized();
                }

                var providedBytes = Encoding.UTF8.GetBytes(provided[0] ?? string.Empty);
                if (providedBytes.Length != enrollKeyBytes.Length
                    || !CryptographicOperations.FixedTimeEquals(providedBytes, enrollKeyBytes))
                {
                    return Results.Unauthorized();
                }

                return await next(context).ConfigureAwait(false);
            });

            apps.MapPost("/deploy", async (DeployAppRequest req, AppSandboxHost host, CancellationToken reqCt)
                => Results.Ok(await host.DeployAsync(req, reqCt).ConfigureAwait(false)));

            apps.MapPost("/dispatch", async (DispatchAppRequest req, AppSandboxHost host, CancellationToken reqCt) =>
            {
                try
                {
                    return Results.Ok(await host.DispatchAsync(req, reqCt).ConfigureAwait(false));
                }
                catch (KeyNotFoundException ex)
                {
                    return Results.NotFound(new { error = ex.Message });
                }
            });

            apps.MapPost("/unload", async (UnloadAppRequest req, AppSandboxHost host, CancellationToken reqCt)
                => Results.Ok(await host.UnloadAsync(req.BrainId, req.AppKey, reqCt).ConfigureAwait(false)));

            await app.StartAsync(ct);
            return app;
        }
    }

    private static void DeleteDirectoryIfPresent(string path)
        => DigitalBrain.Testing.TempDirectory.DeleteIfPresent(path);
}

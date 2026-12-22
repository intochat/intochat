using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.Composition.Machine;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Tests.Integration.Modules.Roslyn;

public sealed class RoslynSandboxBridgeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RoslynAndCodeGraphNeuronsServeOpenSearchOutlineCallersAndCheckedEditsThroughJailedSandboxWorker()
    {
        await using var harness = await RoslynSandboxHarness.StartAsync(Ct);
        var edge = harness.KernelServices.GetRequiredService<EdgeAuthority>();
        var scopeBrain = new BrainId(harness.Scope);

        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, scopeBrain)))
        {
            // 1. Verify CodeGraphNeuron + CodeGraphTools MCP over out-of-process IntoChat.OS.Sandbox UDS worker
            var codeGraph = SiloNeurons.Get<ICodeGraph>(
                harness.KernelServices,
                new NeuronId(scopeBrain, "roslyn.codegraph", ICodeGraph.DefaultKey));

            var indexStatus = await codeGraph.IndexRepository("sample-repo", force: true, Ct);
            Assert.True(indexStatus.FileCount >= 2);
            Assert.True(indexStatus.SymbolCount >= 3);

            var symbolHits = await codeGraph.SearchSymbols("sample-repo", "OrderCalculator", limit: 10, Ct);
            Assert.Contains(symbolHits.Symbols, static s => s.Name == "OrderCalculator" && s.Kind == "class");

            var outline = await codeGraph.FileOutline("sample-repo", "src/OrderCalculator.cs", Ct);
            Assert.Contains(outline.Members, static m => m.Name == "ComputeTotal");

            var callers = await codeGraph.FindCallers("sample-repo", "ApplyTax", limit: 10, Ct);
            Assert.Contains(callers.Callers, static c => c.CallerSymbol.Contains("ComputeTotal", StringComparison.Ordinal));

            // Exercise CodeGraphTools MCP surface directly through NeuronProxies
            var httpContext = new DefaultHttpContext { RequestServices = harness.KernelServices };
            var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
            var mcpCaller = ActivatorUtilities.CreateInstance<McpCaller>(harness.KernelServices, httpAccessor);
            var mcpTools = new CodeGraphTools(
                harness.KernelServices.GetRequiredService<DigitalBrain.Neurons.INeuronProxies>(),
                mcpCaller,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<CodeGraphTools>.Instance);
            var mcpSearch = await mcpTools.Search("sample-repo", "ComputeTotal", limit: 10, Ct);
            Assert.NotEqual(true, mcpSearch.IsError);

            // 2. Verify RoslynNeuron (microsoft.roslyn) Open, Read, FindSymbols, CheckEdits, and CommitEdits
            var roslyn = SiloNeurons.Get<IRoslyn>(
                harness.KernelServices,
                new NeuronId(scopeBrain, "microsoft.roslyn", "sandbox-test-ws"));

            var receipt = await roslyn.Open(new OpenWorkspace(harness.SampleRepoDir));
            Assert.Equal(1L, receipt.Generation);

            var snapshot = await roslyn.Read();
            Assert.Equal(WorkspacePhase.Ready, snapshot.Phase);
            Assert.True(snapshot.DocumentCount >= 2);

            var foundSymbols = await roslyn.FindSymbols(new SymbolSearch(Query: "ComputeTotal"), Ct);
            var computeSymbol = Assert.Single(foundSymbols.Items, static s => s.Name == "ComputeTotal");

            var edits = new[]
            {
                new EditRequest(
                    Kind: EditKind.InsertMember,
                    SymbolId: computeSymbol.Id,
                    Source: "public decimal ComputeDiscounted(decimal subtotal, decimal discount) => subtotal - discount;"),
            };

            var check = await roslyn.CheckEdits(edits, Ct);
            Assert.False(check.HasErrors, check.Detail);
            Assert.Contains("ComputeDiscounted", check.Diff, StringComparison.Ordinal);

            var commit = await roslyn.CommitEdits(edits, Ct);
            Assert.False(commit.HasErrors, commit.Detail);
            Assert.NotEmpty(commit.WrittenPaths);

            var onDisk = await File.ReadAllTextAsync(Path.Combine(harness.SampleRepoDir, "src", "OrderCalculator.cs"), Ct);
            Assert.Contains("ComputeDiscounted", onDisk, StringComparison.Ordinal);

            // 3. Verify IWorktreeRoslyn proxy over out-of-process Sandbox worker
            var worktreeRoslyn = harness.KernelServices.GetRequiredService<IWorktreeRoslyn>();
            var wtSymbols = await worktreeRoslyn.InspectSymbolsAsync(harness.SampleRepoDir, ct: Ct);
            Assert.Contains(wtSymbols, static s => s.Name == "OrderCalculator" && s.Members.Contains("ComputeDiscounted"));

            // 4. Verify SandboxBridgeBehaviorScriptCompiler + PeMetadataSafetyVerifier over out-of-process /compiler/compile
            var scriptCompiler = harness.KernelServices.GetRequiredService<IBehaviorScriptCompiler>();
            var compiledScript = await scriptCompiler.CompileBehaviorScriptAsync(
                "sandbox-compile-verify",
                """
                using IntoChat.OS.Modules.AI.Memory;

                var mem = Brain.Get<IMemory>();
                await foreach (var _ in Brain.On<DigitalBrain.Time.Tick>(ct: ct))
                {
                    await mem.CaptureEpisode("compiler-test", "ok", importance: 3);
                }
                """,
                Ct);
            Assert.True(compiledScript.Succeeded, string.Join("; ", compiledScript.Errors));
            Assert.NotEmpty(compiledScript.AssemblyBytes);
            Assert.Empty(PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiledScript.AssemblyBytes));
            Assert.Contains("ai.memory", compiledScript.Capabilities.ScopedContracts);
        }
    }

    private sealed class RoslynSandboxHarness : IAsyncDisposable
    {
        private readonly WebApplication _sandboxApp;
        private readonly WebApplication _kernelApp;
        private readonly string _rootDir;
        private readonly int _siloPort;

        private RoslynSandboxHarness(
            WebApplication sandboxApp,
            WebApplication kernelApp,
            string rootDir,
            string sampleRepoDir,
            string scope,
            int siloPort)
        {
            _sandboxApp = sandboxApp;
            _kernelApp = kernelApp;
            _rootDir = rootDir;
            SampleRepoDir = sampleRepoDir;
            Scope = scope;
            _siloPort = siloPort;
        }

        public IServiceProvider KernelServices => _kernelApp.Services;
        public string SampleRepoDir { get; }
        public string Scope { get; }

        public static async Task<RoslynSandboxHarness> StartAsync(CancellationToken ct)
        {
            var rootDir = Path.Combine(Path.GetTempPath(), "ic-roslyn-uds-" + Guid.NewGuid().ToString("N")[..10]);
            var homeDir = Path.Combine(rootDir, "home");
            var runDir = Path.Combine(rootDir, "run");
            var sampleRepoDir = Path.Combine(rootDir, "sample-repo");
            Directory.CreateDirectory(homeDir);
            Directory.CreateDirectory(runDir);
            Directory.CreateDirectory(Path.Combine(sampleRepoDir, "src"));

            await File.WriteAllTextAsync(
                Path.Combine(sampleRepoDir, "SampleRepo.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """,
                ct);

            await File.WriteAllTextAsync(
                Path.Combine(sampleRepoDir, "src", "TaxPolicy.cs"),
                """
                namespace SampleRepo;

                public static class TaxPolicy
                {
                    public static decimal ApplyTax(decimal subtotal, decimal rate) => subtotal + (subtotal * rate);
                }
                """,
                ct);

            await File.WriteAllTextAsync(
                Path.Combine(sampleRepoDir, "src", "OrderCalculator.cs"),
                """
                namespace SampleRepo;

                public sealed class OrderCalculator
                {
                    public decimal ComputeTotal(decimal subtotal) => TaxPolicy.ApplyTax(subtotal, 0.20m);
                }
                """,
                ct);

            var kernelSock = Path.Combine(runDir, "neurons.sock");
            var edgeSock = Path.Combine(runDir, "edge.sock");
            var workerSock = Path.Combine(runDir, "worker.sock");
            var enrollKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var signingMaterial = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var siloPort = ReserveEphemeralPort();

            WebApplication? sandboxApp = null;
            WebApplication? kernelApp = null;
            try
            {
                sandboxApp = await StartUnixSandboxWorkerAsync(workerSock, edgeSock, enrollKey, [sampleRepoDir], ct);

                var kernelBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = "Development",
                    ApplicationName = typeof(OperatingSystemModules).Assembly.GetName().Name,
                    ContentRootPath = rootDir,
                });
                kernelBuilder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");

                var sandboxSection = ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName);
                var roslynSection = ModuleConfiguration.ModuleOptionsSection("roslyn");
                var config = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                    [IntoChatOSNames.BootModeKey] = "ephemeral",
                    [IntoChatOSNames.CustodyConfigurationKey] = "EphemeralRam",
                    [IntoChatOSNames.SocketPathKey] = kernelSock,
                    [IntoChatOSNames.HomeKey] = homeDir,
                    [MachineHosting.IdFileKey] = Path.Combine(homeDir, "machine-id"),
                    [IntoChatOSNames.ShellEnabledKey] = "false",
                    [IntoChatOSNames.FrontEnabledKey] = "false",
                    [AuthKeys.Posture] = "Open",
                    [TopologyContext.SiloPortKey] = siloPort.ToString(CultureInfo.InvariantCulture),
                    [$"{sandboxSection}:EnrollKey"] = enrollKey,
                    [$"{sandboxSection}:TokenSigningMaterial"] = signingMaterial,
                    [$"{sandboxSection}:Url"] = UnixSocketReadinessProbe.ToUnixUri(workerSock),
                    [$"{sandboxSection}:EdgeUnixSocketPath"] = edgeSock,
                    [$"{roslynSection}:AllowedRoots:0"] = sampleRepoDir,
                    [$"{roslynSection}:Repositories:sample-repo"] = sampleRepoDir,
                };
                kernelBuilder.Configuration.AddInMemoryCollection(config);
                LocalRunDefaults.Apply(kernelBuilder.Configuration);
                KernelHost.ConfigureSovereignUnixSocketKestrel(kernelBuilder, IntoChatOSNames.TopologySovereign);

                OsModule[] modules = [.. OperatingSystemModules.InProcessModules];
                kernelBuilder.AddIntoChatOSServer(server => server.AddOperatingSystem(modules));

                kernelApp = kernelBuilder.Build();
                kernelApp.MapIntoChatOSServer();
                await kernelApp.StartAsync(ct);

                Assert.True(await UnixSocketReadinessProbe.WaitUntilListeningAsync(kernelSock, TimeSpan.FromSeconds(15), ct));
                Assert.True(await UnixSocketReadinessProbe.WaitUntilListeningAsync(workerSock, TimeSpan.FromSeconds(15), ct));

                var scope = DigitalBrain.Brains.BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;
                return new RoslynSandboxHarness(sandboxApp, kernelApp, rootDir, sampleRepoDir, scope, siloPort);
            }
            catch
            {
                if (kernelApp is not null) { await kernelApp.DisposeAsync(); }
                if (sandboxApp is not null) { await sandboxApp.DisposeAsync(); }
                TryDeleteDirectory(rootDir);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                try { await _kernelApp.StopAsync(); }
                finally { await _kernelApp.DisposeAsync(); }

                try { await _sandboxApp.StopAsync(); }
                finally { await _sandboxApp.DisposeAsync(); }
            }
            finally
            {
                _ = _siloPort;
                TryDeleteDirectory(_rootDir);
            }
        }

        private static async Task<WebApplication> StartUnixSandboxWorkerAsync(
            string workerSocketPath,
            string kernelEdgeSocketPath,
            string enrollKey,
            string[] allowedRoots,
            CancellationToken ct)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(RoslynSandboxBridgeFacts).Assembly.GetName().Name,
                ContentRootPath = Path.GetDirectoryName(workerSocketPath)!,
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            builder.WebHost.UseUrls();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.ListenUnixSocket(workerSocketPath, static listen => listen.Protocols = HttpProtocols.Http1AndHttp2);
            });

            builder.Services.AddHttpClient("SandboxKernel", static client => client.BaseAddress = new Uri("http://localhost", UriKind.Absolute))
                .ConfigurePrimaryHttpMessageHandler(() => Egress.UnixSocketHandler(kernelEdgeSocketPath));
            builder.Services.AddSingleton(sp => new AppSandboxHost(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("SandboxKernel"),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<AppSandboxHost>>()));
            builder.Services.AddSingleton(_ => SandboxScriptCompiler.Shared);
            builder.Services.AddSingleton<SandboxRoslynHost>(sp => new SandboxRoslynHost(
                loggerFactory: sp.GetRequiredService<ILoggerFactory>(),
                explicitSandboxRoots: allowedRoots,
                scriptCompiler: sp.GetRequiredService<SandboxScriptCompiler>()));
            builder.Services.ConfigureHttpJsonOptions(static options =>
            {
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, RoslynWireJsonContext.Default);
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxWireJsonContext.Default);
            });

            var app = builder.Build();
            var enrollKeyBytes = Encoding.UTF8.GetBytes(enrollKey);

            static void RequireEnrollKey(Microsoft.AspNetCore.Routing.RouteGroupBuilder group, byte[] expectedBytes)
            {
                group.AddEndpointFilter(async (context, next) =>
                {
                    if (!context.HttpContext.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var provided)
                        || provided.Count != 1)
                    {
                        return Results.Unauthorized();
                    }

                    var providedBytes = Encoding.UTF8.GetBytes(provided[0] ?? string.Empty);
                    if (providedBytes.Length != expectedBytes.Length
                        || !CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes))
                    {
                        return Results.Unauthorized();
                    }

                    return await next(context).ConfigureAwait(false);
                });
            }

            var compiler = app.MapGroup("/compiler");
            RequireEnrollKey(compiler, enrollKeyBytes);
            compiler.MapPost("/compile", (CompileScriptWireRequest request, SandboxScriptCompiler svc) =>
                Results.Json(svc.Compile(request), SandboxWireJsonContext.Default.CompileScriptWireResponse));

            var roslyn = app.MapGroup("/roslyn");
            RequireEnrollKey(roslyn, enrollKeyBytes);
            roslyn.MapPost("/{operation}", (string operation, HttpContext http, SandboxRoslynHost host, CancellationToken token) =>
                host.DispatchHttpAsync(operation, http, token));

            await app.StartAsync(ct);
            return app;
        }

        private static int ReserveEphemeralPort()
        {
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch
            {
            }
        }
    }
}

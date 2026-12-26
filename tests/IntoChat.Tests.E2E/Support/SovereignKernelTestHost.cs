using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Capabilities.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Neurons;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using IntoChat.Testing;
using IntoChat.Aspire;
using IntoChat.Aspire.Screens;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody.Ephemeral;
using IntoChat.Host.Strategies;
using IntoChat.Kernel;
using IntoChat.Sdk.AI.Inference;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Software.Marketplace.Contracts.Behaviors;
using IntoChat.Devices;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Identity.Accounts;
using IntoChat.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Support;

internal sealed class SovereignKernelTestHost : IAsyncDisposable
{
    public const string DefaultLocalChatModelId = "qwen2.5-coder-14b-uncensored";
    public const string DefaultEmbedModelId = "embeddinggemma";

    private static readonly SemaphoreSlim AmnesicHostGate = new(1, 1);
    private readonly WebApplication _app;
    private readonly bool _holdsAmnesicGate;

    private SovereignKernelTestHost(WebApplication app, Uri baseUri, string? presenceToken, string ownerBrainId, bool holdsAmnesicGate)
    {
        _app = app;
        BaseUri = baseUri;
        PresenceToken = presenceToken;
        OwnerBrain = new BrainId(ownerBrainId);
        _holdsAmnesicGate = holdsAmnesicGate;
    }

    public Uri BaseUri { get; }
    public string? PresenceToken { get; }
    public IServiceProvider Services => _app.Services;
    public BrainId OwnerBrain { get; }

    public IDisposable EnterOwner(string? name = null, string? account = null)
        => EnterBrainOwner(name ?? AccountSession.DefaultLogin, account ?? AccountSession.DefaultLogin, OwnerBrain);

    public IDisposable EnterBrainOwner(string name, string account, BrainId brainId)
    {
        var edge = Services.GetRequiredService<CallerAuthority>();
        return edge.Enter(edge.Person(name, account, brainId));
    }

    public TNeuron GetNeuron<TNeuron>(BrainId brainId, string key) where TNeuron : class
    {
        var proxies = Services.GetRequiredService<INeuronProxies>();
        var neuronType = PlainNeuronContracts.TypeOf(typeof(TNeuron))
            ?? throw new InvalidOperationException($"Unknown neuron contract {typeof(TNeuron).Name}");
        return proxies.Get<TNeuron>(new NeuronId(brainId, neuronType, key));
    }

    public TNeuron GetOwnerNeuron<TNeuron>(BrainId brainId, string key, string? accountName = null) where TNeuron : class
    {
        var edge = Services.GetRequiredService<CallerAuthority>();
        using var _ = edge.Enter(edge.Person(accountName ?? AccountSession.DefaultLogin, "Owner", brainId));
        return GetNeuron<TNeuron>(brainId, key);
    }

    public Task<McpClient> CreateLoopbackMcpClientAsync(CancellationToken ct)
    {
        var token = PresenceToken ?? throw new InvalidOperationException("No presence token available for loopback MCP client.");
        var http = new HttpClient { BaseAddress = BaseUri, Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.TryAddWithoutValidation(PresenceProof.HeaderName, token);
        return McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(BaseUri, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                http,
                ownsHttpClient: true),
            cancellationToken: ct);
    }

    public static async Task<T> CallMcpJsonAsync<T>(
        McpClient client,
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(toolName, arguments, cancellationToken: ct).ConfigureAwait(false);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{toolName}' failed: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{toolName}' returned empty response.");
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException($"Failed to deserialize '{toolName}' response: {text}");
    }

    public static async Task<SovereignKernelTestHost> StartAsync(
        string homePath,
        string? presenceFileOverride = null,
        string? ownerBrainId = null,
        bool useInProcessRoslyn = false,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyDictionary<string, string?>? extraConfig = null,
        CancellationToken ct = default)
    {
        var isAmnesic = SovereignHome.IsAmnesicToken(homePath);
        if (isAmnesic)
        {
            await AmnesicHostGate.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(KernelHost).Assembly.FullName,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var userIntoChatRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".intochat");
            var devicesSection = SoftwareConfiguration.Section("intochat", "assistant") + ":Devices";
            var configMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [IntoChatOSNames.HomeKey] = homePath,
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.LocalModelKey] = DefaultLocalChatModelId,
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "false",
                ["OrleansDashboard:Enabled"] = "false",
                ["IntoChatOS:OrleansDashboard:Enabled"] = "false",
                [$"{devicesSection}:Ollama:Enabled"] = "true",
                [$"{devicesSection}:Ollama:Endpoint"] = IntoChatOSNames.LocalOllamaEndpoint,
                [$"{devicesSection}:LlamaCpp:Enabled"] = "true",
                [$"{devicesSection}:LlamaCpp:ModelDirectory"] = Path.Combine(userIntoChatRoot, "models", "llama-cpp"),
                [$"{devicesSection}:LlamaCpp:BinaryDirectory"] = Path.Combine(userIntoChatRoot, "runtimes", "llama-cpp"),
                [$"{devicesSection}:FoundryLocal:Enabled"] = "false",
                [$"{devicesSection}:SherpaOnnx:Enabled"] = "false",
                [$"{SoftwareConfiguration.Section("intochat", "sandbox")}:Enabled"] = "false",
                [$"{SoftwareConfiguration.Section("intochat", "roslyn")}:Enabled"] = "false",
                [$"{SoftwareConfiguration.Section("intochat", "artcraft")}:Enabled"] = "false",
                [$"{SoftwareConfiguration.Section("intochat", "playwright")}:Enabled"] = "false",
                [$"{SoftwareConfiguration.Section("intochat", "postgres")}:Enabled"] = "false",
            };
            if (!string.IsNullOrWhiteSpace(presenceFileOverride))
            {
                configMap[PresenceProof.TokenFileConfigurationKey] = presenceFileOverride;
            }

            if (extraConfig is not null)
            {
                foreach (var kv in extraConfig)
                {
                    configMap[kv.Key] = kv.Value;
                }
            }

            builder.Configuration.AddInMemoryCollection(configMap);
            builder.AddIntoChatOSKernel();
            _ = useInProcessRoslyn;

            configureServices?.Invoke(builder.Services);
            var app = builder.Build();
            app.MapIntoChatOSKernel();
            try
            {
                await app.StartAsync(ct).ConfigureAwait(false);

                string? token = null;
                if (!isAmnesic)
                {
                    var presencePath = Path.Combine(homePath, "run", "presence");
                    token = await TestHome.ReadPresenceTokenAsync(presencePath, ct, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
                }

                var address = app.Services.GetRequiredService<IServer>()
                    .Features.Get<IServerAddressesFeature>()!
                    .Addresses
                    .First();

                return new SovereignKernelTestHost(app, new Uri(address), token, ownerBrainId ?? AccountSession.DefaultLogin, isAmnesic);
            }
            catch
            {
                await app.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch
        {
            if (isAmnesic)
            {
                AmnesicHostGate.Release();
            }

            throw;
        }
    }

    public static void WriteMetric(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        Console.WriteLine(line);
    }

    public static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static string? FindBuiltAotKernelExecutable(string repoRoot)
    {
        var candidates = new[]
        {
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.Kernel", "release_win-x64", "IntoChat.Kernel.exe"),
            Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.Kernel", "release_linux-x64", "IntoChat.Kernel"),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "release", "native", "IntoChat.Kernel.exe"),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "release", "native", "IntoChat.Kernel"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task<(int ExitCode, byte[] StdoutBytes, string Stderr)> RunCustodyCliAsync(
        string executablePath,
        string[] args,
        byte[] stdinBytes,
        string masterKeyBase64,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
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

        psi.Environment[IntoChatOSNames.MasterKeyEnvironmentVariable] = masterKeyBase64;
        psi.Environment["SPIKE_WINDOWS"] = "0";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {executablePath}");
        await proc.StandardInput.BaseStream.WriteAsync(stdinBytes, ct).ConfigureAwait(false);
        await proc.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
        proc.StandardInput.Close();

        using var ms = new MemoryStream();
        var stdoutTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        await stdoutTask.ConfigureAwait(false);
        return (proc.ExitCode, ms.ToArray(), await stderrTask.ConfigureAwait(false));
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_holdsAmnesicGate)
            {
                AmnesicHostGate.Release();
            }
        }
    }
}


using System.Net;
using System.Reflection;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp;

public static class McpHosting
{
    // What the watch below stamps as when no caller is stamped yet. It is not a guest tool.
    private const string SignalWatch = "a signal watch";
    internal const string OwnerPersonPath = "/mcp/owner-person";
    internal const string OwnerPersonEnvVar = "INTOCHAT_E2E_PERSON_MCP";
    private const string OwnerPersonCallerItemKey = "IntoChat.OS.Kernel.Mcp.OwnerPersonCaller";

    private sealed class OwnerPersonDoor
    {
        public static readonly OwnerPersonDoor Instance = new();
    }

    public static void AddIntoChatOSMcp(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeCapabilitySource, IntoChat.OS.Modules.Tools.ToolCapabilitySource>());
        services.AddIntoChatOSConnections();
        services.AddIdentity();
        services.AddLocalPlatformClients();
        // Each request is a tool call in the caller's brain; a harness may hand in its own brain instead.
        services.TryAddScoped<ISignalWatch>(provider =>
        {
            var caller = provider.GetService<ICallerAmbient>()?.Current ?? provider.GetRequiredService<McpCaller>().Stamp(SignalWatch);
            // A guest opens no signal watch, whichever way its caller was stamped.
            if (GuestSurface.Is(caller)) { throw new UnauthorizedAccessException($"A guest session cannot use {SignalWatch}."); }
            return provider.GetRequiredService<IIntoChatOSBrains>().Open(caller.Brain.Value);
        });
        services.TryAddSingleton<IBrainObserver>(IntoChat.OS.Kernel.Composition.Kernel.OsKernel.For);
        services.TryAddSingleton<IContractAssemblySource>(_ => new ModuleInventory(OperatingSystemModules.Modules));
        services.AddHttpContextAccessor();
        services.TryAddSingleton<McpCaller>();
        services.TryAddSingleton<Auth.InternalPageInspector>();
        services.TryAddScoped<NeuronSurface>();
        var mcpSerializerOptions = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
        mcpSerializerOptions.TypeInfoResolverChain.Insert(0, KernelMcpJsonContext.Default);
        var ownerPersonTools = CreateOwnerPersonTools(mcpSerializerOptions);
        services.AddMcpServer().WithHttpTransport(options =>
            {
                options.Stateless = true;
                options.ConfigureSessionOptions = (httpContext, serverOptions, cancellationToken) =>
                {
                    _ = cancellationToken;
                    if (TryGetOwnerPersonCaller(httpContext, out _))
                    {
                        var tools = new McpServerPrimitiveCollection<McpServerTool>(StringComparer.Ordinal);
                        if (serverOptions.ToolCollection is not null)
                        {
                            foreach (var tool in serverOptions.ToolCollection)
                            {
                                tools.TryAdd(tool);
                            }
                        }

                        foreach (var ownerTool in ownerPersonTools)
                        {
                            tools.TryAdd(ownerTool);
                        }

                        serverOptions.ToolCollection = tools;
                    }

                    return Task.CompletedTask;
                };
            })
            .WithTools<Tools.NeuronTools>(mcpSerializerOptions)
            .WithTools<Tools.ScreenTools>(mcpSerializerOptions)
            .WithTools<Tools.CodeGraphTools>(mcpSerializerOptions)
            .WithTools<Tools.InternalPageTools>(mcpSerializerOptions)
            .WithTools<McpCaller>(mcpSerializerOptions);
    }

    public static void MapIntoChatOSMcp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.McpPolicy)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: true));

        // The one door a /try guest has. The root /mcp map above is not one.
        BrainRouteGroups.Brain(app).MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.McpPolicy)
            .WithMetadata(GuestSurface.Door.Instance)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: false));

        // Loopback-only Development E2E owner-person seam; unmapped (404) outside Development or without INTOCHAT_E2E_PERSON_MCP=1.
        if (IsOwnerPersonMcpEnabled(app.Environment))
        {
            app.MapMcp(OwnerPersonPath)
                .WithMetadata(OwnerPersonDoor.Instance)
                .AddEndpointFilter(async (context, next) =>
                {
                    var http = context.HttpContext;
                    if (!IsDirectLoopbackRequest(http))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    if (http.RequestServices.GetService<ICallerAmbient>()?.Current is not { } caller)
                    {
                        return Results.Unauthorized();
                    }

                    if (GuestSurface.Is(caller))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    if (await BrainRouteGroups.Decide(http, caller.Brain.Value).ConfigureAwait(false) is { } denied)
                    {
                        return denied;
                    }

                    var stood = BrainRouteGroups.Stood(http, caller, caller.Brain.Value);
                    if (stood is null || !stood.IsOwnerPresent || !stood.IsPersonInPerson(caller.Brain))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    http.Items[OwnerPersonCallerItemKey] = stood;
                    var edge = http.RequestServices.GetRequiredService<EdgeAuthority>();
                    using (edge.Enter(stood))
                    {
                        return await next(context).ConfigureAwait(false);
                    }
                });
        }
    }

    private static async ValueTask<object?> EnterMcpAgentAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next,
        bool checkBrainDecision)
    {
        var http = context.HttpContext;
        var caller = http.RequestServices.GetService<ICallerAmbient>()?.Current
            ?? AccountSession.ResolveCaller(
                http,
                http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value);
        if (caller is null)
        {
            return Results.Unauthorized();
        }

        if (checkBrainDecision && await BrainRouteGroups.Decide(http, caller.Brain.Value).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var edge = http.RequestServices.GetRequiredService<EdgeAuthority>();
        using (edge.Enter(McpCaller.AsAgent(edge, caller)))
        {
            return await next(context).ConfigureAwait(false);
        }
    }

    internal static bool IsOwnerPersonMcpEnabled(IHostEnvironment environment)
        => environment.IsDevelopment()
            && string.Equals(Environment.GetEnvironmentVariable(OwnerPersonEnvVar), "1", StringComparison.Ordinal);

    internal static bool IsDirectLoopbackRequest(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (http.Connection.RemoteIpAddress is not { } remoteIp || !IsLoopbackAddress(remoteIp))
        {
            return false;
        }

        var headers = http.Request.Headers;
        return !headers.ContainsKey("X-Forwarded-For")
            && !headers.ContainsKey("X-Forwarded-Host")
            && !headers.ContainsKey("Forwarded");
    }

    internal static bool TryGetOwnerPersonCaller(HttpContext http, out Caller ownerPerson)
    {
        ArgumentNullException.ThrowIfNull(http);
        var environment = http.RequestServices.GetService<IHostEnvironment>();
        if (environment is not null
            && IsOwnerPersonMcpEnabled(environment)
            && http.GetEndpoint()?.Metadata.GetMetadata<OwnerPersonDoor>() is not null
            && IsDirectLoopbackRequest(http)
            && http.Items.TryGetValue(OwnerPersonCallerItemKey, out var value)
            && value is Caller stood
            && stood.IsOwnerPresent
            && stood.IsPersonInPerson(stood.Brain))
        {
            ownerPerson = stood;
            return true;
        }

        ownerPerson = null!;
        return false;
    }

    private static bool IsLoopbackAddress(IPAddress ip)
        => IPAddress.IsLoopback(ip) || (ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4()));

    private static McpServerTool[] CreateOwnerPersonTools(JsonSerializerOptions serializerOptions)
    {
        var toolOptions = new McpServerToolCreateOptions
        {
            SerializerOptions = serializerOptions,
        };
        return
        [
            .. typeof(Tools.ConfirmationTools)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(static method => method.IsDefined(typeof(McpServerToolAttribute), inherit: false))
                .Select(method => McpServerTool.Create(
                    method,
                    static request => ActivatorUtilities.CreateInstance<Tools.ConfirmationTools>(
                        request.Services ?? throw new InvalidOperationException("MCP request has no service provider.")),
                    toolOptions)),
        ];
    }
}

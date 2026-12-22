using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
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
using IntoChat.OS.Modules.Identity.Edge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp;

public static class McpHosting
{
    private const string SignalWatch = "a signal watch";

    public static void AddIntoChatOSMcp(this IServiceCollection services, IConfiguration? configuration = null)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeCapabilitySource, IntoChat.OS.Modules.Tools.ToolCapabilitySource>());
        services.AddIntoChatOSConnections();
        services.AddIdentity();
        services.AddLocalPlatformClients();
        RegisterSignalWatch(services);
        services.TryAddSingleton<IBrainObserver>(IntoChat.OS.Kernel.Composition.Kernel.OsKernel.For);
        services.TryAddSingleton<IContractAssemblySource>(_ => new ModuleInventory(OperatingSystemModules.Modules));
        services.AddHttpContextAccessor();
        services.TryAddSingleton<McpCaller>();
        services.TryAddSingleton<Auth.InternalPageInspector>();
        services.TryAddScoped<NeuronSurface>();
        RegisterMcpToolTypes(services);
        _ = configuration;
    }

    public static void MapIntoChatOSMcp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: true));

        BrainRouteGroups.Brain(app, beforeAdmission: RequireExistingBrainAsync).MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .WithMetadata(GuestSurface.Door.Instance)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: false));
    }

    private static void RegisterSignalWatch(IServiceCollection services)
        => services.TryAddScoped<ISignalWatch>(static provider =>
        {
            var caller = provider.GetService<ICallerAmbient>()?.Current ?? provider.GetRequiredService<McpCaller>().Stamp(SignalWatch);
            if (GuestSurface.Is(caller))
            {
                throw new UnauthorizedAccessException($"A guest session cannot use {SignalWatch}.");
            }

            return provider.GetRequiredService<IIntoChatOSBrains>().Open(caller.Brain.Value);
        });

    private static void RegisterMcpToolTypes(IServiceCollection services)
    {
        var mcpSerializerOptions = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
        mcpSerializerOptions.TypeInfoResolverChain.Insert(0, KernelMcpJsonContext.Default);

        _ = services.AddMcpServer().WithHttpTransport(options => options.Stateless = true)
            .WithTools<Tools.NeuronTools>(mcpSerializerOptions)
            .WithTools<Tools.ReactiveWaitTools>(mcpSerializerOptions)
            .WithTools<Tools.ScreenTools>(mcpSerializerOptions)
            .WithTools<Tools.CodebaseTools>(mcpSerializerOptions)
            .WithTools<Tools.CodeGraphTools>(mcpSerializerOptions)
            .WithTools<Tools.FlutterTools>(mcpSerializerOptions)
            .WithTools<Tools.ArtCraftTools>(mcpSerializerOptions)
            .WithTools<Tools.DevContainerTools>(mcpSerializerOptions)
            .WithTools<Tools.CiRunnerTools>(mcpSerializerOptions)
            .WithTools<Tools.TrainingGymTools>(mcpSerializerOptions)
            .WithTools<Tools.BrainEngineTools>(mcpSerializerOptions)
            .WithTools<Tools.InternalPageTools>(mcpSerializerOptions)
            .WithTools<McpCaller>(mcpSerializerOptions);
    }

    private static async ValueTask<IResult?> RequireExistingBrainAsync(HttpContext http)
    {
        if (http.Request.RouteValues["brainId"] is not string { Length: > 0 } brainId
            || http.RequestServices.GetService<INeuronProxies>() is not { } proxies)
        {
            return Results.NotFound();
        }

        try
        {
            _ = await proxies.Get<DigitalBrain.Brains.IBrain>(new BrainId(brainId)).Read().WaitAsync(http.RequestAborted).ConfigureAwait(false);
            return null;
        }
        catch (InvalidOperationException)
        {
            return Results.NotFound();
        }
    }

    private static async ValueTask<object?> EnterMcpAgentAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next,
        bool checkBrainDecision)
    {
        var http = context.HttpContext;
        var session = ResolveSession(http);
        if (session is null)
        {
            return Results.Unauthorized();
        }

        if (checkBrainDecision && await BrainRouteGroups.Decide(http, session.Caller.Brain.Value).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var edge = http.RequestServices.GetRequiredService<EdgeAuthority>();
        using (edge.Enter(McpCaller.Acting(edge, http, session)))
        {
            return await next(context).ConfigureAwait(false);
        }
    }

    private static EdgeSession? ResolveSession(HttpContext http)
    {
        var session = EdgeSession.Current(http);
        if (session is not null)
        {
            return session;
        }

        var options = http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value;
        _ = AccountSession.ResolveCaller(http, options);
        return EdgeSession.Current(http);
    }
}

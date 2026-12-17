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
    // What the watch below stamps as when no caller is stamped yet. It is not a guest tool.
    private const string SignalWatch = "a signal watch";

    public static void AddIntoChatOSMcp(this IServiceCollection services, IConfiguration? configuration = null)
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

        var server = services.AddMcpServer().WithHttpTransport(options => options.Stateless = true)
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
            .WithTools<Tools.InternalPageTools>(mcpSerializerOptions)
            .WithTools<McpCaller>(mcpSerializerOptions);

        // Confirmations ask a person in person, so they only compose on the local-dev loopback edge.
        if (bool.TryParse(configuration?[EdgeOptions.SectionName + ":TrustLoopbackAgents"], out var trustLoopback) && trustLoopback)
        {
            server.WithTools<Tools.ConfirmationTools>(mcpSerializerOptions);
        }
    }

    public static void MapIntoChatOSMcp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: true));

        // The one door a /try guest has. The root /mcp map above is not one.
        // The MCP brain route refuses unknown brains instead of admitting and auto-creating them: the loopback Open-posture
        // owner owns every existing brain, not arbitrary new ids a client names.
        BrainRouteGroups.Brain(app, beforeAdmission: RequireExistingBrainAsync).MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .WithMetadata(GuestSurface.Door.Instance)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: false));
    }

    // A brain exists once its brain neuron was created (by OwnerBootstrap, BrainBirths, an ephemeral mint or a non-MCP route
    // admission). The MCP brain route never creates one on first access: an unknown brain id is refused with 404.
    private static async ValueTask<IResult?> RequireExistingBrainAsync(HttpContext http)
    {
        if (http.Request.RouteValues["brainId"] is not string { Length: > 0 } brainId) { return Results.NotFound(); }
        if (http.RequestServices.GetService<INeuronProxies>() is not { } proxies) { return Results.NotFound(); }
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

    // The edge already proved the caller once (cookie scheme, LocalEdge scheme, or the AccountSession middleware).
    // This filter reads that session; it never re-authenticates.
    private static async ValueTask<object?> EnterMcpAgentAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next,
        bool checkBrainDecision)
    {
        var http = context.HttpContext;
        var session = EdgeSession.Current(http);
        if (session is null)
        {
            var options = http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value;
            _ = AccountSession.ResolveCaller(http, options);
            session = EdgeSession.Current(http);
        }

        if (session is null)
        {
            return Results.Unauthorized();
        }

        var caller = session.Caller;
        if (checkBrainDecision && await BrainRouteGroups.Decide(http, caller.Brain.Value).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var edge = http.RequestServices.GetRequiredService<EdgeAuthority>();
        // The dev loopback proof is the person at this machine, stood with the standing the membership decision proved (the same
        // stand the REST door gives), so [PersonOnly] confirmation gates hold. Every other proof is the assistant acting for the
        // session's person and never gains owner standing.
        var acting = McpCaller.Acting(edge, http, session);
        using (edge.Enter(acting))
        {
            return await next(context).ConfigureAwait(false);
        }
    }
}

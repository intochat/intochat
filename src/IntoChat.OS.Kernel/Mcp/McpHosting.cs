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
        BrainRouteGroups.Brain(app).MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .WithMetadata(GuestSurface.Door.Instance)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: false));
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
        // The dev loopback proof is the person at this machine: keep the person so [PersonOnly] gates hold.
        // Every other proof is the assistant acting for the session's person.
        var acting = session.Proof == CallerProofKinds.Loopback ? caller : McpCaller.AsAgent(edge, caller);
        using (edge.Enter(acting))
        {
            return await next(context).ConfigureAwait(false);
        }
    }
}

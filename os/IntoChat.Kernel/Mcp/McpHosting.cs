using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Neurons;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Signals.Watch;
using IntoChat.Host.Modules;
using Microsoft.Software.Orleans.Kernel;
using IntoChat.Identity.Accounts;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Edge;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol;

using IntoChat.Kernel.Platform;
using Microsoft.Extensions.Options;
namespace IntoChat.Kernel.Mcp;

public static class McpHosting
{
    private const string SignalWatch = "a signal watch";

    public static void AddIntoChatOSMcp(this IServiceCollection services, IConfiguration? configuration = null)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeCapabilitySource, IntoChat.Tools.ToolCapabilitySource>());
        services.AddIdentity();
        services.AddLocalPlatformClients();
        RegisterSignalWatch(services);
        services.TryAddSingleton<IBrainObserver>(OsKernel.For);
        services.TryAddSingleton<IContractAssemblySource>(_ => new ModuleInventory(RuntimeModules.All));
        services.AddHttpContextAccessor();
        services.TryAddSingleton<McpCaller>();
        services.TryAddSingleton<SoftwareMcpCatalog>();
        services.TryAddScoped<NeuronSurface>();
        RegisterMcpToolTypes(services);
        _ = configuration;
    }

    public static void MapIntoChatOSMcp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // RFC 9728 OAuth 2.0 Protected Resource Metadata for remote MCP clients (AOT-safe)
        app.MapGet("/.well-known/oauth-protected-resource", (HttpContext http) =>
        {
            var origin = $"{http.Request.Scheme}://{http.Request.Host}";
            var escaped = JsonEncodedText.Encode(origin).Value;
            var json = $"{{\"resource\":\"{escaped}/mcp\",\"authorization_servers\":[\"{escaped}\"],\"scopes_supported\":[\"intochat.mcp\"],\"bearer_methods_supported\":[\"header\"]}}";
            return Results.Content(json, "application/json");
        }).AllowAnonymous();

        app.Use(async (http, next) =>
        {
            if (http.Request.Path.StartsWithSegments("/brains", out var rest)
                && rest.Value is { Length: > 1 } rawTail)
            {
                var tail = rawTail.TrimEnd('/');
                if (tail[1..].Split('/') is [var brainSegment, var door, ..] segments
                    && segments.Length <= 3
                    && string.Equals(door, "mcp", StringComparison.OrdinalIgnoreCase))
                {
                    if (BrainId.IsValid(brainSegment))
                    {
                        http.Request.RouteValues["brainId"] = brainSegment;
                        if (await RequireExistingBrainAsync(http).ConfigureAwait(false) is { } refused)
                        {
                            await refused.ExecuteAsync(http).ConfigureAwait(false);
                            return;
                        }
                    }
                }
            }

            await next(http).ConfigureAwait(false);
        });

        app.MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: true));

        app.MapMcp(SoftwareMcpProxy.RouteSuffix)
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .AddEndpointFilter(SoftwareMcpProxy.RequireSoftwareAsync)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: true));

        BrainRouteGroups.Brain(app, beforeAdmission: RequireExistingBrainAsync).MapMcp("/mcp")
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .WithMetadata(GuestSurface.Door.Instance)
            .AddEndpointFilter((context, next) => EnterMcpAgentAsync(context, next, checkBrainDecision: false));

        BrainRouteGroups.Brain(app, beforeAdmission: RequireExistingBrainAsync).MapMcp(SoftwareMcpProxy.RouteSuffix)
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .AddEndpointFilter(SoftwareMcpProxy.RequireSoftwareAsync)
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

        _ = services.AddMcpServer().WithHttpTransport(static options =>
            {
                options.Stateless = true;
                options.ConfigureSessionOptions = SoftwareMcpProxy.ConfigureAsync;
            })
            .WithTools<Tools.NeuronTools>(mcpSerializerOptions)
            .WithTools<Tools.SignalTools>(mcpSerializerOptions)
            .WithTools<Tools.ScreenTools>(mcpSerializerOptions)
            .WithTools<Tools.ArtCraftMcpTools>(mcpSerializerOptions)
            .WithTools<Tools.SoftwareMcpTools>(mcpSerializerOptions)
            .WithTools<McpCaller>(mcpSerializerOptions);
    }

    private static async ValueTask<IResult?> RequireExistingBrainAsync(HttpContext http)
    {
        if (http.Request.RouteValues["brainId"] is not string { Length: > 0 } brainId)
        {
            return Results.NotFound();
        }

        if (http.RequestServices.GetService<IIdentityClient>() is { } identity)
        {
            if (await identity.BrainExists(brainId).WaitAsync(http.RequestAborted).ConfigureAwait(false))
            {
                return null;
            }

            if (await TryAutoWakeAuthorizedBrainAsync(http, brainId).ConfigureAwait(false))
            {
                return null;
            }

            return Results.NotFound();
        }

        if (http.RequestServices.GetService<INeuronProxies>() is not { } proxies)
        {
            return Results.NotFound();
        }

        try
        {
            _ = await proxies.Get<IBrainLifecycle>(IBrainLifecycle.Key(brainId)).Read().WaitAsync(http.RequestAborted).ConfigureAwait(false);
            return null;
        }
        catch (InvalidOperationException)
        {
            return await TryAutoWakeAuthorizedBrainAsync(http, brainId).ConfigureAwait(false)
                ? null
                : Results.NotFound();
        }
    }

    private static async ValueTask<bool> TryAutoWakeAuthorizedBrainAsync(HttpContext http, string brainId)
    {
        var session = ResolveSession(http);
        if (session is null
            || GuestSurface.Is(session.Caller)
            || session.Caller.For is not { } person
            || !string.Equals(person.Account, brainId, StringComparison.Ordinal))
        {
            return false;
        }

        if (http.RequestServices.GetService<IHostBrainOpener>() is not { } opener)
        {
            return false;
        }

        _ = await opener.OpenBrainAsync(new BrainId(brainId), http.RequestAborted).ConfigureAwait(false);
        return true;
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

        var edge = http.RequestServices.GetRequiredService<CallerAuthority>();
        using (edge.Enter(McpCaller.Acting(edge, http, session)))
        {
            return await next(context).ConfigureAwait(false);
        }
    }

    private static CallerSession? ResolveSession(HttpContext http)
    {
        var session = CallerSession.Current(http);
        if (session is not null)
        {
            return session;
        }

        var options = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value;
        _ = AccountSession.ResolveCaller(http, options);
        return CallerSession.Current(http);
    }
}

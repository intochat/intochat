using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Identity.Accounts;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Edge;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp;

[McpServerToolType]
internal sealed class McpCaller(IHttpContextAccessor http, IOptions<AuthOptions> auth, IBrainObserver kernel, CallerAuthority edge)
{
    [McpServerTool(Name = NeuronSurfaceTools.ContextName), Description(NeuronSurfaceTools.ContextDescription)]
    public async Task<JsonObject> Context(CancellationToken cancellationToken)
    {
        var context = Describe(Stamp(NeuronSurfaceTools.ContextName));
        context["brains"] = JsonSerializer.SerializeToNode(await kernel.Brains(cancellationToken), KernelMcpJsonContext.Default.IReadOnlyListString);
        return context;
    }

    internal Caller Stamp(string tool)
    {
        var context = http.HttpContext ?? throw new UnauthorizedAccessException("MCP requires an HTTP caller.");
        var session = CallerSession.Current(context);
        var caller = session?.Caller
            ?? context.RequestServices.GetService<ICallerAmbient>()?.Current
            ?? AccountSession.ResolveCaller(context, auth.Value)
            ?? throw new UnauthorizedAccessException("MCP requires an authenticated caller.");
        if (GuestSurface.Is(caller) && !GuestSurface.MayUseTool(tool))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        var acting = session is not null ? Acting(edge, context, session) : AsAgent(edge, caller);
        _ = edge.Enter(acting);
        return acting;
    }

    internal static Caller Acting(CallerAuthority edge, HttpContext http, CallerSession session)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(session);
        return AsAgent(edge, session.Caller);
    }

    internal static Caller AsAgent(CallerAuthority edge, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(caller);
        var person = caller.For ?? throw new UnauthorizedAccessException("MCP requires a caller acting for a person.");
        return edge.Agent(person, caller.Brain, conversation: "mcp");
    }

    private static JsonObject Describe(Caller caller) => new()
    {
        ["actor"] = caller.Actor.GetType().Name,
        ["principalId"] = caller.For?.Principal,
        ["accountId"] = caller.For?.Account,
        ["brainId"] = caller.Brain.Value,
        ["conversationId"] = caller.Conversation,
    };
}

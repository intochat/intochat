using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;

namespace IntoChat.OS.Kernel.Mcp;

[McpServerToolType]
internal sealed class McpCaller(IHttpContextAccessor http, IOptions<AuthOptions> auth, IBrainObserver kernel, EdgeAuthority edge)
{
    // The caller as stamped, plus the brains it may select with /brains/{brainId}/mcp.
    [McpServerTool(Name = NeuronSurfaceTools.ContextName), Description(NeuronSurfaceTools.ContextDescription)]
    public async Task<JsonObject> Context(CancellationToken cancellationToken)
    {
        var context = Describe(Stamp(NeuronSurfaceTools.ContextName));
        context["brains"] = JsonSerializer.SerializeToNode(await kernel.Brains(cancellationToken), KernelMcpJsonContext.Default.IReadOnlyListString);
        return context;
    }

    // MCP dispatch can run in a separate execution context. Stamp from the current HTTP
    // request at the tool boundary, rather than inheriting a previous MCP session's caller.
    // Every tool names itself: a guest is refused any tool outside GuestSurface.Tools.
    internal Caller Stamp(string tool)
    {
        var context = http.HttpContext ?? throw new UnauthorizedAccessException("MCP requires an HTTP caller.");
        var session = EdgeSession.Current(context);
        var caller = session?.Caller
            ?? context.RequestServices.GetService<ICallerAmbient>()?.Current
            ?? AccountSession.ResolveCaller(context, auth.Value)
            ?? throw new UnauthorizedAccessException("MCP requires an authenticated caller.");
        if (GuestSurface.Is(caller) && !GuestSurface.MayUseTool(tool))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        // The dev loopback proof is a person at this machine: [PersonOnly] gates (confirmations) need the person, stood with the
        // standing the membership decision proved (the same stand the REST door gives). Every other proof is the assistant
        // acting for the session's person and never gains owner standing.
        var acting = session is not null
            ? Acting(edge, context, session)
            : AsAgent(edge, caller);
        // Entered for the rest of this tool call's execution context; the tool boundary re-stamps on the next call.
        _ = edge.Enter(acting);
        return acting;
    }

    // Who runs the MCP tool weight for this request: a loopback-proved person keeps the person, stood from the membership the
    // edge decided for its brain; every other proof is the assistant acting for the session's person.
    internal static Caller Acting(EdgeAuthority edge, HttpContext http, EdgeSession session)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(session);
        if (session.Proof != CallerProofKinds.Loopback)
        {
            return AsAgent(edge, session.Caller);
        }

        // The membership the edge decided (BrainRouteGroups.Decide) is held on the context; Stood recomputes the standing from it.
        return BrainRouteGroups.Stood(http, session.Caller, session.Caller.Brain.Value) ?? session.Caller;
    }

    // MCP is the assistant acting for the session's person, in the brain the edge decided, in the "mcp" conversation.
    internal static Caller AsAgent(EdgeAuthority edge, Caller caller)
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

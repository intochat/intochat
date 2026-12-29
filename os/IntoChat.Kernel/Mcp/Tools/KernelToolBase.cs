using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using ModelContextProtocol.Protocol;

namespace IntoChat.Kernel.Mcp.Tools;

internal abstract class KernelToolBase(
    McpCaller caller,
    ILogger logger,
    IHttpContextAccessor? httpContextAccessor = null)
{
    protected ILogger Logger => logger;

    protected Caller Stamp(string tool) => caller.Stamp(tool);

    protected Caller StampNonGuest(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        return stamped;
    }

    protected BrainId AuthorizeBrain(string tool)
        => LocalBrainToolAuth.AuthorizeBrain(caller, httpContextAccessor, tool);

    protected Task<CallToolResult> ExecuteAsync<TTool>(Func<Task<CallToolResult>> action)
        => McpToolResults.ExecuteAsync<TTool>(action, logger);
}

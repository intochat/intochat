namespace IntoChat.Sdk.Tools;

/// <summary>
/// The MCP server one piece of software offers. The host serves every registration at <c>/mcp/{Name}</c>.
/// </summary>
public interface ISoftwareMcpServer
{
    /// <summary>The lower-case route segment, such as <c>figcraft</c>.</summary>
    string Name { get; }

    string Title { get; }

    /// <summary>True when its tools act on this computer (run programs, edit files), so only local callers may use them.</summary>
    bool RequiresLocalMachine => false;

    Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(BrainId brain, CancellationToken ct = default);

    Task<ToolResult> CallToolAsync(BrainId brain, string tool, string argumentsJson = "{}", CancellationToken ct = default);
}

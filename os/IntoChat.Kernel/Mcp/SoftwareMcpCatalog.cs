using IntoChat.Sdk.Tools;
using IntoChat.Software;

namespace IntoChat.Kernel.Mcp;

/// <summary>Every piece of software that has an MCP server: its own registration, or the server its descriptor names.</summary>
internal sealed class SoftwareMcpCatalog(IEnumerable<ISoftwareMcpServer> registered, ISoftwareMcpToolProvider? described = null)
{
    private readonly ISoftwareMcpServer[] _registered = [.. registered];

    public IReadOnlyList<ISoftwareMcpServer> List()
        =>
        [
            .. _registered
                .Concat((described?.ListMcpSoftware() ?? []).Select(software => new DescribedServer(software, described!)))
                .DistinctBy(static server => server.Name, StringComparer.OrdinalIgnoreCase)
                .OrderBy(static server => server.Name, StringComparer.OrdinalIgnoreCase),
        ];

    public ISoftwareMcpServer? Find(string? name)
        => List().FirstOrDefault(server => string.Equals(server.Name, name, StringComparison.OrdinalIgnoreCase));

    private sealed class DescribedServer(SoftwareDescriptor software, ISoftwareMcpToolProvider provider) : ISoftwareMcpServer
    {
        public string Name => software.Id.Name;

        public string Title => string.IsNullOrWhiteSpace(software.Title) ? software.Id.Name : software.Title;

        public bool RequiresLocalMachine => software.Mcp?.Transport == SoftwareMcpTransport.Stdio;

        public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(BrainId brain, CancellationToken ct = default)
            =>
            [
                .. (await provider.ListToolsAsync(software.Id, ct: ct).ConfigureAwait(false))
                    .Select(static tool => new ToolDescriptor(tool.Name, tool.Name, tool.Description, tool.InputSchemaJson, ReadOnly: false)),
            ];

        public async Task<ToolResult> CallToolAsync(BrainId brain, string tool, string argumentsJson = "{}", CancellationToken ct = default)
        {
            var result = await provider.InvokeToolAsync(software.Id, tool, argumentsJson, ct: ct).ConfigureAwait(false);
            return new ToolResult(!result.Succeeded, result.Succeeded ? result.Content : result.Error ?? result.Content, result.Blobs ?? []);
        }
    }
}

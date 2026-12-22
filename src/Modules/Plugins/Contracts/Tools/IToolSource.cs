namespace IntoChat.OS.Modules.Tools;

public interface IToolSource
{
    [IntoChat.OS.Contracts.Interleaves] Task<ToolSet> Tools(CancellationToken ct = default);
    [IntoChat.OS.Contracts.CallTimeout(600_000)] Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default);
}

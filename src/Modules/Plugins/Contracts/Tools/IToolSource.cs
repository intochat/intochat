namespace IntoChat.Modules.Tools;

public interface IToolSource
{
    [IntoChat.Contracts.Interleaves] Task<ToolSet> Tools(CancellationToken ct = default);
    [IntoChat.Contracts.CallTimeout(600_000)] Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default);
}

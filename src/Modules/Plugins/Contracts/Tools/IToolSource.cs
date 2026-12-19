namespace IntoChat.OS.Modules.Tools;

public interface IToolSource
{
    [DigitalBrain.Contracts.Interleaves] Task<ToolSet> Tools(CancellationToken ct = default);
    [DigitalBrain.Contracts.CallTimeout(600_000)] Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default);
}

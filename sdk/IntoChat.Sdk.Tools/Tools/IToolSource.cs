namespace IntoChat.Modules.Tools;

public interface IToolSource
{
    [Orleans.Concurrency.AlwaysInterleave] Task<ToolSet> Tools(CancellationToken ct = default);
    [Orleans.ResponseTimeout("00:10:00")] Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default);
}

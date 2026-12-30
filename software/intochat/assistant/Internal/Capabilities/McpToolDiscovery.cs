using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Assistant.Internal.Capabilities;

internal static class McpToolDiscovery
{
    internal const int DefaultMaxConcurrency = 8;

    internal static async Task<(SoftwareId SoftwareId, IReadOnlyList<SoftwareMcpToolInfo>? Tools, Exception? Error)[]> ListToolsBoundedAsync(
        ISoftwareMcpToolProvider provider,
        int maxConcurrency = DefaultMaxConcurrency,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var software = provider.ListMcpSoftware();
        if (software.Count == 0)
        {
            return [];
        }

        var results = new (SoftwareId SoftwareId, IReadOnlyList<SoftwareMcpToolInfo>? Tools, Exception? Error)[software.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, software.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, maxConcurrency),
                TaskScheduler = TaskScheduler.Default,
                CancellationToken = ct,
            },
            async (i, token) =>
            {
                var id = software[i].Id;
                try
                {
                    var tools = await provider.ListToolsAsync(id, ct: token);
                    results[i] = (id, tools, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    results[i] = (id, null, ex);
                }
            });

        return results;
    }
}

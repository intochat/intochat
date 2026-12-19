using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Identity.Local.Machine;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class LocalPcResourceExecutor(
    MachineId thisMachine,
    IClientResourceConsent consent,
    IConsentedFolderRootProvider? rootProvider = null,
    Func<string, string, int, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? shellRunner = null,
    ILogger<LocalPcResourceExecutor>? logger = null) : ILocalPcResourceExecutor
{
    private const int MaxOutputChars = 20_000;
    private const int MaxTimeoutSeconds = 270;
    private const long MaxReadBytes = 2 * 1024 * 1024;
    private const int MaxSpentApprovalPlanIds = 4096;
    private const string ApprovalProofPrefix = "person-approved-v2:";

    private readonly ConcurrentDictionary<string, byte> _spentApprovalPlanIds = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _spentPlanOrder = new();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LocalPcResourceExecutor>.Instance;

    public async Task<string[]> GetConsentedFolderLabelsAsync(CancellationToken ct = default)
    {
        if (!consent.AllowWindowsFolderGateway || rootProvider is null) { return []; }
        var roots = await rootProvider.GetConsentedRootsAsync(IntoChatOSNames.DefaultOwnerBrainId, ct).ConfigureAwait(false);
        return BuildRootMap(roots, _logger).Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<PcResourceResponse> ExecuteAsync(PcResourceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (string.Equals(request.Capability, ClientComputeConsentPolicy.ConsoleCapability, StringComparison.Ordinal))
        {
            return await ExecuteConsoleAsync(request, ct).ConfigureAwait(false);
        }

        if (string.Equals(request.Capability, ClientComputeConsentPolicy.WindowsFolderGatewayCapability, StringComparison.Ordinal))
        {
            return await ExecuteFolderAsync(request, ct).ConfigureAwait(false);
        }

        return Deny($"unsupported-capability: '{request.Capability}' is not supported on this PC.");
    }

    private bool TryMarkApprovalPlanSpent(string planId)
    {
        if (!_spentApprovalPlanIds.TryAdd(planId, 0)) { return false; }

        _spentPlanOrder.Enqueue(planId);
        while (_spentApprovalPlanIds.Count > MaxSpentApprovalPlanIds && _spentPlanOrder.TryDequeue(out var oldest))
        {
            _spentApprovalPlanIds.TryRemove(oldest, out _);
        }

        return true;
    }

    internal static Dictionary<string, string> BuildRootMap(string[]? roots, ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (roots is not { Length: > 0 }) { return map; }

        foreach (var raw in roots)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            if (!TryNormalizeRoot(raw, log, out var normalized)) { continue; }

            var baseName = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(baseName)) { baseName = "root"; }
            var label = baseName;
            for (var suffix = 2; map.ContainsKey(label); suffix++) { label = $"{baseName}-{suffix}"; }
            map[label] = normalized;
        }

        return map;
    }

    private static bool TryNormalizeRoot(string raw, ILogger log, out string normalized)
    {
        try
        {
            normalized = PathConfinement.Normalize(raw);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Warn_skipping_malformed_consented_root_pa(log, ex);
            normalized = string.Empty;
            return false;
        }
    }

    private PcResourceResponse OkFolder(FolderResourceResult result)
        => new(Ok: true, ResultJson: JsonSerializer.Serialize(result, DeviceWireJson.Default.FolderResourceResult), ExecutedByMachineId: thisMachine.Value);

    private PcResourceResponse OkConsole(ConsoleResourceResult result)
        => new(Ok: true, ResultJson: JsonSerializer.Serialize(result, DeviceWireJson.Default.ConsoleResourceResult), ExecutedByMachineId: thisMachine.Value);

    private PcResourceResponse Deny(string reason)
        => new(Ok: false, Error: reason, ExecutedByMachineId: thisMachine.Value);

    private static string Clip(string text) => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];

    [LoggerMessage(Level = LogLevel.Warning, Message = "skipping malformed consented root path")]
    private static partial void Warn_skipping_malformed_consented_root_pa(ILogger logger, Exception exception);
}

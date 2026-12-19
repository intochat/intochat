using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class LocalPcResourceExecutor
{
    private async Task<PcResourceResponse> ExecuteConsoleAsync(PcResourceRequest request, CancellationToken ct)
    {
        if (!consent.AllowConsole) { return Deny("consent-disabled: IConsole is disabled on this PC."); }
        if (!string.Equals((request.Operation ?? string.Empty).Trim(), "run", StringComparison.OrdinalIgnoreCase))
        {
            return Deny($"Unsupported console operation '{request.Operation}'.");
        }

        if (!TryParseConsolePayload(request, out var payload)) { return Deny("Invalid console payload JSON."); }
        if (payload is null || !IsConsoleRequestAuthorized(request, payload))
        {
            return Deny("person-approval-required: valid [PersonOnly] approval proof is required before running shell commands.");
        }

        if (!TryMarkApprovalPlanSpent(payload.ApprovalPlanId!.Trim()))
        {
            return Deny("person-approval-replay: this [PersonOnly] approval plan has already been used.");
        }

        return await RunApprovedShellCommandAsync(request, payload, ct).ConfigureAwait(false);
    }

    private bool TryParseConsolePayload(PcResourceRequest request, out ConsoleResourcePayload? payload)
    {
        try
        {
            payload = string.IsNullOrWhiteSpace(request.PayloadJson)
                ? null
                : JsonSerializer.Deserialize(request.PayloadJson, DeviceWireJson.Default.ConsoleResourcePayload);
            return true;
        }
        catch (JsonException error)
        {
            logger?.LogWarning(error, "Malformed Mode B console payload JSON for job {JobId}.", request.JobId);
            payload = null;
            return false;
        }
    }

    private bool IsConsoleRequestAuthorized(PcResourceRequest request, ConsoleResourcePayload payload)
        => !string.IsNullOrWhiteSpace(payload.Command)
            && !string.IsNullOrWhiteSpace(payload.ApprovalPlanId)
            && !string.IsNullOrWhiteSpace(request.ApprovalToken)
            && IsValidApprovalProof(payload.ApprovalPlanId, request.BrainId, thisMachine.Value, payload.Command, payload.RootLabel, request.ApprovalToken);

    private async Task<PcResourceResponse> RunApprovedShellCommandAsync(PcResourceRequest request, ConsoleResourcePayload payload, CancellationToken ct)
    {
        var roots = rootProvider is null ? [] : await rootProvider.GetConsentedRootsAsync(IntoChatOSNames.DefaultOwnerBrainId, ct).ConfigureAwait(false);
        var rootMap = BuildRootMap(roots, _logger);
        if (rootMap.Count == 0) { return Deny("No user-consented working directory roots exist on this PC."); }

        if (!TryResolveWorkingDirectory(rootMap, payload, out var workingDir, out var denyReason))
        {
            return Deny(denyReason!);
        }

        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, 1, MaxTimeoutSeconds);
        try
        {
            var (exitCode, stdout, stderr) = shellRunner is not null
                ? await shellRunner(payload.Command, workingDir!, timeoutSeconds, ct).ConfigureAwait(false)
                : await RunCmdExeAsync(payload.Command, workingDir!, timeoutSeconds, ct).ConfigureAwait(false);
            return OkConsole(new ConsoleResourceResult(exitCode, Clip(stdout), Clip(stderr)));
        }
        catch (TimeoutException ex) { return Deny(ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Mode B local console execution failed.");
            return Deny(ex.Message);
        }
    }

    private static bool TryResolveWorkingDirectory(
        Dictionary<string, string> rootMap,
        ConsoleResourcePayload payload,
        out string? workingDir,
        out string? denyReason)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(payload.RootLabel))
            {
                if (!rootMap.TryGetValue(payload.RootLabel.Trim(), out var labeledRoot))
                {
                    workingDir = null;
                    denyReason = $"Working directory root '{payload.RootLabel}' is not consented on this PC.";
                    return false;
                }

                workingDir = PathConfinement.Resolve([labeledRoot], string.IsNullOrWhiteSpace(payload.WorkingDirectory) ? labeledRoot : payload.WorkingDirectory);
            }
            else
            {
                var allowedRoots = rootMap.Values.ToArray();
                workingDir = PathConfinement.Resolve(allowedRoots, string.IsNullOrWhiteSpace(payload.WorkingDirectory) ? allowedRoots[0] : payload.WorkingDirectory);
            }

            PathConfinement.RequireNoLinks(workingDir);
            denyReason = null;
            return true;
        }
        catch (Exception error) when (error is ConfinementDenied or UnauthorizedAccessException or IOException or ArgumentException)
        {
            workingDir = null;
            denyReason = error.Message;
            return false;
        }
    }

    internal static string CreateApprovalProof(string planId, string brainId, string machineId, string command, string? rootLabel = null)
        => $"{ApprovalProofPrefix}{planId.Trim()}:{ComputeApprovalDigest(planId.Trim(), brainId, machineId, command, rootLabel)}";

    internal static bool IsValidApprovalProof(string planId, string brainId, string machineId, string command, string? rootLabel, string proof)
    {
        if (string.IsNullOrWhiteSpace(planId) || string.IsNullOrWhiteSpace(machineId)
            || string.IsNullOrWhiteSpace(command) || string.IsNullOrWhiteSpace(proof))
        {
            return false;
        }

        var expected = CreateApprovalProof(planId, string.IsNullOrWhiteSpace(brainId) ? IntoChatOSNames.DefaultOwnerBrainId : brainId, machineId, command, rootLabel);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(proof.Trim());
        return expectedBytes.Length == actualBytes.Length && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static string ComputeApprovalDigest(string planId, string brainId, string machineId, string command, string? rootLabel)
    {
        var canonical = string.Join('\0', "pc.console.person-only.v2", brainId.Trim(), machineId.Trim(), planId.Trim(), command.Trim(), (rootLabel ?? string.Empty).Trim().ToLowerInvariant());
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunCmdExeAsync(string command, string workingDirectory, int timeoutSeconds, CancellationToken ct)
    {
        PathConfinement.RequireNoLinks(workingDirectory);
        var fileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        string[] args = OperatingSystem.IsWindows() ? ["/d", "/c", command] : ["-c", command];
        try
        {
            var result = await HostProcess.RunAsync(new HostProcessRequest(fileName, args)
            {
                WorkingDirectory = workingDirectory,
                Timeout = TimeSpan.FromSeconds(timeoutSeconds),
            }, ct).ConfigureAwait(false);
            return (result.ExitCode, result.Output, result.Error);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The command ran longer than {timeoutSeconds} seconds.");
        }
    }
}

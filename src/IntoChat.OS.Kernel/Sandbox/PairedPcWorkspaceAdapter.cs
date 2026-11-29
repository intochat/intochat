using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

// The owner's consented Paired PC advertising IWorkspaceSandbox.CapabilityId, reached through IConnectedComputeRouter
// (under 500 ms to learn it is not there). It runs scripts only; null hands the script to the local slot.
internal sealed class PairedPcWorkspaceAdapter(
    HttpSandboxRuntimeBridge bridge,
    IConnectedComputeRouter? router = null,
    ILogger<PairedPcWorkspaceAdapter>? logger = null) : IWorkspaceSandbox
{
    private readonly ILogger _logger = (ILogger?)logger ?? OsConsoleLog.For<PairedPcWorkspaceAdapter>();

    public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.PairedPc;

    public async Task<SandboxDispatchResult?> Run(SandboxScript script, CancellationToken ct)
    {
        HttpSandboxRuntimeBridge.ValidateScript(script);
        ct.ThrowIfCancellationRequested();
        if ((router ?? bridge.Services.GetService<IConnectedComputeRouter>()) is not { } connected)
        {
            return null;
        }

        var package = script.Package;
        var scope = IntoChat.OS.Host.Surface.NeuronContractDiscovery.NormalizeScopeList(script.AllowedContracts);
        var request = new ConnectedSandboxRequest(
            JobId: UnitHostTransport.NewFrameId(),
            BrainId: script.Brain.Value,
            AppKey: package.Key,
            Version: package.Version,
            Digest: package.Digest,
            AssemblyBase64: Convert.ToBase64String(script.AssemblyBytes),
            Command: script.Command,
            PayloadJson: script.PayloadJson,
            StateJson: null,
            SettingsJson: null,
            KernelCallbackUrl: bridge.ResolveKernelCallbackUrl(),
            AppToken: bridge.Tokens.IssueScoped(script.Brain, package.Key, scope),
            AllowedContracts: scope);

        var response = await connected.TryExecuteOnConnectedClientAsync(script.Brain, request, ct).ConfigureAwait(false);
        if (response is null)
        {
            _logger.LogDebug(
                "No online consented {Capability} connected client answered within availability budget for '{BrainId}/{AppKey}'; proceeding to fallback routing.",
                IWorkspaceSandbox.CapabilityId,
                script.Brain.Value,
                package.Key);
            return null;
        }

        _logger.LogInformation(
            "Executed scoped sandbox command '{Command}' for '{BrainId}/{AppKey}' on connected client '{MachineId}'.",
            script.Command,
            script.Brain.Value,
            package.Key,
            response.ExecutedByMachineId ?? "unknown");
        return new SandboxDispatchResult(
            response.Handled,
            response.ResultJson,
            response.UpdatedStateJson,
            UpdatedView: null,
            response.Error,
            ExecutionTarget: "connected-client",
            ExecutedByMachineId: response.ExecutedByMachineId);
    }
}

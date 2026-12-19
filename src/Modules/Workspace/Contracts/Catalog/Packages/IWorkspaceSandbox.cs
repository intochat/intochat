using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Modules.Apps;

public enum WorkspaceSandboxKind
{
    PairedPc = 0,
    LocalSlot = 1,
    AcaJob = 2,
}

public sealed record SandboxScript(
    DigitalBrain.BrainId Brain,
    AppPackage Package,
    byte[] AssemblyBytes,
    string Command,
    string? PayloadJson,
    IReadOnlyList<string> AllowedContracts);

public interface IWorkspaceSandbox
{
    const string CapabilityId = IntoChat.OS.Modules.Devices.ClientComputeConsentPolicy.CodeSandboxCapability;

    WorkspaceSandboxKind Kind { get; }

    Task<SandboxDispatchResult?> Run(SandboxScript script, CancellationToken ct)
        => Task.FromResult<SandboxDispatchResult?>(null);

    Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        => Task.FromResult<EngineerBuildReport?>(null);

    string? CandidateHost => null;

    Task<EngineerLiveReport?> Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
        => Task.FromResult<EngineerLiveReport?>(null);
}

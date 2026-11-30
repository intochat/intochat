using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Modules.Apps;

// Where workspace code runs, in the order a router asks: the owner's Paired PC, a local slot (unit host, sandbox worker,
// process or dev slot) and an Azure Container Apps job.
public enum WorkspaceSandboxKind
{
    PairedPc = 0,
    LocalSlot = 1,
    AcaJob = 2,
}

// One compiled orchestration script run once with an AppToken scoped to AllowedContracts.
public sealed record SandboxScript(
    DigitalBrain.BrainId Brain,
    AppPackage Package,
    byte[] AssemblyBytes,
    string Command,
    string? PayloadJson,
    IReadOnlyList<string> AllowedContracts);

// The one place workspace code runs: a scoped script, a build of a worktree, or a candidate booted and verified. Each
// adapter is one location and does what that location offers; for the rest it answers null, which means "not here", and
// the Workspace module's WorkspaceSandboxRouter asks the next location.
public interface IWorkspaceSandbox
{
    // Advertised by consented paired devices over their P-256 link and stored with their advertisement. The AI context owns
    // the literal: the device advertisement is an AI contract and may not name a Workspace one.
    const string CapabilityId = IntoChat.OS.Modules.Devices.ClientComputeConsentPolicy.CodeSandboxCapability;

    WorkspaceSandboxKind Kind { get; }

    Task<SandboxDispatchResult?> Run(SandboxScript script, CancellationToken ct)
        => Task.FromResult<SandboxDispatchResult?>(null);

    Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        => Task.FromResult<EngineerBuildReport?>(null);

    // The candidate runtime this location boots candidates on, or null when it boots none.
    string? CandidateHost => null;

    Task<EngineerLiveReport?> Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
        => Task.FromResult<EngineerLiveReport?>(null);
}

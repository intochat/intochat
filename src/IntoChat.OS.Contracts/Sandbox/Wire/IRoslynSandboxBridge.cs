using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Sandbox.Wire;

/// <summary>
/// AOT-safe RPC bridge from the Kernel's <c>RoslynNeuron</c>, <c>CodeGraphNeuron</c>, and <c>Workspace</c> script compiler
/// to the jailed out-of-process <c>IntoChat.OS.Sandbox</c> worker.
/// </summary>
public interface IRoslynSandboxBridge
{
    static IRoslynSandboxBridge? TestDefault { get; set; }

    Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
        string operation,
        TRequest request,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default);

    Task<CompileScriptWireResponse> CompileBehaviorAsync(
        CompileScriptWireRequest request,
        CancellationToken ct = default);

    Task<EvaluateRuleWireResponse> EvaluateRuleAsync(
        EvaluateRuleWireRequest request,
        CancellationToken ct = default)
        => throw new NotSupportedException("Rule evaluation is not configured on this IRoslynSandboxBridge instance.");

    Task<VerifySkillWireResponse> VerifySkillAsync(
        VerifySkillWireRequest request,
        CancellationToken ct = default)
        => throw new NotSupportedException("Skill BDD verification is not configured on this IRoslynSandboxBridge instance.");
}

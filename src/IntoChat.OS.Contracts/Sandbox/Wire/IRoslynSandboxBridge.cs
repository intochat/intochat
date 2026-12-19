using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Sandbox.Wire;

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

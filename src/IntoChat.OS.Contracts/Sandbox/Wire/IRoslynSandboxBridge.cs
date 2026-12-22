namespace IntoChat.OS.Sandbox.Wire;

public interface IRoslynSandboxBridge
{
    static IRoslynSandboxBridge? TestDefault { get; set; }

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

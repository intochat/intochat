using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Sandbox.Compiler;

internal sealed class SandboxCompilerHost(
    SandboxScriptCompiler? scriptCompiler = null,
    SandboxRuleExecutor? ruleExecutor = null) : IRoslynSandboxBridge, IDisposable
{
    private readonly SandboxScriptCompiler _scriptCompiler = scriptCompiler ?? SandboxScriptCompiler.Shared;
    private readonly SandboxRuleExecutor _ruleExecutor = ruleExecutor ?? new SandboxRuleExecutor(scriptCompiler ?? SandboxScriptCompiler.Shared);

    public Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
        => Task.FromResult(_scriptCompiler.Compile(request));

    public Task<EvaluateRuleWireResponse> EvaluateRuleAsync(EvaluateRuleWireRequest request, CancellationToken ct = default)
        => _ruleExecutor.EvaluateAsync(request, ct);

    public void Dispose() => _ruleExecutor.Dispose();
}

extern alias SkillVerifier;
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.Wire;
using SkillVerifier::IntoChat.OS.SkillVerifier;

namespace IntoChat.OS.Tests.Unit;

internal static class TestCompilerBootstrap
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        try
        {
            IBehaviorScriptCompiler.TestDefault ??= SandboxScriptCompiler.Shared;
            IRoslynSandboxBridge.TestDefault ??= new TestRoslynSandboxBridge(new SandboxCompilerHost(scriptCompiler: SandboxScriptCompiler.Shared));
        }
        catch (TypeLoadException)
        {
        }
    }

    private sealed class TestRoslynSandboxBridge(SandboxCompilerHost inner) : IRoslynSandboxBridge
    {
        public Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
            => inner.CompileBehaviorAsync(request, ct);

        public Task<EvaluateRuleWireResponse> EvaluateRuleAsync(EvaluateRuleWireRequest request, CancellationToken ct = default)
            => inner.EvaluateRuleAsync(request, ct);

        public Task<VerifySkillWireResponse> VerifySkillAsync(VerifySkillWireRequest request, CancellationToken ct = default)
            => SkillVerifierEngine.VerifyAsync(request, inner, ct: ct);
    }
}

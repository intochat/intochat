using System.Runtime.CompilerServices;
using IntoChat.Modules.Apps;
using IntoChat.Sandbox.Compiler;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Tests.Integration;

internal static class TestCompilerBootstrap
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        IBehaviorScriptCompiler.TestDefault ??= SandboxScriptCompiler.Shared;
        IRoslynSandboxBridge.TestDefault ??= new SandboxCompilerHost(scriptCompiler: SandboxScriptCompiler.Shared);
    }
}

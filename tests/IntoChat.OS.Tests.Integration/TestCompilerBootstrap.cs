using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Tests.Integration;

internal static class TestCompilerBootstrap
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        IBehaviorScriptCompiler.TestDefault ??= SandboxScriptCompiler.Shared;
        IRoslynSandboxBridge.TestDefault ??= new SandboxCompilerHost(scriptCompiler: SandboxScriptCompiler.Shared);
    }
}

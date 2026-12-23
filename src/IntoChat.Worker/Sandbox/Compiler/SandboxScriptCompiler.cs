using IntoChat.Provisioning.Sandbox;
using IntoChat.Modules.Apps;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Sandbox.Compiler;

internal sealed class SandboxScriptCompiler(AppPackageCompiler? inner = null) : IBehaviorScriptCompiler
{
    internal static SandboxScriptCompiler Shared { get; } = new(AppPackageCompiler.Shared);

    private readonly AppPackageCompiler _compiler = inner ?? AppPackageCompiler.Shared;

    public CompileScriptWireResponse Compile(CompileScriptWireRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ScriptId))
        {
            return EmptyError("ScriptId is required.");
        }

        var files = request.Files ?? [];
        if (files.Length == 0)
        {
            return EmptyError(request.IsPackage ? "Package contains no C# source files." : "Behavior script source cannot be empty.");
        }

        var compilation = CompileRequestFiles(request, files);
        return compilation is null
            ? EmptyError("Package contains no C# source files.")
            : BuildCompileResponse(compilation);
    }

    public Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var compiled = _compiler.CompileBehaviorScript(scriptId, csharpSource);
        if (compiled.Succeeded)
        {
            var peViolations = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
            if (peViolations.Length > 0)
            {
                var caps = compiled.Capabilities with { IsValid = false, ValidationErrors = peViolations };
                return Task.FromResult(new BehaviorScriptCompilation(false, [], [], caps, peViolations));
            }
        }

        return Task.FromResult(compiled);
    }

    public Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var compiled = _compiler.Compile(package);
        if (compiled.Succeeded)
        {
            var peViolations = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
            if (peViolations.Length > 0)
            {
                return Task.FromResult(new CompiledAppPackage(false, [], null, peViolations));
            }
        }

        return Task.FromResult(compiled);
    }

    private BehaviorScriptCompilation? CompileRequestFiles(CompileScriptWireRequest request, SourceFileEntry[] files)
    {
        if (!request.IsPackage && files.Length == 1)
        {
            return _compiler.CompileBehaviorScript(request.ScriptId, files[0].Code ?? string.Empty);
        }

        var ordered = request.IsPackage
            ? files.Where(static f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).OrderBy(static f => f.Path, StringComparer.Ordinal).Select(static f => (f.Path, f.Code ?? string.Empty)).ToArray()
            : files.Select(static f => (f.Path, f.Code ?? string.Empty)).ToArray();
        if (ordered.Length == 0)
        {
            return null;
        }

        var sha256 = AppPackageCompiler.ComputeSha256(string.Join('\0', ordered.Select(static f => f.Item2)));
        return _compiler.CompileFiles(request.ScriptId, ordered, sha256);
    }

    private static CompileScriptWireResponse BuildCompileResponse(BehaviorScriptCompilation compilation)
    {
        var caps = compilation.Capabilities;
        var errors = compilation.Errors.Concat(caps.ValidationErrors).Distinct(StringComparer.Ordinal).ToArray();
        if (!compilation.Succeeded || compilation.AssemblyBytes.Length == 0)
        {
            return new CompileScriptWireResponse(false, caps.Sha256, null, caps.ScopedContracts, caps.SubscribedSignals, caps.PersonOnlyCalls, errors.Length > 0 ? errors : ["Behavior script compilation failed."]);
        }

        var peViolations = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compilation.AssemblyBytes);
        if (peViolations.Length > 0)
        {
            return new CompileScriptWireResponse(false, caps.Sha256, null, caps.ScopedContracts, caps.SubscribedSignals, caps.PersonOnlyCalls, [.. errors, .. peViolations]);
        }

        return new CompileScriptWireResponse(true, caps.Sha256, Convert.ToBase64String(compilation.AssemblyBytes), caps.ScopedContracts, caps.SubscribedSignals, caps.PersonOnlyCalls, []);
    }

    private static CompileScriptWireResponse EmptyError(string error)
        => new(false, string.Empty, null, [], [], [], [error]);
}

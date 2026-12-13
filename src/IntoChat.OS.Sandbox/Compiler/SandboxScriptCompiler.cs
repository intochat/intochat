using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Sandbox.Compiler;

/// <summary>
/// Out-of-process C# behavior script and <see cref="AppPackage"/> compiler hosted inside <c>IntoChat.OS.Sandbox</c>
/// (<c>POST /compiler/compile</c>), also usable as the in-process <see cref="IBehaviorScriptCompiler"/> double on <c>TestOS</c>.
/// </summary>
internal sealed class SandboxScriptCompiler(AppPackageCompiler? inner = null) : IBehaviorScriptCompiler
{
    internal static SandboxScriptCompiler Shared { get; } = new(AppPackageCompiler.Shared);

    private readonly AppPackageCompiler _compiler = inner ?? AppPackageCompiler.Shared;

    public CompileScriptWireResponse Compile(CompileScriptWireRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ScriptId))
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: string.Empty,
                AssemblyBase64: null,
                ScopedContracts: [],
                SubscribedSignals: [],
                PersonOnlyCalls: [],
                Errors: ["ScriptId is required."]);
        }

        var files = request.Files ?? [];
        if (files.Length == 0)
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: string.Empty,
                AssemblyBase64: null,
                ScopedContracts: [],
                SubscribedSignals: [],
                PersonOnlyCalls: [],
                Errors: [request.IsPackage ? "Package contains no C# source files." : "Behavior script source cannot be empty."]);
        }

        BehaviorScriptCompilation compilation;
        if (!request.IsPackage && files.Length == 1)
        {
            compilation = _compiler.CompileBehaviorScript(request.ScriptId, files[0].Code ?? string.Empty);
        }
        else
        {
            var ordered = request.IsPackage
                ? files
                    .Where(static f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static f => f.Path, StringComparer.Ordinal)
                    .Select(static f => (f.Path, f.Code ?? string.Empty))
                    .ToArray()
                : files
                    .Select(static f => (f.Path, f.Code ?? string.Empty))
                    .ToArray();

            if (ordered.Length == 0)
            {
                return new CompileScriptWireResponse(
                    Succeeded: false,
                    Sha256: string.Empty,
                    AssemblyBase64: null,
                    ScopedContracts: [],
                    SubscribedSignals: [],
                    PersonOnlyCalls: [],
                    Errors: ["Package contains no C# source files."]);
            }

            var sha256 = AppPackageCompiler.ComputeSha256(string.Join('\0', ordered.Select(static f => f.Item2)));
            compilation = _compiler.CompileFiles(request.ScriptId, ordered, sha256);
        }

        var caps = compilation.Capabilities;
        var errors = compilation.Errors
            .Concat(caps.ValidationErrors)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (!compilation.Succeeded || compilation.AssemblyBytes.Length == 0)
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: caps.Sha256,
                AssemblyBase64: null,
                ScopedContracts: caps.ScopedContracts,
                SubscribedSignals: caps.SubscribedSignals,
                PersonOnlyCalls: caps.PersonOnlyCalls,
                Errors: errors.Length > 0 ? errors : ["Behavior script compilation failed."]);
        }

        var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compilation.AssemblyBytes);
        if (peViolations.Length > 0)
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: caps.Sha256,
                AssemblyBase64: null,
                ScopedContracts: caps.ScopedContracts,
                SubscribedSignals: caps.SubscribedSignals,
                PersonOnlyCalls: caps.PersonOnlyCalls,
                Errors: [.. errors, .. peViolations]);
        }

        return new CompileScriptWireResponse(
            Succeeded: true,
            Sha256: caps.Sha256,
            AssemblyBase64: Convert.ToBase64String(compilation.AssemblyBytes),
            ScopedContracts: caps.ScopedContracts,
            SubscribedSignals: caps.SubscribedSignals,
            PersonOnlyCalls: caps.PersonOnlyCalls,
            Errors: []);
    }

    public Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(
        string scriptId,
        string csharpSource,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var compiled = _compiler.CompileBehaviorScript(scriptId, csharpSource);
        if (compiled.Succeeded)
        {
            var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
            if (peViolations.Length > 0)
            {
                var caps = compiled.Capabilities with { IsValid = false, ValidationErrors = peViolations };
                return Task.FromResult(new BehaviorScriptCompilation(false, [], [], caps, peViolations));
            }
        }

        return Task.FromResult(compiled);
    }

    public Task<CompiledAppPackage> CompilePackageAsync(
        AppPackage package,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var compiled = _compiler.Compile(package);
        if (compiled.Succeeded)
        {
            var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes);
            if (peViolations.Length > 0)
            {
                return Task.FromResult(new CompiledAppPackage(false, [], null, peViolations));
            }
        }

        return Task.FromResult(compiled);
    }
}

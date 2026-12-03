using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Result of compiling and validating a C# behavior script into an in-memory PE assembly.</summary>
internal sealed record BehaviorScriptCompilation(
    bool Succeeded,
    byte[] AssemblyBytes,
    byte[] SymbolsBytes,
    BehaviorCapabilities Capabilities,
    string[] Errors);

/// <summary>Result of validating and compiling an <see cref="AppPackage"/> into a sandbox-ready PE assembly.</summary>
internal sealed record CompiledAppPackage(
    bool Succeeded,
    byte[] AssemblyBytes,
    AppPackage? EnrichedPackage,
    string[] Errors);

/// <summary>
/// Compiles pure top-level C# Behavior Scripts (<see cref="OutputKind.ConsoleApplication"/>) alongside
/// generated <c>DigitalBrainScriptBootstrap</c> ambient bindings, validates API safety and <c>[Neuron]</c>
/// restrictions via Roslyn's <see cref="SemanticModel"/>, and extracts exact capability, signal, and
/// <c>[PersonOnly]</c> metadata.
/// </summary>
internal sealed class AppPackageCompiler
{
    internal static AppPackageCompiler Shared { get; } = new();

    private const int CacheCapacity = 256;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private const string GlobalUsingsPath = "BehaviorGlobalUsings.g.cs";
    private const string GlobalUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using DigitalBrain;
        global using DigitalBrain.Rules;
        global using DigitalBrain.Time;
        global using DigitalBrain.UI;
        global using IntoChat.OS.Modules.Apps.Scripts;
        """;

    private const string ScriptGlobalsPath = "DigitalBrainScriptBootstrap.g.cs";
    private const string ScriptGlobalsSource = """
        global using static DigitalBrainScriptBootstrap;

        public static class DigitalBrainScriptBootstrap
        {
            private static readonly System.Threading.AsyncLocal<(DigitalBrain.IBrain? Brain, System.Threading.CancellationToken Ct)> Ambient = new();
            public static DigitalBrain.IBrain brain => Ambient.Value.Brain ?? throw new System.InvalidOperationException("No ambient IBrain is bound to this behavior script.");
            public static DigitalBrain.IBrain Brain => brain;
            public static System.Threading.CancellationToken ct => Ambient.Value.Ct;

            public static async System.Threading.Tasks.Task RunEntryPointAsync(DigitalBrain.IBrain targetBrain, System.Threading.CancellationToken cancellationToken)
            {
                Ambient.Value = (targetBrain, cancellationToken);
                var entryPoint = typeof(DigitalBrainScriptBootstrap).Assembly.EntryPoint
                    ?? throw new System.InvalidOperationException("Compiled behavior script assembly has no top-level entry point.");
                var parameters = entryPoint.GetParameters();
                var args = parameters.Length == 0 ? System.Array.Empty<object?>() : new object?[] { System.Array.Empty<string>() };
                var result = entryPoint.Invoke(null, args);
                if (result is System.Threading.Tasks.Task task)
                {
                    await task.ConfigureAwait(false);
                }
            }
        }
        """;

    private static readonly SyntaxTree GlobalUsingsTree =
        CSharpSyntaxTree.ParseText(GlobalUsingsSource, ParseOptions, GlobalUsingsPath, Encoding.UTF8);

    private static readonly SyntaxTree ScriptGlobalsTree =
        CSharpSyntaxTree.ParseText(ScriptGlobalsSource, ParseOptions, ScriptGlobalsPath, Encoding.UTF8);

    private static readonly string[] BannedNamespacePrefixes =
    [
        "System.Net",
        "System.Runtime.Loader",
        "System.Reflection.Emit",
        "System.Runtime.InteropServices",
        "System.Runtime.CompilerServices.Unsafe",
        "System.IO.Pipes",
        "System.IO.MemoryMappedFiles",
        "Microsoft.Orleans",
        "Orleans",
        "Microsoft.Win32",
        "Microsoft.CSharp.RuntimeBinder",
        "System.Linq.Expressions",
    ];

    private static readonly string[] BannedTypePrefixes =
    [
        "System.IO.File",
        "System.IO.Directory",
        "System.IO.FileInfo",
        "System.IO.DirectoryInfo",
        "System.IO.FileStream",
        "System.IO.StreamReader",
        "System.IO.StreamWriter",
        "System.IO.FileSystemWatcher",
        "System.IO.DriveInfo",
        "System.IO.RandomAccess",
        "System.Diagnostics.Process",
        "System.Net.",
        "System.Runtime.Loader.",
        "System.Reflection.Emit",
        "System.Reflection.Assembly",
        "System.Runtime.InteropServices.Marshal",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Runtime.InteropServices.DllImportAttribute",
        "System.Runtime.InteropServices.LibraryImportAttribute",
        "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute",
        "System.Runtime.CompilerServices.Unsafe",
        "System.Activator",
        "System.AppDomain",
        "System.AppContext",
        "System.Threading.Thread",
        "System.Threading.ThreadPool",
        "System.Threading.Timer",
        "System.Timers.",
        "System.Linq.Expressions.",
        "Microsoft.Orleans",
        "Orleans.",
        "Microsoft.CSharp.RuntimeBinder.",
    ];

    private static readonly HashSet<string> AllowedSystemIoTypes = new(StringComparer.Ordinal)
    {
        "System.IO.MemoryStream",
        "System.IO.Stream",
        "System.IO.TextWriter",
        "System.IO.StringWriter",
        "System.IO.StringReader",
        "System.IO.SeekOrigin",
        "System.IO.IOException",
    };

    private static readonly HashSet<string> BannedEnvironmentMembers = new(StringComparer.Ordinal)
    {
        "GetEnvironmentVariable",
        "GetEnvironmentVariables",
        "SetEnvironmentVariable",
        "Exit",
        "FailFast",
    };

    private static readonly HashSet<string> BannedTypeMembers = new(StringComparer.Ordinal)
    {
        "GetType",
        "InvokeMember",
        "MakeGenericType",
        "TypeHandle",
    };

    private static readonly HashSet<string> BannedDelegateMembers = new(StringComparer.Ordinal)
    {
        "CreateDelegate",
        "DynamicInvoke",
    };

    private static readonly HashSet<string> BannedRuntimeHelpersMembers = new(StringComparer.Ordinal)
    {
        "Box",
        "GetUninitializedObject",
    };

    private static readonly HashSet<string> ForbiddenOrleansShortNames = new(StringComparer.Ordinal)
    {
        "IGrainFactory",
        "IClusterClient",
        "SiloHost",
        "GrainId",
    };

    private readonly ReferenceSet _references;
    private readonly ConcurrentDictionary<string, BehaviorScriptCompilation> _cache = new(StringComparer.Ordinal);

    public AppPackageCompiler()
        : this(null)
    {
    }

    internal AppPackageCompiler(ReferenceSet? references)
    {
        _references = references ?? ReferenceSet.FromDefaultContext();
    }

    public static string ComputeSha256(string csharpSource)
    {
        ArgumentNullException.ThrowIfNull(csharpSource);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csharpSource)));
    }

    public CompiledAppPackage Compile(AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var csFiles = package.SourceFiles
            .Where(static file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static file => file.Path, StringComparer.Ordinal)
            .ToArray();
        if (csFiles.Length == 0)
        {
            return new CompiledAppPackage(false, [], null, ["Package contains no C# source files."]);
        }

        var compilation = CompileTrees(
            package.Key,
            csFiles.Select(static f => (f.Path, f.Code)),
            ComputeSha256(string.Join('\0', csFiles.Select(static f => f.Code))));

        if (!compilation.Succeeded)
        {
            return new CompiledAppPackage(false, [], null, compilation.Errors);
        }

        var enriched = package with
        {
            Needs = new AppPackageNeeds(
                [],
                compilation.Capabilities.SubscribedSignals,
                [],
                []),
        };
        var digest = AppPackage.ComputeDigest(
            enriched.Key,
            enriched.Version,
            enriched.SourceFiles,
            enriched.DefaultSettingsJson);

        return new CompiledAppPackage(true, compilation.AssemblyBytes, enriched with { Digest = digest }, []);
    }

    public BehaviorCapabilities InspectBehaviorCapabilities(string scriptId, string csharpSource)
        => CompileBehaviorScript(scriptId, csharpSource).Capabilities;

    public BehaviorScriptCompilation CompileBehaviorScript(string scriptId, string csharpSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var source = csharpSource ?? string.Empty;
        var sha256 = ComputeSha256(source);

        if (string.IsNullOrWhiteSpace(source))
        {
            var caps = new BehaviorCapabilities(scriptId, sha256, [], [], [], IsValid: false, ["Behavior script source cannot be empty."]);
            return new BehaviorScriptCompilation(false, [], [], caps, caps.ValidationErrors);
        }

        var cacheKey = $"{scriptId}\0{sha256}\0{_references.Fingerprint}";
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var fileName = $"{SanitizeScriptFileName(scriptId)}.cs";
        var result = CompileTrees(scriptId, [(fileName, source)], sha256);

        if (_cache.Count >= CacheCapacity)
        {
            _cache.Clear();
        }

        return _cache.GetOrAdd(cacheKey, result);
    }

    private BehaviorScriptCompilation CompileTrees(
        string scriptId,
        IEnumerable<(string Path, string Source)> userFiles,
        string sha256)
    {
        var userTrees = userFiles
            .Select(f => CSharpSyntaxTree.ParseText(f.Source, ParseOptions, f.Path, Encoding.UTF8))
            .ToArray();

        var assemblyName = $"behavior.{SanitizeScriptFileName(scriptId)}.{sha256[..8]}";
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [.. userTrees, GlobalUsingsTree, ScriptGlobalsTree],
            _references.References,
            new CSharpCompilationOptions(
                OutputKind.ConsoleApplication,
                nullableContextOptions: NullableContextOptions.Enable,
                deterministic: true,
                allowUnsafe: false));

        var errors = new HashSet<string>(StringComparer.Ordinal);
        var scopedContracts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var subscribedSignals = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var personOnlyCalls = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tree in userTrees)
        {
            var semanticModel = compilation.GetSemanticModel(tree);
            var inspector = new UserScriptSemanticInspector(
                semanticModel,
                errors,
                scopedContracts,
                subscribedSignals,
                personOnlyCalls);
            inspector.Visit(tree.GetRoot());
        }

        var compilerErrors = compilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => FormatDiagnostic(d))
            .ToArray();

        if (compilerErrors.Length > 0)
        {
            foreach (var err in compilerErrors)
            {
                errors.Add(err);
            }

            var failedCaps = new BehaviorCapabilities(
                scriptId,
                sha256,
                [.. scopedContracts],
                [.. subscribedSignals],
                [.. personOnlyCalls],
                IsValid: false,
                [.. errors]);
            return new BehaviorScriptCompilation(false, [], [], failedCaps, failedCaps.ValidationErrors);
        }

        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitResult = compilation.Emit(
            peStream,
            pdbStream,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        if (!emitResult.Success)
        {
            foreach (var d in emitResult.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error))
            {
                errors.Add(FormatDiagnostic(d));
            }

            if (errors.Count == 0)
            {
                errors.Add("Behavior script compilation failed.");
            }

            var failedCaps = new BehaviorCapabilities(
                scriptId,
                sha256,
                [.. scopedContracts],
                [.. subscribedSignals],
                [.. personOnlyCalls],
                IsValid: false,
                [.. errors]);
            return new BehaviorScriptCompilation(false, [], [], failedCaps, failedCaps.ValidationErrors);
        }

        var assemblyBytes = peStream.ToArray();
        var symbolsBytes = pdbStream.ToArray();

        ValidateEmittedPePInvoke(assemblyBytes, errors);

        var finalErrors = errors.ToArray();
        var capabilities = new BehaviorCapabilities(
            scriptId,
            sha256,
            [.. scopedContracts],
            [.. subscribedSignals],
            [.. personOnlyCalls],
            IsValid: finalErrors.Length == 0,
            finalErrors);

        return finalErrors.Length > 0
            ? new BehaviorScriptCompilation(false, [], [], capabilities, finalErrors)
            : new BehaviorScriptCompilation(true, assemblyBytes, symbolsBytes, capabilities, []);
    }

    private static void ValidateEmittedPePInvoke(byte[] assemblyBytes, HashSet<string> errors)
    {
        using var pe = new PEReader(ImmutableArray.Create(assemblyBytes));
        var reader = pe.GetMetadataReader();

        foreach (var methodHandle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(methodHandle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
            }
        }
    }

    private static string FormatDiagnostic(Diagnostic d)
    {
        if (!d.Location.IsInSource)
        {
            return $"{d.Id}: {d.GetMessage()}";
        }

        var span = d.Location.GetLineSpan();
        return $"{span.Path}({span.StartLinePosition.Line + 1}): {d.Id}: {d.GetMessage()}";
    }

    private static string SanitizeScriptFileName(string scriptId)
    {
        var chars = scriptId.Trim().Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray();
        return chars.Length == 0 ? "BehaviorScript" : new string(chars);
    }

    private static Type? ResolveLoadedType(string fullName)
    {
        var normalized = NormalizeContractName(fullName);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible)
            {
                continue;
            }

            var direct = assembly.GetType(normalized, throwOnError: false);
            if (direct is not null)
            {
                return direct;
            }
        }

        return null;
    }

    private static string NormalizeContractName(string raw)
    {
        var comma = raw.IndexOf(',', StringComparison.Ordinal);
        return (comma >= 0 ? raw[..comma] : raw).Trim();
    }

    private static string SignalAliasOf(Type signal)
        => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.Name;

    private static string FullTypeName(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named)
        {
            var def = named.OriginalDefinition;
            var name = def.Name;
            for (var outer = def.ContainingType; outer is not null; outer = outer.ContainingType)
            {
                name = outer.Name + "." + name;
            }

            return def.ContainingNamespace is { IsGlobalNamespace: false } ns
                ? ns.ToDisplayString() + "." + name
                : name;
        }

        return type.ToDisplayString();
    }

    private static string ClrTypeName(INamedTypeSymbol type)
    {
        var def = type.OriginalDefinition;
        var leaf = def.Arity > 0 ? $"{def.Name}`{def.Arity}" : def.Name;
        var name = leaf;
        for (var outer = def.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            var outerLeaf = outer.Arity > 0 ? $"{outer.Name}`{outer.Arity}" : outer.Name;
            name = outerLeaf + "+" + name;
        }

        return def.ContainingNamespace is { IsGlobalNamespace: false } ns
            ? ns.ToDisplayString() + "." + name
            : name;
    }

    private sealed class UserScriptSemanticInspector(
        SemanticModel semanticModel,
        HashSet<string> errors,
        SortedSet<string> scopedContracts,
        SortedSet<string> subscribedSignals,
        SortedSet<string> personOnlyCalls) : CSharpSyntaxWalker
    {
        private static readonly string NeuronAttrFullName = typeof(NeuronAttribute).FullName!;
        private static readonly string NeuronBaseFullName = typeof(Neuron).FullName!;
        private static readonly string IBrainFullName = typeof(DigitalBrain.IBrain).FullName!;
        private static readonly string PersonOnlyAttrFullName = typeof(PersonOnlyAttribute).FullName!;
        private static readonly string SignalAttrFullName = typeof(SignalAttribute).FullName!;

        public override void VisitUsingDirective(UsingDirectiveSyntax node)
        {
            if (node.NamespaceOrType is { } target)
            {
                var symbol = semanticModel.GetSymbolInfo(target).Symbol;
                if (symbol is INamespaceSymbol ns)
                {
                    var nsName = ns.ToDisplayString();
                    if (MatchesPrefix(nsName, BannedNamespacePrefixes))
                    {
                        errors.Add($"Forbidden namespace import '{nsName}' in behavior scripts.");
                    }
                    else if (NeuronContractDiscovery.IsAuthorityContract(nsName))
                    {
                        errors.Add($"Authority or internal namespace '{nsName}' cannot be imported in behavior scripts.");
                    }
                }
                else if (symbol is INamedTypeSymbol named)
                {
                    CheckTypeSymbol(named);
                }
            }

            base.VisitUsingDirective(node);
        }

        public override void VisitClassDeclaration(ClassDeclarationSyntax node)
        {
            CheckDeclaredType(node);
            CheckModifiers(node.Modifiers);
            base.VisitClassDeclaration(node);
        }

        public override void VisitRecordDeclaration(RecordDeclarationSyntax node)
        {
            CheckDeclaredType(node);
            CheckModifiers(node.Modifiers);
            base.VisitRecordDeclaration(node);
        }

        public override void VisitStructDeclaration(StructDeclarationSyntax node)
        {
            CheckDeclaredType(node);
            CheckModifiers(node.Modifiers);
            base.VisitStructDeclaration(node);
        }

        public override void VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            CheckModifiers(node.Modifiers);
            base.VisitMethodDeclaration(node);
        }

        public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
        {
            CheckModifiers(node.Modifiers);
            base.VisitLocalFunctionStatement(node);
        }

        public override void VisitAttribute(AttributeSyntax node)
        {
            if (semanticModel.GetSymbolInfo(node).Symbol is IMethodSymbol ctor)
            {
                CheckTypeSymbol(ctor.ContainingType);
            }

            base.VisitAttribute(node);
        }

        public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            if (semanticModel.GetTypeInfo(node).Type is { } createdType)
            {
                CheckTypeSymbol(createdType);
            }

            base.VisitObjectCreationExpression(node);
        }

        public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
        {
            if (semanticModel.GetTypeInfo(node).Type is { } createdType)
            {
                CheckTypeSymbol(createdType);
            }

            base.VisitImplicitObjectCreationExpression(node);
        }

        public override void VisitTypeOfExpression(TypeOfExpressionSyntax node)
        {
            if (semanticModel.GetTypeInfo(node.Type).Type is { } typeofType)
            {
                CheckTypeSymbol(typeofType);
            }

            base.VisitTypeOfExpression(node);
        }

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (node.Identifier.Text == "dynamic"
                && semanticModel.GetTypeInfo(node).Type?.TypeKind == TypeKind.Dynamic)
            {
                errors.Add("'dynamic' binding is restricted in behavior scripts.");
            }
            else if (semanticModel.GetSymbolInfo(node).Symbol is ITypeSymbol typeSym)
            {
                CheckTypeSymbol(typeSym);
            }

            base.VisitIdentifierName(node);
        }

        public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            var symbol = semanticModel.GetSymbolInfo(node).Symbol;
            if (symbol is IPropertySymbol prop)
            {
                CheckMemberAccess(prop.ContainingType, prop.Name);
            }
            else if (symbol is IFieldSymbol field)
            {
                CheckMemberAccess(field.ContainingType, field.Name);
            }
            else if (symbol is IEventSymbol ev)
            {
                CheckMemberAccess(ev.ContainingType, ev.Name);
            }

            base.VisitMemberAccessExpression(node);
        }

        public override void VisitTypeOfExpression(TypeOfExpressionSyntax node)
        {
            if (semanticModel.GetTypeInfo(node.Type).Type is INamedTypeSymbol { TypeKind: TypeKind.Interface } iface)
            {
                CheckTypeSymbol(iface);
                var resolved = ResolveLoadedType(ClrTypeName(iface));
                if (resolved is not null && NeuronContractDiscovery.IsDiscoverableContract(resolved))
                {
                    RecordScopedContract(iface);
                }
            }

            base.VisitTypeOfExpression(node);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (semanticModel.GetSymbolInfo(node).Symbol is IMethodSymbol method)
            {
                CheckMemberAccess(method.ContainingType, method.Name);

                foreach (var typeArg in method.TypeArguments)
                {
                    if (typeArg.TypeKind != TypeKind.TypeParameter)
                    {
                        CheckTypeSymbol(typeArg);
                    }
                }

                if (method.ContainingType is { } owner
                    && string.Equals(FullTypeName(owner), IBrainFullName, StringComparison.Ordinal))
                {
                    if (method.Name == nameof(DigitalBrain.IBrain.Get) && method.TypeArguments.Length == 1)
                    {
                        if (method.TypeArguments[0] is INamedTypeSymbol contractSym
                            && contractSym.TypeKind != TypeKind.TypeParameter)
                        {
                            RecordScopedContract(contractSym);
                        }
                    }
                    else if (method.Name == nameof(DigitalBrain.IBrain.On))
                    {
                        if (method.TypeArguments.Length == 1
                            && method.TypeArguments[0] is INamedTypeSymbol sigSym
                            && sigSym.TypeKind != TypeKind.TypeParameter)
                        {
                            RecordSignalAlias(sigSym);
                        }
                        else if (method.TypeArguments.Length == 0 && node.ArgumentList.Arguments.Count > 0)
                        {
                            foreach (var typeofExpr in node.ArgumentList.Arguments[0].Expression.DescendantNodesAndSelf().OfType<TypeOfExpressionSyntax>())
                            {
                                if (semanticModel.GetTypeInfo(typeofExpr.Type).Type is INamedTypeSymbol arraySigSym)
                                {
                                    RecordSignalAlias(arraySigSym);
                                }
                            }
                        }
                    }
                }

                CheckContractAuthorityAndPersonOnly(method);
            }

            base.VisitInvocationExpression(node);
        }

        private void CheckDeclaredType(TypeDeclarationSyntax node)
        {
            if (semanticModel.GetDeclaredSymbol(node) is not INamedTypeSymbol symbol)
            {
                return;
            }

            foreach (var attr in symbol.GetAttributes())
            {
                if (attr.AttributeClass is { } cls
                    && string.Equals(FullTypeName(cls), NeuronAttrFullName, StringComparison.Ordinal))
                {
                    errors.Add($"Behavior scripts cannot declare [Neuron] class '{symbol.Name}'.");
                }
            }

            for (var baseType = symbol.BaseType; baseType is not null; baseType = baseType.BaseType)
            {
                if (string.Equals(FullTypeName(baseType), NeuronBaseFullName, StringComparison.Ordinal))
                {
                    errors.Add($"Behavior scripts cannot inherit from DigitalBrain.Neurons.Neuron ('{symbol.Name}').");
                    break;
                }
            }
        }

        private void CheckModifiers(SyntaxTokenList modifiers)
        {
            foreach (var modifier in modifiers)
            {
                if (modifier.IsKind(SyntaxKind.ExternKeyword))
                {
                    errors.Add("Extern / P/Invoke declarations are restricted in behavior scripts.");
                }
                else if (modifier.IsKind(SyntaxKind.UnsafeKeyword))
                {
                    errors.Add("Unsafe code is restricted in behavior scripts.");
                }
            }
        }

        private void CheckMemberAccess(INamedTypeSymbol? containingType, string memberName)
        {
            if (containingType is null)
            {
                return;
            }

            CheckTypeSymbol(containingType);
            var fullType = FullTypeName(containingType);

            if (fullType == "System.Environment" && BannedEnvironmentMembers.Contains(memberName))
            {
                errors.Add($"'System.Environment.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Reflection.Assembly" && memberName.StartsWith("Load", StringComparison.Ordinal))
            {
                errors.Add($"'System.Reflection.Assembly.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Type" && BannedTypeMembers.Contains(memberName))
            {
                errors.Add($"'System.Type.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Delegate" && BannedDelegateMembers.Contains(memberName))
            {
                errors.Add($"'System.Delegate.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Runtime.CompilerServices.RuntimeHelpers" && BannedRuntimeHelpersMembers.Contains(memberName))
            {
                errors.Add($"'System.Runtime.CompilerServices.RuntimeHelpers.{memberName}' is restricted in behavior scripts.");
            }
        }

        private void CheckTypeSymbol(ITypeSymbol type)
        {
            if (type.TypeKind is TypeKind.Error or TypeKind.TypeParameter)
            {
                return;
            }

            if (type is IArrayTypeSymbol array)
            {
                CheckTypeSymbol(array.ElementType);
                return;
            }

            if (type is IPointerTypeSymbol)
            {
                errors.Add("Pointer types are restricted in behavior scripts.");
                return;
            }

            if (type is not INamedTypeSymbol named)
            {
                return;
            }

            foreach (var arg in named.TypeArguments)
            {
                CheckTypeSymbol(arg);
            }

            var fullName = FullTypeName(named);

            if (ForbiddenOrleansShortNames.Contains(named.Name))
            {
                errors.Add($"Direct Orleans reference '{fullName}' is restricted in behavior scripts.");
                return;
            }

            if (fullName.StartsWith("System.IO.", StringComparison.Ordinal))
            {
                if (!AllowedSystemIoTypes.Contains(fullName))
                {
                    errors.Add($"'{fullName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
                }

                return;
            }

            if (MatchesPrefix(fullName, BannedTypePrefixes))
            {
                errors.Add($"'{fullName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
                return;
            }

            if (named.TypeKind == TypeKind.Interface)
            {
                var clrName = ClrTypeName(named);
                var resolved = ResolveLoadedType(clrName);
                if (NeuronContractDiscovery.IsAuthorityContract(fullName)
                    || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
                {
                    errors.Add($"Authority or internal contract '{fullName}' cannot be referenced by behavior scripts.");
                }
            }
        }

        private void RecordScopedContract(INamedTypeSymbol contractSym)
        {
            var fullName = FullTypeName(contractSym);
            var clrName = ClrTypeName(contractSym);
            var resolved = ResolveLoadedType(clrName);

            if (NeuronContractDiscovery.IsAuthorityContract(fullName)
                || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
            {
                errors.Add($"Authority or internal contract '{fullName}' cannot be acquired by behavior scripts.");
                return;
            }

            scopedContracts.Add(resolved is not null
                ? NeuronContractDiscovery.CanonicalAliasOf(resolved)
                : fullName);
        }

        private void RecordSignalAlias(INamedTypeSymbol sigSym)
        {
            foreach (var attr in sigSym.GetAttributes())
            {
                if (attr.AttributeClass is { } cls
                    && string.Equals(FullTypeName(cls), SignalAttrFullName, StringComparison.Ordinal)
                    && attr.ConstructorArguments.Length > 0
                    && attr.ConstructorArguments[0].Value is string alias
                    && !string.IsNullOrWhiteSpace(alias))
                {
                    subscribedSignals.Add(alias);
                    return;
                }
            }

            var resolved = ResolveLoadedType(ClrTypeName(sigSym));
            if (resolved is not null && typeof(Signal).IsAssignableFrom(resolved))
            {
                subscribedSignals.Add(SignalAliasOf(resolved));
                return;
            }

            subscribedSignals.Add(sigSym.Name);
        }

        private void CheckContractAuthorityAndPersonOnly(IMethodSymbol method)
        {
            if (method.ContainingType is not { TypeKind: TypeKind.Interface } iface)
            {
                return;
            }

            var fullName = FullTypeName(iface);
            var resolved = ResolveLoadedType(ClrTypeName(iface));
            if (NeuronContractDiscovery.IsAuthorityContract(fullName)
                || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
            {
                errors.Add($"Authority or internal contract '{fullName}' cannot be referenced by behavior scripts.");
                return;
            }

            var hasPersonOnly = method.GetAttributes()
                .Concat(method.OriginalDefinition.GetAttributes())
                .Any(static a => a.AttributeClass is { } cls
                    && string.Equals(FullTypeName(cls), PersonOnlyAttrFullName, StringComparison.Ordinal));

            if (!hasPersonOnly && resolved is not null)
            {
                var described = NeuronContractDiscovery.Describe(resolved);
                hasPersonOnly = described.Methods
                    .FirstOrDefault(m => string.Equals(m.Name, method.Name, StringComparison.Ordinal))
                    ?.RequiresPersonApproval == true;
            }

            if (hasPersonOnly)
            {
                personOnlyCalls.Add($"{iface.Name}.{method.Name}");
            }
        }

        private static bool MatchesPrefix(string value, string[] prefixes)
        {
            foreach (var prefix in prefixes)
            {
                var normalizedPrefix = prefix.TrimEnd('.');
                if (string.Equals(value, normalizedPrefix, StringComparison.Ordinal)
                    || value.StartsWith(normalizedPrefix + ".", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

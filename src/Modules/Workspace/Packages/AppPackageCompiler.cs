using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Units;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.Sdk;
using Microsoft.Extensions.DependencyInjection;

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
/// Compiles idiomatic C# Behavior Scripts (<see cref="IBehaviorScript"/> / top-level <see cref="IBrain"/> scripts),
/// legacy <see cref="BrainApp{TState, TSettings}"/> packages, and runtime synapses through <see cref="SynapseCompiler"/>,
/// enforces static PE safety bans, and extracts capability &amp; signal metadata directly from compiled PE metadata.
/// </summary>
internal sealed partial class AppPackageCompiler
{
    internal static AppPackageCompiler Shared { get; } = new();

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
        "System.Diagnostics.Process",
        "System.Net.Http.HttpClient",
        "System.Net.Sockets",
        "System.Runtime.Loader.",
        "System.Runtime.InteropServices.DllImportAttribute",
        "System.Runtime.InteropServices.LibraryImportAttribute",
    ];

    private static readonly string[] BehaviorExtraBannedPrefixes =
    [
        "System.Reflection.Emit",
        "System.Reflection.Assembly",
        "System.Runtime.InteropServices.Marshal",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute",
        "System.Net.",
        "System.Activator",
        "System.AppDomain",
    ];

    private static readonly HashSet<string> AllowedBehaviorSystemIoTypes = new(StringComparer.Ordinal)
    {
        "System.IO.MemoryStream",
        "System.IO.Stream",
        "System.IO.TextWriter",
        "System.IO.StringWriter",
        "System.IO.StringReader",
        "System.IO.SeekOrigin",
        "System.IO.IOException",
    };

    private const string GlobalUsingsPath = "AppGlobalUsings.g.cs";

    private const string GlobalUsingsSource = """
        global using System.Linq;
        global using IntoChat.OS.UI;
        global using IntoChat.Sdk;
        """;

    private readonly SynapseCompiler _compiler;

    public AppPackageCompiler()
        : this(null)
    {
    }

    [ActivatorUtilitiesConstructor]
    public AppPackageCompiler(SynapseCompiler? compiler = null)
    {
        _compiler = compiler ?? SynapseCompiler.Default;
    }

    public CompiledAppPackage Compile(AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.SourceFiles.Length == 0)
        {
            return new CompiledAppPackage(false, [], null, ["Package contains no C# source files."]);
        }

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in package.SourceFiles.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            files[file.Path] = file.Code;
        }

        var isSynapseUnit = files.Values.Any(static code =>
            code.Contains("[Synapse", StringComparison.Ordinal)
            || code.Contains("[DigitalBrain.Synapse", StringComparison.Ordinal));
        if (!isSynapseUnit && !files.ContainsKey(GlobalUsingsPath))
        {
            files[GlobalUsingsPath] = GlobalUsingsSource;
        }

        var build = _compiler.Compile(new SynapseSource(package.Key, files, null));
        if (!build.Success)
        {
            var errors = build.Diagnostics
                .Select(d => $"{d.File}({d.Line}): {d.Id}: {d.Message}")
                .ToArray();
            if (errors.Length == 0)
            {
                errors = ["Compilation failed."];
            }

            return new CompiledAppPackage(false, [], null, errors);
        }

        using var pe = new PEReader(ImmutableArray.Create(build.Assembly));
        var reader = pe.GetMetadataReader();

        var bannedErrors = ValidateBannedApis(reader, isBehaviorScript: false);
        if (bannedErrors.Count > 0)
        {
            return new CompiledAppPackage(false, [], null, [.. bannedErrors]);
        }

        var extracted = ExtractNeeds(reader, package);
        if (extracted.Error is { } metaError)
        {
            return new CompiledAppPackage(false, [], null, [metaError]);
        }

        var digest = AppPackage.ComputeDigest(
            extracted.Package!.Key,
            extracted.Package.Version,
            extracted.Package.SourceFiles,
            extracted.Package.DefaultSettingsJson);

        var finalPackage = extracted.Package with { Digest = digest };
        return new CompiledAppPackage(true, build.Assembly, finalPackage, []);
    }

    public static string ComputeSha256(string csharpSource)
    {
        ArgumentNullException.ThrowIfNull(csharpSource);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csharpSource)));
    }

    public BehaviorCapabilities InspectBehaviorCapabilities(
        string scriptId,
        string csharpSource,
        ICodeOrchestrationAstSanitizer? sanitizer = null)
    {
        var compiled = CompileBehaviorScript(scriptId, csharpSource, sanitizer);
        return compiled.Capabilities;
    }

    public BehaviorScriptCompilation CompileBehaviorScript(
        string scriptId,
        string csharpSource,
        ICodeOrchestrationAstSanitizer? sanitizer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var source = csharpSource ?? string.Empty;
        var sha256 = ComputeSha256(source);

        if (string.IsNullOrWhiteSpace(source))
        {
            var caps = new BehaviorCapabilities(scriptId, sha256, [], [], [], IsValid: false, ["Behavior script source cannot be empty."]);
            return new BehaviorScriptCompilation(false, [], [], caps, caps.ValidationErrors);
        }

        var errors = new List<string>();
        if (sanitizer is not null)
        {
            var astResult = sanitizer.Validate(source);
            if (!astResult.IsValid)
            {
                errors.AddRange(astResult.Diagnostics);
            }
        }

        var files = PrepareBehaviorFiles(scriptId, source);
        var build = _compiler.Compile(new SynapseSource($"behavior-{SanitizeScriptFileName(scriptId)}", files, null));
        if (!build.Success)
        {
            var buildErrors = build.Diagnostics
                .Select(static d => $"{d.File}({d.Line}): {d.Id}: {d.Message}")
                .ToArray();
            errors.AddRange(buildErrors.Length > 0 ? buildErrors : ["Behavior script compilation failed."]);

            var fallbackContracts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var fallbackPersonOnly = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (sanitizer is not null)
            {
                var catalog = BuildAstCatalog();
                var usage = sanitizer.InspectContractUsage(source, catalog);
                foreach (var c in usage.ReferencedContracts) { fallbackContracts.Add(c); }
                foreach (var p in usage.PersonOnlyCalls) { fallbackPersonOnly.Add(p); }
            }

            foreach (var c in ExtractSyntaxFallbackContracts(source))
            {
                fallbackContracts.Add(c);
            }

            var fallbackSignals = ExtractSyntaxFallbackSignals(source);
            var distinctErrors = errors.Distinct(StringComparer.Ordinal).ToArray();
            var failedCaps = new BehaviorCapabilities(
                scriptId,
                sha256,
                [.. fallbackContracts],
                fallbackSignals,
                [.. fallbackPersonOnly],
                IsValid: false,
                distinctErrors);
            return new BehaviorScriptCompilation(false, [], [], failedCaps, distinctErrors);
        }

        using var pe = new PEReader(ImmutableArray.Create(build.Assembly));
        var reader = pe.GetMetadataReader();

        errors.AddRange(ValidateBannedApis(reader, isBehaviorScript: true));
        var (scopedContracts, subscribedSignals, personOnlyCalls, authorityErrors) = ExtractBehaviorCapabilities(pe, reader);
        errors.AddRange(authorityErrors);

        var finalErrors = errors.Distinct(StringComparer.Ordinal).ToArray();
        var capabilities = new BehaviorCapabilities(
            scriptId,
            sha256,
            scopedContracts,
            subscribedSignals,
            personOnlyCalls,
            IsValid: finalErrors.Length == 0,
            finalErrors);

        return finalErrors.Length > 0
            ? new BehaviorScriptCompilation(false, [], [], capabilities, finalErrors)
            : new BehaviorScriptCompilation(true, build.Assembly, build.Symbols, capabilities, []);
    }

    private static List<string> ValidateBannedApis(MetadataReader reader, bool isBehaviorScript = false)
    {
        var errors = new HashSet<string>(StringComparer.Ordinal);

        foreach (var methodHandle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(methodHandle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in sandboxed apps.");
            }
        }

        foreach (var typeHandle in reader.TypeReferences)
        {
            var fullName = FullTypeName(reader, reader.GetTypeReference(typeHandle));
            CheckBannedType(fullName, errors, isBehaviorScript);
        }

        foreach (var memberHandle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(memberHandle);
            var fullType = ResolveTypeName(reader, member.Parent);
            if (string.IsNullOrWhiteSpace(fullType))
            {
                continue;
            }

            CheckBannedType(fullType, errors, isBehaviorScript);

            var memberName = reader.GetString(member.Name);
            if (fullType == "System.Environment" && memberName is "GetEnvironmentVariable" or "GetEnvironmentVariables" or "SetEnvironmentVariable" or "Exit" or "FailFast")
            {
                errors.Add($"'System.Environment.{memberName}' is restricted in sandboxed apps.");
            }
            else if (fullType == "System.Reflection.Assembly" && memberName.StartsWith("Load", StringComparison.Ordinal))
            {
                errors.Add($"'System.Reflection.Assembly.{memberName}' is restricted in sandboxed apps.");
            }
        }

        return [.. errors];
    }

    private static void CheckBannedType(string fullTypeName, HashSet<string> errors, bool isBehaviorScript)
    {
        if (BannedTypePrefixes.Any(prefix => fullTypeName.StartsWith(prefix, StringComparison.Ordinal)))
        {
            errors.Add($"'{fullTypeName}' is restricted in sandboxed apps. Use IntoChat.Sdk capabilities (Brain.Folder / Brain.Notifications / Brain.Ai / Brain.Tables) instead.");
            return;
        }

        if (!isBehaviorScript)
        {
            return;
        }

        if (fullTypeName.StartsWith("System.IO.", StringComparison.Ordinal)
            && !AllowedBehaviorSystemIoTypes.Contains(fullTypeName))
        {
            errors.Add($"'{fullTypeName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
            return;
        }

        if (BehaviorExtraBannedPrefixes.Any(prefix => fullTypeName.StartsWith(prefix, StringComparison.Ordinal)))
        {
            errors.Add($"'{fullTypeName}' is restricted in behavior scripts.");
        }
    }

    private static (AppPackage? Package, string? Error) ExtractNeeds(MetadataReader reader, AppPackage original)
    {
        var provider = MetadataTypeProvider.Instance;
        var appCandidates = new List<(TypeDefinition Type, CustomAttributeValue<string> Attr)>();

        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var typeDef = reader.GetTypeDefinition(typeHandle);
            if ((typeDef.Attributes & (TypeAttributes.Interface | TypeAttributes.Abstract)) != 0)
            {
                continue;
            }

            foreach (var attrHandle in typeDef.GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                if (AttributeTypeName(reader, attr) == typeof(AppAttribute).FullName)
                {
                    appCandidates.Add((typeDef, attr.DecodeValue(provider)));
                    break;
                }
            }
        }

        if (appCandidates.Count == 1)
        {
            return ExtractBrainAppNeeds(reader, provider, appCandidates[0].Type, appCandidates[0].Attr, original);
        }

        if (appCandidates.Count > 1)
        {
            return (null, "App package must declare a single [App] entry class.");
        }

        var synapseNeeds = TryExtractSynapseNeeds(reader, provider);
        if (synapseNeeds is not null)
        {
            return (original with { Needs = synapseNeeds }, null);
        }

        return (null, "App package must declare exactly one concrete class annotated with [IntoChat.Sdk.App(...)].");
    }

    private static (AppPackage? Package, string? Error) ExtractBrainAppNeeds(
        MetadataReader reader,
        MetadataTypeProvider provider,
        TypeDefinition appType,
        CustomAttributeValue<string> appAttr,
        AppPackage original)
    {
        if (!InheritsBrainApp(reader, provider, appType))
        {
            return (null, $"[App] class '{reader.GetString(appType.Name)}' must inherit from IntoChat.Sdk.BrainApp<TState, TSettings>.");
        }

        var attrKey = FixedString(appAttr, 0);
        var key = string.IsNullOrWhiteSpace(attrKey) ? original.Key : attrKey!;
        var title = NamedArg<string>(appAttr, nameof(AppAttribute.Title)) ?? (string.IsNullOrWhiteSpace(original.Title) ? key : original.Title);
        var summary = NamedArg<string>(appAttr, nameof(AppAttribute.Summary)) ?? original.Summary;
        var version = NamedArg<string>(appAttr, nameof(AppAttribute.Version)) ?? original.Version;
        var icon = NamedArg<string>(appAttr, nameof(AppAttribute.Icon)) ?? original.Icon;
        var category = NamedArg<string>(appAttr, nameof(AppAttribute.Category)) ?? original.Category;
        var author = NamedArg<string>(appAttr, nameof(AppAttribute.Author)) ?? original.Author;

        var slots = new List<AppSlotSpec>();
        foreach (var attrHandle in appType.GetCustomAttributes())
        {
            var attr = reader.GetCustomAttribute(attrHandle);
            if (AttributeTypeName(reader, attr) != typeof(AppSlotAttribute).FullName)
            {
                continue;
            }

            var decoded = attr.DecodeValue(provider);
            var slotName = FixedString(decoded, 0);
            var contractType = FixedString(decoded, 1);
            if (string.IsNullOrWhiteSpace(slotName) || string.IsNullOrWhiteSpace(contractType))
            {
                continue;
            }

            var required = NamedArgNullable<bool>(decoded, nameof(AppSlotAttribute.Required)) ?? true;
            var description = NamedArg<string>(decoded, nameof(AppSlotAttribute.Description)) ?? string.Empty;
            var accessRaw = NamedArgNullable<int>(decoded, nameof(AppSlotAttribute.Access)) ?? 0;
            var defaultPath = NamedArg<string>(decoded, nameof(AppSlotAttribute.DefaultPath)) ?? string.Empty;

            slots.Add(new AppSlotSpec(
                slotName,
                NormalizeContractName(contractType),
                required,
                description,
                (FolderAccess)accessRaw,
                defaultPath));
        }

        var signals = new SortedSet<string>(StringComparer.Ordinal);
        var schedules = new SortedSet<string>(StringComparer.Ordinal);
        var commands = new List<AppCommandSpec>();

        foreach (var methodHandle in appType.GetMethods())
        {
            var methodDef = reader.GetMethodDefinition(methodHandle);
            foreach (var attrHandle in methodDef.GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                var attrName = AttributeTypeName(reader, attr);
                if (attrName == typeof(OnSignalAttribute).FullName)
                {
                    var sig = FixedString(attr.DecodeValue(provider), 0);
                    if (!string.IsNullOrWhiteSpace(sig))
                    {
                        signals.Add(sig);
                    }
                }
                else if (attrName == typeof(EveryAttribute).FullName)
                {
                    var cron = FixedString(attr.DecodeValue(provider), 0);
                    if (!string.IsNullOrWhiteSpace(cron))
                    {
                        schedules.Add(cron);
                    }
                }
                else if (attrName == typeof(OnCommandAttribute).FullName)
                {
                    var decoded = attr.DecodeValue(provider);
                    var cmd = FixedString(decoded, 0);
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        var desc = NamedArg<string>(decoded, nameof(OnCommandAttribute.Description)) ?? string.Empty;
                        commands.Add(new AppCommandSpec(cmd, desc));
                    }
                }
            }
        }

        var needs = new AppPackageNeeds([.. slots], [.. signals], [.. schedules], [.. commands]);
        return (original with
        {
            Key = key,
            Version = version,
            Title = title,
            Summary = summary,
            Icon = icon,
            Category = category,
            Author = author,
            Needs = needs,
        }, null);
    }

    private static AppPackageNeeds? TryExtractSynapseNeeds(MetadataReader reader, MetadataTypeProvider provider)
    {
        var hasState = false;
        var hasSynapse = false;
        var signalAliasesByType = new Dictionary<string, string>(StringComparer.Ordinal);
        var signals = new SortedSet<string>(StringComparer.Ordinal);
        var schedules = new SortedSet<string>(StringComparer.Ordinal);
        var slots = new List<AppSlotSpec>();

        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var typeDef = reader.GetTypeDefinition(typeHandle);
            var fullName = FullTypeName(reader, typeDef);
            foreach (var attrHandle in typeDef.GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                var attrName = AttributeTypeName(reader, attr);
                if (attrName == typeof(DigitalBrain.StateAttribute).FullName)
                {
                    hasState = true;
                }
                else if (attrName == typeof(DigitalBrain.SignalAttribute).FullName)
                {
                    var alias = FixedString(attr.DecodeValue(provider), 0);
                    if (!string.IsNullOrWhiteSpace(alias))
                    {
                        signalAliasesByType[fullName] = alias;
                    }
                }
            }
        }

        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var typeDef = reader.GetTypeDefinition(typeHandle);
            foreach (var methodHandle in typeDef.GetMethods())
            {
                var methodDef = reader.GetMethodDefinition(methodHandle);
                foreach (var attrHandle in methodDef.GetCustomAttributes())
                {
                    var attr = reader.GetCustomAttribute(attrHandle);
                    if (AttributeTypeName(reader, attr) != typeof(DigitalBrain.SynapseAttribute).FullName)
                    {
                        continue;
                    }

                    hasSynapse = true;
                    var decoded = attr.DecodeValue(provider);
                    if (decoded.FixedArguments.Length > 1)
                    {
                        var arg0 = decoded.FixedArguments[0].Value as string;
                        if (!string.IsNullOrWhiteSpace(arg0))
                        {
                            var normalized = NormalizeContractName(arg0);
                            if (signalAliasesByType.TryGetValue(normalized, out var mapped))
                            {
                                signals.Add(mapped);
                            }
                            else if (arg0 == typeof(DigitalBrain.Time.Tick).FullName)
                            {
                                // Schedule signal represented below via Every named arg.
                            }
                            else
                            {
                                signals.Add(arg0);
                            }
                        }
                    }

                    var every = NamedArg<string>(decoded, "Every");
                    if (!string.IsNullOrWhiteSpace(every))
                    {
                        schedules.Add(every);
                    }
                }
            }
        }

        if (!hasState || !hasSynapse)
        {
            return null;
        }

        return new AppPackageNeeds([.. slots], [.. signals], [.. schedules], []);
    }

    private static bool InheritsBrainApp(MetadataReader reader, MetadataTypeProvider provider, TypeDefinition typeDef)
    {
        var baseHandle = typeDef.BaseType;
        while (!baseHandle.IsNil)
        {
            var baseName = ResolveTypeName(reader, baseHandle, provider);
            if (baseName == "IntoChat.Sdk.BrainApp`2")
            {
                return true;
            }

            if (baseHandle.Kind == HandleKind.TypeDefinition)
            {
                baseHandle = reader.GetTypeDefinition((TypeDefinitionHandle)baseHandle).BaseType;
            }
            else
            {
                break;
            }
        }

        return false;
    }

    private static string ResolveTypeName(MetadataReader reader, EntityHandle handle, MetadataTypeProvider? provider = null)
        => handle.Kind switch
        {
            HandleKind.TypeReference => FullTypeName(reader, reader.GetTypeReference((TypeReferenceHandle)handle)),
            HandleKind.TypeDefinition => FullTypeName(reader, reader.GetTypeDefinition((TypeDefinitionHandle)handle)),
            HandleKind.TypeSpecification when provider is not null =>
                reader.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(provider, genericContext: null),
            _ => string.Empty,
        };

    private static string FullTypeName(MetadataReader reader, TypeReference typeRef)
    {
        var ns = reader.GetString(typeRef.Namespace);
        var name = reader.GetString(typeRef.Name);
        return string.IsNullOrWhiteSpace(ns) ? name : $"{ns}.{name}";
    }

    private static string FullTypeName(MetadataReader reader, TypeDefinition typeDef)
    {
        var ns = reader.GetString(typeDef.Namespace);
        var name = reader.GetString(typeDef.Name);
        return string.IsNullOrWhiteSpace(ns) ? name : $"{ns}.{name}";
    }

    private static string? AttributeTypeName(MetadataReader reader, CustomAttribute attr)
    {
        return attr.Constructor.Kind switch
        {
            HandleKind.MemberReference => ResolveTypeName(reader, reader.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent),
            HandleKind.MethodDefinition => FullTypeName(
                reader,
                reader.GetTypeDefinition(reader.GetMethodDefinition((MethodDefinitionHandle)attr.Constructor).GetDeclaringType())),
            _ => null,
        };
    }

    private static string? FixedString(CustomAttributeValue<string> value, int index)
        => index < value.FixedArguments.Length ? value.FixedArguments[index].Value as string : null;

    private static T? NamedArg<T>(CustomAttributeValue<string> value, string name) where T : class
    {
        foreach (var pair in value.NamedArguments)
        {
            if (string.Equals(pair.Name, name, StringComparison.Ordinal) && pair.Value is T typed)
            {
                return typed;
            }
        }

        return null;
    }

    private static T? NamedArgNullable<T>(CustomAttributeValue<string> value, string name) where T : struct
    {
        foreach (var pair in value.NamedArguments)
        {
            if (string.Equals(pair.Name, name, StringComparison.Ordinal) && pair.Value is T typed)
            {
                return typed;
            }
        }

        return null;
    }

    private static string NormalizeContractName(string raw)
    {
        var comma = raw.IndexOf(',', StringComparison.Ordinal);
        return (comma >= 0 ? raw[..comma] : raw).Trim();
    }

    private static Dictionary<string, string> PrepareBehaviorFiles(string scriptId, string source)
    {
        var fileName = $"{SanitizeScriptFileName(scriptId)}.cs";
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BehaviorGlobalUsings.g.cs"] = """
                global using System.Linq;
                global using IntoChat.OS.Modules.Apps.Scripts;
                """,
        };

        if (DeclaresBehaviorEntryPoint(source))
        {
            files[fileName] = source;
            return files;
        }

        var (leadingUsings, bodyLines, trailingDeclarations) = SplitTopLevelBehaviorSource(source);
        var sb = new StringBuilder(source.Length + 512);
        foreach (var line in leadingUsings)
        {
            sb.AppendLine(line);
        }

        sb.AppendLine("namespace IntoChat.BehaviorScripts.Generated;");
        sb.AppendLine();
        sb.AppendLine("public sealed class BehaviorEntryPoint : global::IntoChat.OS.Modules.Apps.Scripts.IBehaviorScript");
        sb.AppendLine("{");
        sb.AppendLine("    private global::DigitalBrain.IBrain Brain { get; set; } = default!;");
        sb.AppendLine("    private global::DigitalBrain.IBrain brain => Brain;");
        sb.AppendLine("    private global::System.Threading.CancellationToken ct { get; set; }");
        sb.AppendLine("    private global::System.Threading.CancellationToken cancellationToken => ct;");
        sb.AppendLine();
        sb.AppendLine("    public async global::System.Threading.Tasks.Task RunAsync(");
        sb.AppendLine("        global::DigitalBrain.IBrain brainHost,");
        sb.AppendLine("        global::System.Threading.CancellationToken token)");
        sb.AppendLine("    {");
        sb.AppendLine("        Brain = brainHost;");
        sb.AppendLine("        ct = token;");
        sb.AppendLine("#pragma warning disable CS1998");
        foreach (var line in bodyLines)
        {
            sb.AppendLine(line);
        }
        sb.AppendLine("#pragma warning restore CS1998");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        if (trailingDeclarations.Count > 0)
        {
            sb.AppendLine();
            foreach (var line in trailingDeclarations)
            {
                sb.AppendLine(line);
            }
        }

        files[fileName] = sb.ToString();
        return files;
    }

    private static string SanitizeScriptFileName(string scriptId)
    {
        var chars = scriptId.Trim().Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray();
        return chars.Length == 0 ? "BehaviorScript" : new string(chars);
    }

    private static bool DeclaresBehaviorEntryPoint(string source)
        => BehaviorEntryPointHeader().IsMatch(source);

    private static (List<string> Usings, List<string> Body, List<string> TrailingTypes) SplitTopLevelBehaviorSource(string source)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        var usings = new List<string>();
        var body = new List<string>();
        var trailing = new List<string>();

        var inBody = false;
        var inTrailingTypes = false;
        var braceDepth = 0;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (!inBody)
            {
                if (trimmed.Length == 0
                    || trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith("using ", StringComparison.Ordinal)
                    || trimmed.StartsWith("global using ", StringComparison.Ordinal))
                {
                    if (trimmed.StartsWith("using ", StringComparison.Ordinal) || trimmed.StartsWith("global using ", StringComparison.Ordinal))
                    {
                        usings.Add(line);
                    }
                    else
                    {
                        usings.Add(line);
                    }
                    continue;
                }

                inBody = true;
            }

            if (!inTrailingTypes && braceDepth == 0 && TypeDeclarationHeader().IsMatch(trimmed))
            {
                inTrailingTypes = true;
            }

            if (inTrailingTypes)
            {
                trailing.Add(line);
            }
            else
            {
                body.Add(line);
            }

            braceDepth = UpdateBraceDepth(braceDepth, line);
        }

        return (usings, body, trailing);
    }

    private static int UpdateBraceDepth(int current, string line)
    {
        var inString = false;
        var escaped = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (ch == '\\' && inString)
            {
                escaped = true;
                continue;
            }

            if (ch == '"')
            {
                inString = !inString;
                continue;
            }

            if (inString)
            {
                continue;
            }

            if (ch == '/' && i + 1 < line.Length && line[i + 1] == '/')
            {
                break;
            }

            if (ch == '{') { current++; }
            else if (ch == '}' && current > 0) { current--; }
        }

        return current;
    }

    private static (string[] ScopedContracts, string[] SubscribedSignals, string[] PersonOnlyCalls, string[] AuthorityErrors)
        ExtractBehaviorCapabilities(PEReader pe, MetadataReader reader)
    {
        var scopedContracts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var subscribedSignals = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var personOnlyCalls = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var authorityErrors = new HashSet<string>(StringComparer.Ordinal);
        var contractTypesByName = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var embeddedSignalAliases = ReadDeclaredSignalAliases(reader, MetadataTypeProvider.Instance);

        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var typeDef = reader.GetTypeDefinition(typeHandle);
            foreach (var methodHandle in typeDef.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0)
                {
                    continue;
                }

                var tokens = MethodTokens(pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader());
                var callsUntypedBrainOn = false;
                var candidateSignalTokens = new List<EntityHandle>();

                foreach (var token in tokens)
                {
                    if (token.Kind == HandleKind.MethodSpecification)
                    {
                        var spec = reader.GetMethodSpecification((MethodSpecificationHandle)token);
                        if (TryReadMemberInfo(reader, spec.Method, out var declaringType, out var methodName)
                            && string.Equals(declaringType, typeof(DigitalBrain.IBrain).FullName, StringComparison.Ordinal))
                        {
                            var typeArgs = spec.DecodeSignature(MetadataTypeProvider.Instance, genericContext: null);
                            if (typeArgs.Length == 1)
                            {
                                var targetTypeName = typeArgs[0];
                                if (methodName == nameof(DigitalBrain.IBrain.Get))
                                {
                                    RecordScopedContract(
                                        targetTypeName,
                                        scopedContracts,
                                        authorityErrors,
                                        contractTypesByName);
                                }
                                else if (methodName == nameof(DigitalBrain.IBrain.On))
                                {
                                    RecordSignalAlias(targetTypeName, embeddedSignalAliases, subscribedSignals);
                                }
                            }
                        }
                    }
                    else if (token.Kind == HandleKind.MemberReference)
                    {
                        if (TryReadMemberInfo(reader, token, out var declaringType, out var methodName)
                            && string.Equals(declaringType, typeof(DigitalBrain.IBrain).FullName, StringComparison.Ordinal)
                            && methodName == nameof(DigitalBrain.IBrain.On))
                        {
                            callsUntypedBrainOn = true;
                        }
                    }
                    else if (token.Kind is HandleKind.TypeReference or HandleKind.TypeDefinition)
                    {
                        candidateSignalTokens.Add(token);
                    }
                }

                if (callsUntypedBrainOn)
                {
                    foreach (var sigHandle in candidateSignalTokens)
                    {
                        var typeName = ResolveTypeName(reader, sigHandle, MetadataTypeProvider.Instance);
                        if (string.IsNullOrWhiteSpace(typeName))
                        {
                            continue;
                        }

                        var loaded = ResolveLoadedType(typeName);
                        if ((loaded is not null && typeof(Signal).IsAssignableFrom(loaded) && !loaded.IsAbstract)
                            || embeddedSignalAliases.ContainsKey(typeName))
                        {
                            RecordSignalAlias(typeName, embeddedSignalAliases, subscribedSignals);
                        }
                    }
                }
            }
        }

        // Inspect member calls against scoped contracts to flag [PersonOnly] operations statically.
        foreach (var memberHandle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(memberHandle);
            var fullType = ResolveTypeName(reader, member.Parent, MetadataTypeProvider.Instance);
            if (string.IsNullOrWhiteSpace(fullType))
            {
                continue;
            }

            var contractType = contractTypesByName.TryGetValue(fullType, out var found)
                ? found
                : ResolveLoadedType(fullType);
            if (contractType is null || !contractType.IsInterface)
            {
                continue;
            }

            if (NeuronContractDiscovery.IsAuthorityOrInternal(contractType))
            {
                authorityErrors.Add($"Authority or internal contract '{fullType}' cannot be referenced by behavior scripts.");
                continue;
            }

            var memberName = reader.GetString(member.Name);
            var described = NeuronContractDiscovery.Describe(contractType);
            if (described.Methods.FirstOrDefault(m => string.Equals(m.Name, memberName, StringComparison.Ordinal)) is { RequiresPersonApproval: true })
            {
                personOnlyCalls.Add($"{described.ShortName}.{memberName}");
            }
        }

        return ([.. scopedContracts], [.. subscribedSignals], [.. personOnlyCalls], [.. authorityErrors]);
    }

    private static void RecordScopedContract(
        string clrName,
        SortedSet<string> scopedContracts,
        HashSet<string> authorityErrors,
        Dictionary<string, Type> contractTypesByName)
    {
        if (string.IsNullOrWhiteSpace(clrName) || clrName.StartsWith('!'))
        {
            return;
        }

        var resolved = ResolveLoadedType(clrName);
        if (NeuronContractDiscovery.IsAuthorityContract(clrName)
            || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
        {
            authorityErrors.Add($"Authority or internal contract '{clrName}' cannot be acquired by behavior scripts.");
            return;
        }

        if (resolved is not null)
        {
            contractTypesByName[clrName] = resolved;
            scopedContracts.Add(NeuronContractDiscovery.CanonicalAliasOf(resolved));
        }
        else
        {
            scopedContracts.Add(clrName);
        }
    }

    private static void RecordSignalAlias(
        string clrName,
        IReadOnlyDictionary<string, string> embeddedAliases,
        SortedSet<string> subscribedSignals)
    {
        if (string.IsNullOrWhiteSpace(clrName))
        {
            return;
        }

        if (embeddedAliases.TryGetValue(clrName, out var embeddedAlias))
        {
            subscribedSignals.Add(embeddedAlias);
            return;
        }

        var resolved = ResolveLoadedType(clrName);
        if (resolved is not null && typeof(Signal).IsAssignableFrom(resolved))
        {
            subscribedSignals.Add(SignalAliasOf(resolved));
            return;
        }

        subscribedSignals.Add(clrName);
    }

    private static string SignalAliasOf(Type signal)
        => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.Name;

    private static Dictionary<string, string> ReadDeclaredSignalAliases(MetadataReader reader, MetadataTypeProvider provider)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var typeDef = reader.GetTypeDefinition(typeHandle);
            var fullName = FullTypeName(reader, typeDef);
            foreach (var attrHandle in typeDef.GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                if (AttributeTypeName(reader, attr) == typeof(SignalAttribute).FullName)
                {
                    var alias = FixedString(attr.DecodeValue(provider), 0);
                    if (!string.IsNullOrWhiteSpace(alias))
                    {
                        map[fullName] = alias;
                    }
                }
            }
        }

        return map;
    }

    private static bool TryReadMemberInfo(MetadataReader reader, EntityHandle handle, out string declaringType, out string memberName)
    {
        if (handle.Kind == HandleKind.MemberReference)
        {
            var member = reader.GetMemberReference((MemberReferenceHandle)handle);
            declaringType = ResolveTypeName(reader, member.Parent, MetadataTypeProvider.Instance);
            memberName = reader.GetString(member.Name);
            return !string.IsNullOrWhiteSpace(declaringType);
        }

        if (handle.Kind == HandleKind.MethodDefinition)
        {
            var method = reader.GetMethodDefinition((MethodDefinitionHandle)handle);
            declaringType = FullTypeName(reader, reader.GetTypeDefinition(method.GetDeclaringType()));
            memberName = reader.GetString(method.Name);
            return !string.IsNullOrWhiteSpace(declaringType);
        }

        declaringType = string.Empty;
        memberName = string.Empty;
        return false;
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

    private static AstContractDescriptor[] BuildAstCatalog()
        => [.. NeuronContractDiscovery.Discover().Select(static c => new AstContractDescriptor(
            c.Alias,
            c.FullName,
            c.ShortName,
            c.AllAliases,
            [.. c.Methods.Where(static m => m.RequiresPersonApproval).Select(static m => m.Name)]))];

    private static string[] ExtractSyntaxFallbackContracts(string source)
    {
        var contracts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var discovered = NeuronContractDiscovery.Discover();
        foreach (Match match in BrainGetPattern().Matches(source))
        {
            var rawType = match.Groups["type"].Value.Trim();
            var matched = discovered.FirstOrDefault(c =>
                string.Equals(c.FullName, rawType, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.ShortName, rawType, StringComparison.OrdinalIgnoreCase));
            contracts.Add(matched is not null ? matched.Alias : rawType);
        }

        return [.. contracts];
    }

    private static string[] ExtractSyntaxFallbackSignals(string source)
    {
        var signals = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var loadedSignals = AppDomain.CurrentDomain.GetAssemblies()
            .Where(static a => !a.IsDynamic && !a.IsCollectible)
            .SelectMany(static a =>
            {
                try { return a.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { return ex.Types.OfType<Type>(); }
            })
            .Where(static t => !t.IsAbstract && typeof(Signal).IsAssignableFrom(t))
            .ToArray();

        foreach (Match match in BrainOnPattern().Matches(source))
        {
            var rawType = match.Groups["type"].Value.Trim();
            var matched = loadedSignals.FirstOrDefault(t =>
                string.Equals(t.FullName, rawType, StringComparison.OrdinalIgnoreCase)
                || string.Equals(t.Name, rawType, StringComparison.OrdinalIgnoreCase));
            signals.Add(matched is not null ? SignalAliasOf(matched) : rawType);
        }

        return [.. signals];
    }

    private static readonly (OperandType[] OneByte, OperandType[] TwoByte) IlOperands = BuildIlOperandTables();

    private static (OperandType[] OneByte, OperandType[] TwoByte) BuildIlOperandTables()
    {
        var oneByte = new OperandType[256];
        var twoByte = new OperandType[256];
        Array.Fill(oneByte, OperandType.InlineNone);
        Array.Fill(twoByte, OperandType.InlineNone);
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode code)
            {
                continue;
            }

            var u = unchecked((ushort)code.Value);
            if (u < 0x100)
            {
                oneByte[u] = code.OperandType;
            }
            else if ((u & 0xFF00) == 0xFE00)
            {
                twoByte[u & 0xFF] = code.OperandType;
            }
        }

        return (oneByte, twoByte);
    }

    private static List<EntityHandle> MethodTokens(BlobReader il)
    {
        var tokens = new List<EntityHandle>();
        while (il.RemainingBytes > 0)
        {
            byte first = il.ReadByte();
            var operand = first == 0xFE
                ? IlOperands.TwoByte[il.ReadByte()]
                : IlOperands.OneByte[first];

            switch (operand)
            {
                case OperandType.InlineMethod or OperandType.InlineTok:
                    tokens.Add(MetadataTokens.EntityHandle(il.ReadInt32()));
                    break;
                case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    il.Offset += 1;
                    break;
                case OperandType.InlineVar:
                    il.Offset += 2;
                    break;
                case OperandType.InlineI8 or OperandType.InlineR:
                    il.Offset += 8;
                    break;
                case OperandType.InlineSwitch:
                    var branchCount = il.ReadInt32();
                    il.Offset += 4 * branchCount;
                    break;
                case OperandType.InlineNone:
                    break;
                default:
                    il.Offset += 4;
                    break;
            }
        }

        return tokens;
    }

    [GeneratedRegex(@"^\s*(?:(?:public|internal|private|protected|sealed|abstract|static|partial|readonly|file)\s+)*(?:record|class|struct|interface|enum)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex TypeDeclarationHeader();

    [GeneratedRegex(@"^\s*(?:(?:public|internal|private|protected|sealed|abstract|partial)\s+)*(?:class|record|struct)\s+[A-Za-z_][A-Za-z0-9_]*\s*:[^{;\r\n]*\bIBehaviorScript\b", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex BehaviorEntryPointHeader();

    [GeneratedRegex(@"\b[Bb]rain\s*\.\s*Get\s*<\s*(?<type>[A-Za-z0-9_.]+)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex BrainGetPattern();

    [GeneratedRegex(@"\b[Bb]rain\s*\.\s*On\s*<\s*(?<type>[A-Za-z0-9_.]+)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex BrainOnPattern();

    private sealed class MetadataTypeProvider : ICustomAttributeTypeProvider<string>, ISignatureTypeProvider<string, object?>
    {
        public static MetadataTypeProvider Instance { get; } = new();

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();

        public string GetSystemType() => typeof(Type).FullName!;

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[]";

        public string GetByReferenceType(string elementType) => elementType + "&";

        public string GetPointerType(string elementType) => elementType + "*";

        public string GetPinnedType(string elementType) => elementType;

        public string GetTypeFromDefinition(MetadataReader mr, TypeDefinitionHandle handle, byte rawTypeKind)
            => FullTypeName(mr, mr.GetTypeDefinition(handle));

        public string GetTypeFromReference(MetadataReader mr, TypeReferenceHandle handle, byte rawTypeKind)
            => FullTypeName(mr, mr.GetTypeReference(handle));

        public string GetTypeFromSpecification(MetadataReader mr, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => mr.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetTypeFromSerializedName(string name) => NormalizeContractName(name);

        public PrimitiveTypeCode GetUnderlyingEnumType(string type) => PrimitiveTypeCode.Int32;

        public bool IsSystemType(string type) => string.Equals(type, typeof(Type).FullName, StringComparison.Ordinal);

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType;

        public string GetGenericMethodParameter(object? genericContext, int index) => $"!!{index}";

        public string GetGenericTypeParameter(object? genericContext, int index) => $"!{index}";

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
    }
}

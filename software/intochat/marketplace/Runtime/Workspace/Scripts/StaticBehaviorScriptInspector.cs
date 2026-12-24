using System.Text.RegularExpressions;
using IntoChat.Modules.Apps.Scripts;

namespace IntoChat.Modules.Apps;

/// <summary>
/// Native-AOT static source analyzer for <see cref="IBehaviorScriptCompiler"/>.
/// Inspects signal subscriptions and contract bindings without loading Roslyn or dynamic .pe assemblies.
/// </summary>
internal sealed partial class StaticBehaviorScriptInspector : IBehaviorScriptCompiler
{
    public static StaticBehaviorScriptInspector Shared { get; } = new();

    private static readonly string[] ForbiddenTokens =
    [
        "System.IO.File", "System.IO.Directory", "System.IO.FileStream", "System.Diagnostics.Process",
        "System.Net.Http", "System.Net.Sockets", "System.Reflection.Emit", "System.Runtime.InteropServices.Marshal",
        "DllImport", "LibraryImport", "Assembly.Load", "Environment.GetEnvironmentVariable",
        "IGrainFactory", "SiloNeurons", "unsafe ",
    ];

    public Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();

        var source = csharpSource ?? string.Empty;
        var sha = BehaviorScriptCompilation.ComputeSha256(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            string[] emptyErr = ["Behavior script source cannot be empty."];
            return Task.FromResult(new BehaviorScriptCompilation(
                false, [], [], new BehaviorCapabilities(scriptId, sha, [], [], [], false, emptyErr), emptyErr));
        }

        var errors = new List<string>();
        foreach (var forbidden in ForbiddenTokens)
        {
            if (source.Contains(forbidden, StringComparison.Ordinal))
            {
                errors.Add($"Forbidden host/unsafe API '{forbidden}' is not permitted in Native-AOT behavior definitions.");
            }
        }

        var contracts = new SortedSet<string>(StringComparer.Ordinal);
        SkillPackagerHelpers.DetectEntityContractsInSource(source, contracts);
        if (source.Contains("IBrainMemory", StringComparison.Ordinal) || source.Contains("IMemory", StringComparison.Ordinal))
        {
            contracts.Add("ai.memory");
        }

        var signals = BrainOnSignalRegex()
            .Matches(source)
            .Select(static m => m.Groups[1].Value.Trim())
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var isValid = errors.Count == 0;
        var caps = new BehaviorCapabilities(scriptId, sha, [.. contracts], signals, [], isValid, [.. errors]);
        return Task.FromResult(new BehaviorScriptCompilation(isValid, [], [], caps, [.. errors]));
    }

    public async Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        var csFiles = package.SourceFiles
            .Where(static f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static f => f.Path, StringComparer.Ordinal)
            .ToArray();
        if (csFiles.Length == 0)
        {
            return new CompiledAppPackage(true, [], package, []);
        }

        var combined = string.Join('\n', csFiles.Select(static f => f.Code));
        var inspected = await CompileBehaviorScriptAsync(package.Key, combined, ct).ConfigureAwait(false);
        if (!inspected.Succeeded)
        {
            return new CompiledAppPackage(false, [], null, inspected.Errors);
        }

        var enriched = package with
        {
            Needs = new AppPackageNeeds(
                package.Needs.Slots,
                [.. package.Needs.Signals.Concat(inspected.Capabilities.SubscribedSignals).Distinct(StringComparer.OrdinalIgnoreCase)],
                package.Needs.Schedules,
                package.Needs.Commands),
        };
        return new CompiledAppPackage(
            true,
            [],
            enriched with { Digest = AppPackage.ComputeDigest(enriched.Key, enriched.Version, enriched.SourceFiles, enriched.DefaultSettingsJson) },
            []);
    }

    [GeneratedRegex(@"Brain\.On<\s*([A-Za-z0-9_.]+)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex BrainOnSignalRegex();
}

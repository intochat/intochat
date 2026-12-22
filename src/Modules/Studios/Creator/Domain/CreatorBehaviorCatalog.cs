using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorBehaviorCatalog
{
    public const string DefaultRouterId = "ino/ino-router";
    public const string DefaultReplyId = "ino/ino-reply";
    public const string DefaultMemoryConsolidatorId = "ino/memory-consolidator";
    public const string NewBehaviorTemplateScript = "new-behavior-template.cs";

    private static readonly Lazy<CreatorBehaviorEntry[]> CachedBuiltIns = new(CreateBuiltInBehaviors);

    public static string ComputeSha256(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    }

    public static SkillBundle BuildSkillBundle(
        string publisher,
        string slug,
        string version,
        string title,
        string summary,
        IReadOnlyList<CreatorBehaviorEntry> entries,
        IReadOnlyList<string> requiredContracts,
        DateTimeOffset? publishedAt = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(requiredContracts);

        var safePublisher = NormalizeToken(publisher, "local", lowercase: true);
        var safeSlug = NormalizeToken(slug, "draft", lowercase: true);
        var safeVersion = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim();
        var scripts = entries.OrderBy(static e => e.ScriptId, StringComparer.Ordinal)
            .Select(static e => new ExperienceBehaviorScript(e.ScriptId, e.CSharpSource, e.Sha256)).ToArray();
        var features = entries.OrderBy(static e => e.ScriptId, StringComparer.Ordinal)
            .Select(static e => new ExperienceFeatureFile(e.FeatureFileName, e.FeatureText)).ToArray();
        var contracts = requiredContracts.Where(static c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var published = publishedAt ?? DateTimeOffset.UtcNow;
        var bddCount = features.Sum(static f => CreatorBehaviorVerifier.CountScenarios(f.Content));
        var manifest = BuildBundleManifest($"{safePublisher}/{safeSlug}", safePublisher, safeVersion, title, summary, safeSlug, contracts, scripts.Length, features.Length, published);
        var cert = new EvalCertificate(string.Empty, 1, 1.0, 0.5, 0.5, 0.0, 0, bddCount, bddCount, published, string.Empty, string.Empty);
        var unsigned = new SkillBundle(manifest, [], [], null, scripts, features, cert, string.Empty, string.Empty);
        var (priv, pub) = StudioSkillBundleBuilder.DerivePublisherKeyPair(safePublisher);
        return StudioSkillBundleBuilder.SignBundle(unsigned, priv, pub);
    }

    private static SkillManifest BuildBundleManifest(
        string skillId, string publisher, string version, string title, string summary, string fallbackTitle,
        string[] contracts, int scriptCount, int featureCount, DateTimeOffset published)
        => new(
            SkillId: skillId,
            Publisher: publisher,
            Version: version,
            Title: string.IsNullOrWhiteSpace(title) ? fallbackTitle : title,
            Summary: summary ?? string.Empty,
            Icon: "sparkles",
            Category: "Skill",
            RequiredEntityContracts: contracts,
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: scriptCount,
            FeatureCount: featureCount,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: published);

    private static string NormalizeToken(string value, string fallback, bool lowercase)
    {
        var clean = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().Trim('/');
        return lowercase ? clean.ToLowerInvariant() : clean;
    }

    public static CreatorBehaviorEntry[] BuiltInBehaviors() => CachedBuiltIns.Value;

    private static CreatorBehaviorEntry[] CreateBuiltInBehaviors()
    {
        var routerSource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.RouterScript);
        return
        [
            BuildEntry(DefaultRouterId, "ino-router", "ino", "builtin", CreatorBehaviorTemplates.InoRouterFeatureText, routerSource),
        ];
    }

    public static CreatorBehaviorEntry CreateDraft(string? requestedId, string? experienceId, int existingCount)
    {
        var suffix = string.Create(CultureInfo.InvariantCulture, $"behavior-{existingCount + 1}");
        var scriptId = string.IsNullOrWhiteSpace(requestedId) ? $"custom/{suffix}" : requestedId.Trim();
        var expId = string.IsNullOrWhiteSpace(experienceId)
            ? (scriptId.Contains('/', StringComparison.Ordinal) ? scriptId[..scriptId.IndexOf('/', StringComparison.Ordinal)] : "custom")
            : experienceId.Trim();
        var displayName = scriptId.Contains('/', StringComparison.Ordinal) ? scriptId[(scriptId.LastIndexOf('/') + 1)..] : scriptId;
        return BuildEntry(
            scriptId, displayName, expId, "draft",
            CreatorBehaviorTemplates.NewBehaviorFeatureTemplate(displayName),
            InoBehaviorScripts.ReadSource(NewBehaviorTemplateScript),
            hasUnsavedEdits: true);
    }

    public static CreatorBehaviorEntry[] MergeCatalog(
        IReadOnlyList<CreatorBehaviorEntry> existing,
        IReadOnlyList<BehaviorScriptManifest> mounted)
    {
        var byId = BuiltInBehaviors().ToDictionary(static e => e.ScriptId, StringComparer.Ordinal);
        MergeExistingEntries(byId, existing);
        MergeMountedManifests(byId, mounted);
        return [.. byId.Values.OrderBy(static e => OriginOrder(e.Origin)).ThenBy(static e => e.ScriptId, StringComparer.Ordinal)];
    }

    private static void MergeExistingEntries(Dictionary<string, CreatorBehaviorEntry> byId, IReadOnlyList<CreatorBehaviorEntry> existing)
    {
        foreach (var prev in existing)
        {
            if (prev.Origin == "draft" || prev.HasUnsavedEdits)
            {
                byId[prev.ScriptId] = prev;
            }
            else if (byId.TryGetValue(prev.ScriptId, out var builtin))
            {
                byId[prev.ScriptId] = prev with
                {
                    Origin = builtin.Origin,
                    IsMounted = false,
                    MountStatus = null,
                    MountedSha256 = null,
                    LastError = null,
                    ProcessedCount = 0,
                };
            }
        }
    }

    private static void MergeMountedManifests(Dictionary<string, CreatorBehaviorEntry> byId, IReadOnlyList<BehaviorScriptManifest> mounted)
    {
        foreach (var m in mounted)
        {
            if (string.IsNullOrWhiteSpace(m.ScriptId)) { continue; }
            byId[m.ScriptId] = byId.TryGetValue(m.ScriptId, out var current)
                ? ApplyMountedUpdate(current, m)
                : CreateMountedEntry(m);
        }
    }

    private static CreatorBehaviorEntry ApplyMountedUpdate(CreatorBehaviorEntry current, BehaviorScriptManifest m)
    {
        var hasManifestSource = !current.HasUnsavedEdits && !string.IsNullOrWhiteSpace(m.CSharpSource);
        return current with
        {
            CSharpSource = hasManifestSource ? m.CSharpSource! : current.CSharpSource,
            Sha256 = hasManifestSource && !string.IsNullOrWhiteSpace(m.Sha256) ? m.Sha256 : current.Sha256,
            IsMounted = true,
            MountStatus = m.Status,
            MountedSha256 = m.Sha256,
            ScopedContracts = m.ScopedContracts.Length > 0 ? m.ScopedContracts : current.ScopedContracts,
            SubscribedSignals = m.SubscribedSignals.Length > 0 ? m.SubscribedSignals : current.SubscribedSignals,
            LastError = m.LastError,
            ProcessedCount = m.ProcessedCount,
            ExperienceId = string.IsNullOrWhiteSpace(m.ExperienceId) ? current.ExperienceId : m.ExperienceId,
        };
    }

    private static CreatorBehaviorEntry CreateMountedEntry(BehaviorScriptManifest m)
    {
        var display = m.ScriptId.Contains('/', StringComparison.Ordinal) ? m.ScriptId[(m.ScriptId.LastIndexOf('/') + 1)..] : m.ScriptId;
        var source = !string.IsNullOrWhiteSpace(m.CSharpSource) ? m.CSharpSource : CreatorBehaviorTemplates.BuildStubSourceForMounted(m);
        return new CreatorBehaviorEntry(
            m.ScriptId, display, string.IsNullOrWhiteSpace(m.ExperienceId) ? "mounted" : m.ExperienceId,
            "mounted", CreatorBehaviorTemplates.DefaultSpecForMounted(m), source, m.Sha256,
            m.ScopedContracts, m.SubscribedSignals, [], m.Status != BehaviorMountStatus.Faulted,
            string.IsNullOrWhiteSpace(m.LastError) ? [] : [m.LastError],
            IsMounted: true, MountStatus: m.Status, MountedSha256: m.Sha256, LastError: m.LastError, ProcessedCount: m.ProcessedCount);
    }

    public static CreatorBehaviorEntry BuildEntry(
        string scriptId, string displayName, string experienceId, string origin, string featureText, string csharpSource,
        BehaviorCapabilities? capabilities = null, bool hasUnsavedEdits = false)
    {
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(scriptId, csharpSource, capabilities);
        var sha = capabilities?.Sha256 ?? ComputeSha256(csharpSource);
        var contracts = capabilities?.ScopedContracts ?? [.. summary.Capabilities];
        var signals = capabilities?.SubscribedSignals ?? [.. summary.Triggers];
        var personOnly = capabilities?.PersonOnlyCalls ?? [];
        var isValid = capabilities?.IsValid ?? !string.IsNullOrWhiteSpace(csharpSource);
        var errors = capabilities?.ValidationErrors ?? (string.IsNullOrWhiteSpace(csharpSource) ? ["Behavior script source cannot be empty."] : []);
        return new CreatorBehaviorEntry(
            scriptId, displayName, experienceId, origin, featureText, csharpSource, sha,
            contracts, signals, personOnly, isValid, errors, HasUnsavedEdits: hasUnsavedEdits);
    }

    private static int OriginOrder(string origin) => origin switch
    {
        "builtin" => 0,
        "mounted" => 1,
        "draft" => 2,
        _ => 3,
    };
}

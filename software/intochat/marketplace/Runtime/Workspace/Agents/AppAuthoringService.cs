using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

public enum AuthoredCapabilityKind
{
    Specialist = 0,
    Skill = 1,
    Experience = 2,
    App = 3,
}

internal sealed record AuthoredCapability(
    AuthoredCapabilityKind Kind,
    string AppId,
    string? Handle,
    string Title,
    SoftwareScreenSpec Manifest,
    SoftwareAppPackage Bundle,
    SoftwareSkillPackage? Skill = null)
{
    public CapabilityArtifactRef Artifact() => new($"authored/{AppId}", Kind, Bundle.Version);
}

internal sealed record CapabilityArtifactRef(string Id, AuthoredCapabilityKind Kind, string Version);

internal static class AppAuthoringService
{
    public static AuthoredCapability AuthorSpecialist(SpecialistDraft draft, string? brainId = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var result = SpecialistAuthoring.PrepareCreate(draft, brainId);
        if (!result.Succeeded) { throw new InvalidDataException(result.Error ?? "Invalid specialist."); }
        var manifest = result.Manifest!;
        var id = result.AppId!;
        var bundle = new SoftwareAppPackage(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        return new(AuthoredCapabilityKind.Specialist, id, result.Handle, result.Title ?? manifest.Title, manifest, bundle);
    }

    public static AuthoredCapability AuthorSkillFromMarkdown(
        string? fileName, string? markdown, string? handleOverride = null, string[]? toolSourcesOverride = null,
        string? memoryScopeOverride = null, bool includeTregSlot = false, string? brainId = null, TimeProvider? clock = null)
    {
        var result = SpecialistAuthoring.PrepareSkillImport(fileName, markdown, handleOverride, toolSourcesOverride, memoryScopeOverride, includeTregSlot, brainId);
        if (!result.Succeeded) { throw new InvalidDataException(result.Error ?? "Invalid SKILL.md."); }
        var manifest = result.Manifest!;
        var id = result.AppId!;
        var bundle = new SoftwareAppPackage(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var pub = (brainId ?? "local").Trim().ToLowerInvariant();
        var skillId = $"{pub}/{id.Trim().ToLowerInvariant()}";
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        SoftwareBehaviorScript[] scripts = [new(id, "// SKILL.md authored instructions are represented by the agent manifest.")];
        var skillManifest = new SoftwareSkillManifest(skillId, pub, "1.0.0", manifest.Title, manifest.Description, manifest.Icon ?? "sparkles",
            manifest.Category ?? "Skills", [], 0, 0, 0, scripts.Length, 0, 0L, string.Empty, now);
        var digest = SoftwareSkillPackage.ComputeDigest(skillManifest, [], [], new GiExportedExpertisePack(skillId, 0, [], []), scripts, []);
        var skill = new SoftwareSkillPackage(skillManifest with { Sha256 = digest }, [], [], new(skillId, 0, [], []), scripts, [],
            new(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, 0, 0, now, string.Empty, string.Empty), string.Empty, digest);
        return new(AuthoredCapabilityKind.Skill, id, result.Handle, result.Title ?? manifest.Title, manifest, bundle, skill);
    }

    public static AuthoredCapability AuthorReactiveSkill(
        string skillId, string csharpSource, string? featureText = null, string? title = null, string? summary = null,
        string publisher = "local", string[]? screenAppKeys = null, string[]? requiredContracts = null, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var id = skillId.Contains('/', StringComparison.Ordinal) ? skillId[(skillId.LastIndexOf('/') + 1)..] : skillId;
        var manifest = new SoftwareScreenSpec(string.IsNullOrWhiteSpace(title) ? id : title, summary ?? string.Empty, [], [], [], Category: "Skills",
            Agent: new AppAgent(summary ?? string.Empty));
        var bundle = new SoftwareAppPackage(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var cleanPub = publisher.Trim().ToLowerInvariant();
        var canonicalSkillId = $"{cleanPub}/{id.Trim().ToLowerInvariant()}";
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        SoftwareBehaviorScript[] scripts = [new(skillId, csharpSource)];
        SoftwareFeatureFile[] features = string.IsNullOrWhiteSpace(featureText) ? [] : [new("scenario.feature", featureText)];
        var skillManifest = new SoftwareSkillManifest(canonicalSkillId, cleanPub, "1.0.0", manifest.Title, manifest.Description, "sparkles", "Skills",
            requiredContracts ?? [], 0, 0, 0, scripts.Length, features.Length, 0L, string.Empty, now,
            screenAppKeys is { Length: > 0 } ? screenAppKeys : null, 0);
        var digest = SoftwareSkillPackage.ComputeDigest(skillManifest, [], [], null, scripts, features);
        var skill = new SoftwareSkillPackage(skillManifest with { Sha256 = digest }, [], [], null, scripts, features,
            new(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, features.Length, features.Length, now, string.Empty, string.Empty),
            string.Empty, digest);
        return new(AuthoredCapabilityKind.Skill, id, null, manifest.Title, manifest, bundle, skill);
    }

    public static async Task<AuthoredCapability> AuthorFromDirectoryAsync(
        string directoryPath, string? publisherOverride = null, string? versionOverride = null,
        CancellationToken ct = default, ISkillSignerTrustStore? trustStore = null)
    {
        var skill = await SkillDirectoryPackager.PackDirectoryAsync(directoryPath, publisherOverride, versionOverride, ct).ConfigureAwait(false);
        var effectiveTrustStore = trustStore;
        if (effectiveTrustStore is null
            && InMemorySkillSignerTrustStore.TryParsePublicKeyHex(skill.EvalCertificate?.SignerPublicKey, out var ephemeralPub))
        {
            effectiveTrustStore = InMemorySkillSignerTrustStore.ForSinglePublisherKey(skill.Manifest.Publisher, ephemeralPub);
        }

        var scan = BundlePrivacyAndSafetyScanner.Scan(skill, requireSigned: false, requireFeatureFiles: false, trustStore: effectiveTrustStore);
        if (!scan.Passed)
        {
            throw new InvalidDataException($"Skill directory '{directoryPath}' failed verification: {string.Join("; ", scan.Findings)}");
        }

        var id = skill.Manifest.SkillId.Contains('/', StringComparison.Ordinal)
            ? skill.Manifest.SkillId[(skill.Manifest.SkillId.LastIndexOf('/') + 1)..]
            : skill.Manifest.SkillId;
        var manifest = new SoftwareScreenSpec(skill.Manifest.Title, skill.Manifest.Summary, [], [], [], skill.Manifest.Icon,
            Category: skill.Manifest.Category, Agent: new AppAgent(skill.Manifest.Summary));
        var bundle = new SoftwareAppPackage(id, skill.Manifest.Version, manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        return new(AuthoredCapabilityKind.Skill, id, null, skill.Manifest.Title, manifest, bundle, skill);
    }

    public static AuthoredCapability AuthorApp(
        string appId,
        string? title = null,
        string? csharpSource = null,
        string? description = null,
        string[]? operations = null)
    {
        var slug = NormalizeAppSlug(appId);
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? slug : title.Trim();
        var cleanDescription = string.IsNullOrWhiteSpace(description) ? $"Interactive IntoChat app '{cleanTitle}'." : description.Trim();
        var ops = (operations ?? ["open", "act"])
            .Where(static o => !string.IsNullOrWhiteSpace(o))
            .Select(static o => o.Trim())
            .Distinct(StringComparer.Ordinal)
            .Select(static o => new AppOperation(o, $"Execute '{o}' on app."))
            .ToArray();
        if (ops.Length == 0)
        {
            ops = [new AppOperation("open", "Open the app screen."), new AppOperation("act", "Handle an interactive UI signal.")];
        }

        var manifest = new SoftwareScreenSpec(cleanTitle, cleanDescription, ops, [], [], Icon: "sparkles", Category: "Apps");
        var scriptCode = string.IsNullOrWhiteSpace(csharpSource) ? BuildReactiveAppScript(slug, cleanTitle, cleanDescription) : csharpSource;
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [$"scripts/{slug}.cs"] = scriptCode,
        };
        var bundle = new SoftwareAppPackage(slug, "1.0.0", manifest, cleanDescription, files);
        return new(AuthoredCapabilityKind.App, slug, null, cleanTitle, manifest, bundle);
    }

    public static string NormalizeAppSlug(string? rawAppId)
    {
        var candidate = (rawAppId ?? string.Empty).Trim().ToLowerInvariant();
        if (candidate.StartsWith("app.", StringComparison.Ordinal)) { candidate = candidate[4..]; }
        if (candidate.StartsWith("screen.", StringComparison.Ordinal)) { candidate = candidate[7..]; }
        Span<char> chars = stackalloc char[Math.Min(64, candidate.Length)];
        var len = 0;
        var prevDash = false;
        for (var i = 0; i < candidate.Length && len < chars.Length; i++)
        {
            var ch = candidate[i];
            if (char.IsAsciiLetterOrDigit(ch)) { chars[len++] = ch; prevDash = false; }
            else if (!prevDash && len > 0) { chars[len++] = '-'; prevDash = true; }
        }

        while (len > 0 && chars[len - 1] == '-') { len--; }
        return len == 0 ? "custom-app" : new string(chars[..len]);
    }

    internal static string BuildReactiveAppScript(string slug, string title, string description)
    {
        var escapedTitle = title.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        var escapedDesc = description.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        var escapedSlug = slug.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return $$"""
            using IntoChat.Modules.Apps.Signals;
            using IntoChat.Sdk.UI;
            using IntoChat.Sdk.UI.Screens;

            var viewId = new NeuronId(brain.Id, IView.ViewType, $"apps/{{escapedSlug}}/view");
            var view = brain.Get<IView>(viewId);
            var generation = 1L;
            var clicks = 0;

            async Task RenderAsync()
            {
                var tree = VStack(
                    new Heading("{{escapedTitle}}", Level: 1, Subtitle: "{{escapedDesc}}"),
                    new Card(
                        "Status",
                        $"Interactive activations: {clicks}",
                        [Button("Trigger Action", new AppActionSignal("act"), ButtonVariant.Primary, key: "act")]));
                await view.Publish(generation++, new View("{{escapedTitle}}", tree));
            }

            await RenderAsync();
            await foreach (var ev in brain.On<AppRequested>(ct: ct))
            {
                if (!string.Equals(ev.Signal.Operation, "open", StringComparison.OrdinalIgnoreCase))
                {
                    clicks++;
                }

                await RenderAsync();
            }

            [Signal("act")]
            public sealed record AppActionSignal(string Action = "act") : Signal;
            """;
    }
}

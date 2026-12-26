using IntoChat.Software.Marketplace.Runtime.Shell.Skills;
using IntoChat.Software.Marketplace.Runtime.Workspace.Scripts;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using ISkill = IntoChat.Sdk.Sandbox.ISkill;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Software.Marketplace.Contracts.Behaviors;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Shell;

internal sealed class ShippedInoBehaviorSeeder(
    ILogger<ShippedInoBehaviorSeeder> logger,
    IEnumerable<BuiltInSkillRegistration>? extraSkills = null) : IDefaultBehaviorSeeder
{
    private static readonly string[] AutoMountedSkillIds =
    [
        CodebaseGuardianSkill.SkillId,
        SeniorCSharpDddArchitectSkill.SkillId,
        MeetingZettelkastenSkill.SkillId,
        LottieCreatorSkill.SkillId,
        "intochat/engineering",
    ];

    public async Task EnsureMountedAsync(
        IntoChat.Sdk.Sandbox.ISoftwareHost host,
        CancellationToken ct = default,
        Func<string, ISkill?>? skillResolver = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        var mounted = (await host.ListMountedAsync(ct).ConfigureAwait(false))
            .ToDictionary(static m => m.SoftwareKey, StringComparer.Ordinal);
        await MountDefaultInoAsync(host, mounted, skillResolver, ct).ConfigureAwait(false);
        await MountAutoSkillsAsync(host, mounted, skillResolver, ct).ConfigureAwait(false);
    }

    public async Task<string[]> GetMountedSpecialistHandlesAsync(IntoChat.Sdk.Sandbox.ISoftwareHost host, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var mounted = await host.ListMountedAsync(ct).ConfigureAwait(false);
        var ids = mounted.Select(static m => m.SoftwareKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var handles = new List<string>(4);
        if (ids.Contains("swe/intake") || ids.Contains("swe/architect")) { handles.Add("architect"); handles.Add("software-engineering"); }
        if (ids.Contains("creative-studio/director")) { handles.Add("creative-director"); handles.Add("creative-studio"); }
        if (ids.Contains(LottieCreatorSkill.ScriptId)) { handles.Add("lottie-creator"); }
        return [.. handles];
    }

    private async Task MountDefaultInoAsync(IntoChat.Sdk.Sandbox.ISoftwareHost host, Dictionary<string, IntoChat.Sdk.Sandbox.UserSoftwareManifest> mounted, Func<string, ISkill?>? skillResolver, CancellationToken ct)
    {
        foreach (var retiredId in EmbeddedScriptReader.RetiredInoScriptIds)
        {
            if (mounted.ContainsKey(retiredId)) { await host.UnmountAsync(retiredId, ct).ConfigureAwait(false); }
        }

        foreach (var (scriptId, fileName) in EmbeddedScriptReader.DefaultInoScripts)
        {
            var source = EmbeddedScriptReader.ReadSource(fileName);
            var sha = EmbeddedScriptReader.ComputeSha256(source);
            var consented = await EnsureScriptMountedAsync(host, mounted, scriptId, source, sha, EmbeddedScriptReader.InoExperienceId, ct).ConfigureAwait(false);
            await TrySyncSkillAsync(skillResolver, scriptId, source, string.Empty, $"Default Ino reactive skill ({fileName}).", sha, consented, ct).ConfigureAwait(false);
        }
    }

    private async Task MountAutoSkillsAsync(IntoChat.Sdk.Sandbox.ISoftwareHost host, Dictionary<string, IntoChat.Sdk.Sandbox.UserSoftwareManifest> mounted, Func<string, ISkill?>? skillResolver, CancellationToken ct)
    {
        var bundles = ShippedSkillCatalog.All
            .Concat(extraSkills?.Select(static r => r.Bundle) ?? [])
            .GroupBy(static b => b.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var skillId in AutoMountedSkillIds.Concat(bundles.Keys.Where(static k => k is "intochat/software-engineering" or "intochat/creative-studio" or "intochat/remove-background")))
        {
            if (bundles.TryGetValue(skillId, out var bundle))
            {
                await MountBundleScriptsAsync(host, mounted, bundle, skillResolver, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task MountBundleScriptsAsync(IntoChat.Sdk.Sandbox.ISoftwareHost host, Dictionary<string, IntoChat.Sdk.Sandbox.UserSoftwareManifest> mounted, SoftwareSkillPackage bundle, Func<string, ISkill?>? skillResolver, CancellationToken ct)
    {
        var experienceId = $"skill:{bundle.Manifest.SkillId}";
        var defaultFeatureText = bundle.FeatureFiles is { Length: > 0 } ? bundle.FeatureFiles[0].Content : string.Empty;
        foreach (var script in bundle.Scripts ?? [])
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
            var normalizedId = IScriptCursor.Name(script.ScriptId.Trim());
            var source = script.Source ?? string.Empty;
            var sha = EmbeddedScriptReader.ComputeSha256(source);
            var consented = await EnsureScriptMountedAsync(host, mounted, normalizedId, source, sha, experienceId, ct).ConfigureAwait(false);
            if (consented is not null)
            {
                await TrySyncSkillAsync(skillResolver, normalizedId, source, defaultFeatureText, $"{bundle.Manifest.Title} ({normalizedId}).", sha, consented, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<string[]?> EnsureScriptMountedAsync(IntoChat.Sdk.Sandbox.ISoftwareHost host, Dictionary<string, IntoChat.Sdk.Sandbox.UserSoftwareManifest> mounted, string scriptId, string source, string sha, string experienceId, CancellationToken ct)
    {
        _ = experienceId;
        if (mounted.TryGetValue(scriptId, out var existing)
            && string.Equals(existing.Sha256, sha, StringComparison.OrdinalIgnoreCase))
        {
            return existing.ScopedContracts;
        }

        try
        {
            var manifest = await host.MountAsync(scriptId, source, featureGherkin: null, sha, ct: ct).ConfigureAwait(false);
            mounted[scriptId] = manifest;
            return manifest.ScopedContracts;
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning("Failed auto-mounting shipped script '{ScriptId}': {Errors}", scriptId, ex.Message);
            return null;
        }
    }

    private async Task TrySyncSkillAsync(Func<string, ISkill?>? skillResolver, string scriptId, string source, string featureText, string summary, string sha, string[]? consented, CancellationToken ct)
    {
        if (consented is null || skillResolver?.Invoke(scriptId) is not { } skill) { return; }
        try { await skill.SyncInstalled(new SkillInstalledSeed(scriptId, summary, source, featureText, sha, consented), ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Optional ISkill sync skipped for shipped skill script '{ScriptId}'.", scriptId);
        }
    }
}

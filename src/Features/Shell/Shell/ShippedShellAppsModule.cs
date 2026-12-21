using DigitalBrain.Modules;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps;

[Module("os-apps")]
public sealed class ShippedShellAppsModule : Module
{
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [], Settings: [], Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RegisterServices(services);
    }

    public static void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        ShippedSkillCatalog.Register(services);
        services.TryAddSingleton<IDefaultBehaviorSeeder, ShippedInoBehaviorSeeder>();
        if (!services.Any(static d => d.ServiceType == typeof(IntoChat.OS.Modules.Apps.CompiledAppsRegistration)
            && d.ImplementationInstance is IntoChat.OS.Modules.Apps.CompiledAppsRegistration reg && reg.Assembly == typeof(ShippedShellAppsModule).Assembly))
        {
            services.AddSingleton(new IntoChat.OS.Modules.Apps.CompiledAppsRegistration(typeof(ShippedShellAppsModule).Assembly));
        }
    }

    private sealed class ShippedInoBehaviorSeeder(
        ILogger<ShippedInoBehaviorSeeder> logger,
        IEnumerable<ShippedSkillRegistration>? extraSkills = null) : IDefaultBehaviorSeeder
    {
        private static readonly string[] AutoMountedSkillIds =
        [
            CodebaseGuardianSkill.SkillId,
            SeniorCSharpDddArchitectSkill.SkillId,
            MeetingZettelkastenSkill.SkillId,
            SwarmOrchestratorSkill.SkillId,
            SelfHostingFactorySkill.SkillId,
            LottieCreatorSkill.SkillId,
            MissionPlannerSkill.SkillId,
            DisciplinedExecutorSkill.SkillId,
            RuntimeSentinelSkill.SkillId,
        ];

        public async Task EnsureMountedAsync(
            IBehaviorHost host,
            CancellationToken ct = default,
            Func<string, ISkill?>? skillResolver = null)
        {
            ArgumentNullException.ThrowIfNull(host);
            var mounted = (await host.ListMounted(ct).ConfigureAwait(false))
                .ToDictionary(static m => m.ScriptId, StringComparer.Ordinal);
            await MountDefaultInoAsync(host, mounted, skillResolver, ct).ConfigureAwait(false);
            await MountAutoSkillsAsync(host, mounted, skillResolver, ct).ConfigureAwait(false);
        }

        public async Task<string[]> GetMountedSpecialistHandlesAsync(IBehaviorHost host, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(host);
            var mounted = await host.ListMounted(ct).ConfigureAwait(false);
            var ids = mounted.Select(static m => m.ScriptId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var handles = new List<string>(4);
            if (ids.Contains("swe/intake") || ids.Contains("swe/architect"))
            {
                handles.Add("architect");
                handles.Add("software-engineering");
            }

            if (ids.Contains("creative-studio/director"))
            {
                handles.Add("creative-director");
                handles.Add("creative-studio");
            }

            if (ids.Contains(LottieCreatorSkill.ScriptId))
            {
                handles.Add("lottie-creator");
            }

            return [.. handles];
        }

        private async Task MountDefaultInoAsync(
            IBehaviorHost host,
            Dictionary<string, BehaviorScriptManifest> mounted,
            Func<string, ISkill?>? skillResolver,
            CancellationToken ct)
        {
            foreach (var retiredId in EmbeddedScriptReader.RetiredInoScriptIds)
            {
                if (mounted.ContainsKey(retiredId))
                {
                    await host.Unmount(retiredId, ct).ConfigureAwait(false);
                }
            }

            foreach (var (scriptId, fileName) in EmbeddedScriptReader.DefaultInoScripts)
            {
                var source = EmbeddedScriptReader.ReadSource(fileName);
                var sha = EmbeddedScriptReader.ComputeSha256(source);
                var consented = await EnsureScriptMountedAsync(host, mounted, scriptId, source, sha, EmbeddedScriptReader.InoExperienceId, ct).ConfigureAwait(false);
                await TrySyncSkillAsync(skillResolver, scriptId, source, string.Empty, $"Default Ino reactive skill ({fileName}).", sha, consented, ct).ConfigureAwait(false);
            }
        }

        private async Task MountAutoSkillsAsync(
            IBehaviorHost host,
            Dictionary<string, BehaviorScriptManifest> mounted,
            Func<string, ISkill?>? skillResolver,
            CancellationToken ct)
        {
            var bundles = ShippedSkillCatalog.All
                .Concat(extraSkills?.Select(static r => r.Bundle) ?? [])
                .GroupBy(static b => b.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var skillId in AutoMountedSkillIds.Concat(bundles.Keys.Where(static k => k is "intochat/software-engineering" or "intochat/creative-studio")))
            {
                if (!bundles.TryGetValue(skillId, out var bundle))
                {
                    continue;
                }

                await MountBundleScriptsAsync(host, mounted, bundle, skillResolver, ct).ConfigureAwait(false);
            }
        }

        private async Task MountBundleScriptsAsync(
            IBehaviorHost host,
            Dictionary<string, BehaviorScriptManifest> mounted,
            SkillBundle bundle,
            Func<string, ISkill?>? skillResolver,
            CancellationToken ct)
        {
            var experienceId = $"skill:{bundle.Manifest.SkillId}";
            var defaultFeatureText = bundle.FeatureFiles is { Length: > 0 } ? bundle.FeatureFiles[0].Content : string.Empty;
            foreach (var script in bundle.Scripts ?? [])
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId))
                {
                    continue;
                }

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

        private async Task<string[]?> EnsureScriptMountedAsync(
            IBehaviorHost host,
            Dictionary<string, BehaviorScriptManifest> mounted,
            string scriptId,
            string source,
            string sha,
            string experienceId,
            CancellationToken ct)
        {
            if (mounted.TryGetValue(scriptId, out var existing)
                && string.Equals(existing.Sha256, sha, StringComparison.OrdinalIgnoreCase)
                && existing.Status is BehaviorMountStatus.Running or BehaviorMountStatus.Mounted)
            {
                _ = await host.RefreshGrants(scriptId, ct).ConfigureAwait(false);
                return existing.ScopedContracts;
            }

            var result = await host.Mount(scriptId, source, sha, experienceId: experienceId, ct: ct).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                logger.LogWarning("Failed auto-mounting shipped script '{ScriptId}': {Errors}", scriptId, string.Join("; ", result.Errors));
                return null;
            }

            if (result.Manifest is not null)
            {
                mounted[scriptId] = result.Manifest;
            }

            return result.Manifest?.ScopedContracts ?? [];
        }

        private async Task TrySyncSkillAsync(
            Func<string, ISkill?>? skillResolver,
            string scriptId,
            string source,
            string featureText,
            string summary,
            string sha,
            string[]? consented,
            CancellationToken ct)
        {
            if (consented is null || skillResolver?.Invoke(scriptId) is not { } skill)
            {
                return;
            }

            try
            {
                await skill.SyncInstalled(new SkillInstalledSeed(scriptId, summary, source, featureText, sha, consented), ct).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "Optional ISkill sync skipped for shipped skill script '{ScriptId}'.", scriptId);
            }
        }
    }
}

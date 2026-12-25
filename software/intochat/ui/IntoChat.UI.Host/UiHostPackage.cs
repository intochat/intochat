using IntoChat.Apps.DevUI;
using IntoChat.Apps.Gallery;
using IntoChat.Apps.Marketplace;
using IntoChat.Apps.MediaGallery;
using IntoChat.Apps.Settings;
using IntoChat.Apps.Skills;
using IntoChat.Apps.Tasks;
using IntoChat.Apps.Usage;
using IntoChat.Apps.WorkspaceApps;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Behaviors;
using IntoChat.Modules.Linear.Screens;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.UI.Host;

[SoftwarePackage("intochat", "ui", "1.0.0")]
public sealed class UiHostPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "ui");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(UiHostPackage),
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat UI",
        Description = "Primary native desktop, bare-metal DRM, mobile, and WebBundle client UI for IntoChat.OS.",
        Category = SoftwareCategory.System,
        Delivery = SoftwareDeliveryKind.NativeBinary,
        Isolation = SoftwareIsolation.HostTrusted,
        Hosting = new SoftwareHosting(
            ResourceName: "ui",
            OptionsSection: SoftwareConfiguration.Section(SoftwareId),
            WebBundle: new SoftwareWebBundle(
                "https://releases.intochat.io/software/intochat/ui/1.0.0/ui-web.zip",
                StaticPathPrefix: "/"),
            Environment: new Dictionary<string, string>
            {
                ["INTOCHATOS_UI"] = "desk",
                ["INTOCHATOS_CHAT"] = "main",
            }),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RegisterBuiltInScreens();
        ShippedSkillCatalog.Register(services);
        services.TryAddSingleton<IDefaultBehaviorSeeder, ShippedInoBehaviorSeeder>();
    }

    private static void RegisterBuiltInScreens()
    {
        FeatureCatalog.RegisterScreen(typeof(SettingsApp), static () => SettingsApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(MarketplaceApp), static () => MarketplaceApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(GalleryApp), static () => GalleryApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(MediaGalleryApp), static () => MediaGalleryApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(TasksApp), static () => TasksApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(LinearApp), static () => LinearApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(UsageApp), static () => UsageApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(DevUiApp), static () => DevUiApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(DataStudioApp), static () => DataStudioApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(MarkdrawApp), static () => MarkdrawApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(CalculatorApp), static () => CalculatorApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(BrowserApp), static () => BrowserApp.Bundle);
        FeatureCatalog.RegisterScreen(typeof(MemoryApp), static () => MemoryApp.Bundle);
    }

    private sealed class ShippedInoBehaviorSeeder(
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
            if (ids.Contains("swe/intake") || ids.Contains("swe/architect")) { handles.Add("architect"); handles.Add("software-engineering"); }
            if (ids.Contains("creative-studio/director")) { handles.Add("creative-director"); handles.Add("creative-studio"); }
            if (ids.Contains(LottieCreatorSkill.ScriptId)) { handles.Add("lottie-creator"); }
            return [.. handles];
        }

        private async Task MountDefaultInoAsync(IBehaviorHost host, Dictionary<string, BehaviorScriptManifest> mounted, Func<string, ISkill?>? skillResolver, CancellationToken ct)
        {
            foreach (var retiredId in EmbeddedScriptReader.RetiredInoScriptIds)
            {
                if (mounted.ContainsKey(retiredId)) { await host.Unmount(retiredId, ct).ConfigureAwait(false); }
            }

            foreach (var (scriptId, fileName) in EmbeddedScriptReader.DefaultInoScripts)
            {
                var source = EmbeddedScriptReader.ReadSource(fileName);
                var sha = EmbeddedScriptReader.ComputeSha256(source);
                var consented = await EnsureScriptMountedAsync(host, mounted, scriptId, source, sha, EmbeddedScriptReader.InoExperienceId, ct).ConfigureAwait(false);
                await TrySyncSkillAsync(skillResolver, scriptId, source, string.Empty, $"Default Ino reactive skill ({fileName}).", sha, consented, ct).ConfigureAwait(false);
            }
        }

        private async Task MountAutoSkillsAsync(IBehaviorHost host, Dictionary<string, BehaviorScriptManifest> mounted, Func<string, ISkill?>? skillResolver, CancellationToken ct)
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

        private async Task MountBundleScriptsAsync(IBehaviorHost host, Dictionary<string, BehaviorScriptManifest> mounted, SoftwareSkillPackage bundle, Func<string, ISkill?>? skillResolver, CancellationToken ct)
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

        private async Task<string[]?> EnsureScriptMountedAsync(IBehaviorHost host, Dictionary<string, BehaviorScriptManifest> mounted, string scriptId, string source, string sha, string experienceId, CancellationToken ct)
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

            if (result.Manifest is not null) { mounted[scriptId] = result.Manifest; }
            return result.Manifest?.ScopedContracts ?? [];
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
}

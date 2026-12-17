using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using IntoChat.CreativeStudio;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.SoftwareEngineering;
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
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.SoftwareEngineering.Contracts.SweSignalsJsonContext.Default);
        ShippedSkillCatalog.Register(services);
        services.TryAddSingleton<IDefaultBehaviorSeeder, ShippedInoBehaviorSeeder>();
        services.TryAddSingleton<ISkillVerifier, CreatorSkillVerifier>();
        services.AddEgressClient(
            ArtCraftWasmBundleManager.EgressClientName,
            EgressPolicy.Public);
    }

    private sealed class ShippedInoBehaviorSeeder(ILogger<ShippedInoBehaviorSeeder> logger) : IDefaultBehaviorSeeder
    {
        private static readonly string[] AutoMountedSkillIds =
        [
            SoftwareEngineeringSkill.Id,
            CreativeStudioSkill.Id,
            CodebaseGuardianSkill.SkillId,
            SeniorCSharpDddArchitectSkill.SkillId,
        ];

        private readonly ILogger _logger = logger;

        public async Task EnsureMountedAsync(
            IBehaviorHost host,
            CancellationToken ct = default,
            Func<string, ISkill?>? skillResolver = null)
        {
            ArgumentNullException.ThrowIfNull(host);

            await InoBehaviorScripts.EnsureDefaultBehaviorsMountedAsync(host, ct, skillResolver, _logger).ConfigureAwait(false);

            var mounted = await host.ListMounted(ct).ConfigureAwait(false);
            var mountedById = mounted.ToDictionary(static m => m.ScriptId, StringComparer.Ordinal);

            foreach (var skillId in AutoMountedSkillIds)
            {
                var bundle = ShippedSkillCatalog.FindById(skillId);
                if (bundle is null)
                {
                    continue;
                }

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
                    var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
                    string[] consented;

                    if (mountedById.TryGetValue(normalizedId, out var existing))
                    {
                        consented = existing.ScopedContracts;
                    }
                    else
                    {
                        var result = await host.Mount(normalizedId, source, sha, experienceId: experienceId, ct: ct).ConfigureAwait(false);
                        if (!result.Succeeded)
                        {
                            _logger.LogWarning(
                                "Failed auto-mounting shipped skill script '{ScriptId}' from '{SkillId}': {Errors}",
                                normalizedId,
                                bundle.Manifest.SkillId,
                                string.Join("; ", result.Errors));
                            continue;
                        }

                        consented = result.Manifest?.ScopedContracts ?? [];
                        if (result.Manifest is not null)
                        {
                            mountedById[normalizedId] = result.Manifest;
                        }
                    }

                    if (skillResolver?.Invoke(normalizedId) is { } skill)
                    {
                        try
                        {
                            await skill.SyncInstalled(
                                new SkillInstalledSeed(
                                    Title: normalizedId,
                                    Summary: $"{bundle.Manifest.Title} ({normalizedId}).",
                                    CSharpSource: source,
                                    FeatureText: defaultFeatureText,
                                    Sha256: sha,
                                    ConsentedContracts: consented),
                                ct).ConfigureAwait(false);
                        }
                        catch (Exception error) when (error is not OperationCanceledException)
                        {
                            _logger.LogDebug(error, "Optional ISkill sync skipped for shipped skill script '{ScriptId}'.", normalizedId);
                        }
                    }
                }
            }
        }

        public async Task<string[]> GetMountedSpecialistHandlesAsync(
            IBehaviorHost host,
            CancellationToken ct = default)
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

            return [.. handles];
        }
    }
}

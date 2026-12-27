using IntoChat.Software.Knowledge.Contracts;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Knowledge.Internal;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Knowledge;

internal sealed class KnowledgeOptionsValidator : IValidateOptions<KnowledgeOptions>
{
    public ValidateOptionsResult Validate(string? name, KnowledgeOptions options)
    {
        if (options.AutoRecompileThreshold < 1)
        {
            return ValidateOptionsResult.Fail("AutoRecompileThreshold must be >= 1.");
        }

        if (options.MaxVennIntervalWidth is <= 0.0 or > 1.0)
        {
            return ValidateOptionsResult.Fail("MaxVennIntervalWidth must be in (0, 1].");
        }

        return ValidateOptionsResult.Success;
    }
}

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class KnowledgeSoftware : ISoftware<KnowledgeOptions, KnowledgeOptionsValidator>
{
    public const string ManifestName = "knowledge";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Knowledge",
        Description = "Per-brain Knowledge Graph, Venn-Abers DecisionGate, and PortableKnowledgeGraph v2 Packs.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(KnowledgeSoftware),
        NeuronTypes = [typeof(KnowledgeGraph), typeof(DecisionGate)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IKnowledge).Assembly,
        Provides = [new CapabilityId("knowledge", 1)],
        ProvidedCapabilities = ["knowledge.graph", "knowledge.decision-gate"],
    };

    public static void BindOptions(KnowledgeOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, KnowledgeSettingsContributor>());
    }
}

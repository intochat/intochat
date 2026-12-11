using System.Reflection;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Journaling.Json;
using Orleans.Serialization;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class DurableGrainJournalingFacts
{
    [Fact]
    public void EveryOrleansGrainInterfacePassesSerializerConfigurationValidator()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.UseOrleans(silo =>
        {
            silo.UseLocalhostClustering();
            silo.Services.AddSerializer(serializer =>
            {
                foreach (var assembly in ProductionArchitecture.Assemblies)
                {
                    serializer.AddAssembly(assembly);
                }
            });
        });

        using var host = builder.Build();
        var validators = host.Services.GetServices<IConfigurationValidator>()
            .Where(static v => v.GetType().Name.Contains("SerializerConfigurationValidator", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(validators);
        foreach (var validator in validators)
        {
            validator.ValidateConfiguration();
        }
    }

    [Fact]
    public void EveryDurableGrainStatePayloadHasRegisteredSourceGeneratedJsonTypeInfo()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("IntoChatOS:Home", ":memory:")])
            .Build();

        BrainStorageHosting.AddDefaultJournalFormatResolvers(services);
        AIModule.ConfigureServices(services, config);

        using var provider = services.BuildServiceProvider();
        var serializerOptions = provider.GetRequiredService<IOptions<JsonJournalOptions>>().Value.SerializerOptions;

        // Orleans.Journaling's internal JournaledStateManager requires <string, uint> dictionary metadata in addition to grain fields.
        var requiredTypes = new HashSet<Type> { typeof(string), typeof(uint) };

        var durableGrains = ProductionArchitecture.Types
            .Where(static t => t is { IsClass: true, IsAbstract: false } && typeof(DurableGrain).IsAssignableFrom(t))
            .ToArray();

        Assert.NotEmpty(durableGrains);

        foreach (var grainType in durableGrains)
        {
            foreach (var field in grainType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType.IsGenericType
                    && string.Equals(field.FieldType.Namespace, "Orleans.Journaling", StringComparison.Ordinal))
                {
                    foreach (var arg in field.FieldType.GetGenericArguments())
                    {
                        requiredTypes.Add(Nullable.GetUnderlyingType(arg) ?? arg);
                    }
                }
            }
        }

        var missing = requiredTypes
            .Where(type => !serializerOptions.TryGetTypeInfo(type, out _))
            .Select(static type => type.FullName ?? type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            missing.Length == 0,
            "DurableGrain payload types missing from JsonJournalOptions:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }
}

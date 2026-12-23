using System.Reflection;
using IntoChat.Contracts;
using IntoChat.Neurons;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Devices.Runtimes.LlamaCpp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit;

public sealed class NeuronAliasBootSmokeTests
{
    [Fact]
    public void IMemoryScoped_RoutesToHostedMemoryNeuron()
    {
        var defaultType = typeof(IBrainMemory).GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
        var defaultKey = typeof(IBrainMemory).GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;

        Assert.Equal(IBrainMemory.NeuronType, defaultType);
        Assert.Equal(IBrainMemory.DefaultKey, defaultKey);

        var hostedTypes = typeof(BrainMemoryNeuron).Assembly
            .GetTypes()
            .Select(t => (Type: t, Attr: t.GetCustomAttribute<NeuronAttribute>(inherit: false)))
            .Where(x => x.Attr is not null)
            .ToDictionary(x => x.Attr!.Type, x => x.Type, StringComparer.Ordinal);

        Assert.True(hostedTypes.TryGetValue(defaultType!, out var hostClass), $"No neuron class is hosted for type '{defaultType}'.");
        Assert.True(typeof(IBrainMemory).IsAssignableFrom(hostClass), $"{hostClass.Name} must implement {nameof(IBrainMemory)}.");
        Assert.True(typeof(IBrainMemory).IsDefined(typeof(MemoryScopedAttribute), inherit: false), $"{nameof(IBrainMemory)} must carry [MemoryScoped].");
    }

    [Fact]
    public void ProviderClientBuilder_ClampsOpenRouterDefaultMaxOutputTokensTo8192()
    {
        Assert.Equal(8_192, ProviderClientBuilder.DefaultOpenAiCompatibleMaxOutputTokens);
        Assert.True(ProviderClientBuilder.UsesOpenAiCompatibleMaxTokensDefault(AiProvider.OpenRouter));
        Assert.True(ProviderClientBuilder.UsesOpenAiCompatibleMaxTokensDefault(AiProvider.OpenAICompatible));
        Assert.True(ProviderClientBuilder.UsesOpenAiCompatibleMaxTokensDefault(AiProvider.OpenAI));
        Assert.False(ProviderClientBuilder.UsesOpenAiCompatibleMaxTokensDefault(AiProvider.Ollama));
        Assert.False(ProviderClientBuilder.UsesOpenAiCompatibleMaxTokensDefault(AiProvider.LlamaCpp));
    }

    [Fact]
    public void DevicesModule_RegistersLlamaCppByDefaultOnLocalTopology()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Topology"] = "local",
            })
            .Build();

        DevicesHosting.ConfigureServices(services, config);

        Assert.Contains(services, s => s.ServiceType == typeof(LlamaCppRuntime));
    }

    [Fact]
    public void DevicesModule_AutoEnablesLlamaCppOnCloudTopologyWhenModelDirExists()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-llamacpp-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        File.WriteAllBytes(Path.Combine(tempDir, "model.gguf"), []);
        try
        {
            var services = new ServiceCollection();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IntoChatOS:Topology"] = "cloud",
                    [$"{IntoChat.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection("devices")}:LlamaCpp:ModelDirectory"] = tempDir,
                })
                .Build();

            DevicesHosting.ConfigureServices(services, config);

            Assert.Contains(services, s => s.ServiceType == typeof(LlamaCppRuntime));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}

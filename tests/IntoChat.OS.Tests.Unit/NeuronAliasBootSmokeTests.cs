using System.Reflection;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit;

public sealed class NeuronAliasBootSmokeTests
{
    [Fact]
    public void IMemoryScoped_RoutesToHostedMemoryNeuron()
    {
        var defaultType = typeof(IMemoryScoped).GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
        var defaultKey = typeof(IMemoryScoped).GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;

        Assert.Equal("ai.memory", defaultType);
        Assert.Equal(IMemory.DefaultKey, defaultKey);

        var hostedTypes = typeof(MemoryNeuron).Assembly
            .GetTypes()
            .Select(t => (Type: t, Attr: t.GetCustomAttribute<NeuronAttribute>(inherit: false)))
            .Where(x => x.Attr is not null)
            .ToDictionary(x => x.Attr!.Type, x => x.Type, StringComparer.Ordinal);

        Assert.True(hostedTypes.TryGetValue(defaultType!, out var hostClass), $"No neuron class is hosted for type '{defaultType}'.");
        Assert.True(typeof(IMemoryScoped).IsAssignableFrom(hostClass), $"{hostClass.Name} must implement {nameof(IMemoryScoped)}.");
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

        DevicesModule.ConfigureServices(services, config);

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
                    [$"{DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection("devices")}:LlamaCpp:ModelDirectory"] = tempDir,
                })
                .Build();

            DevicesModule.ConfigureServices(services, config);

            Assert.Contains(services, s => s.ServiceType == typeof(LlamaCppRuntime));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}

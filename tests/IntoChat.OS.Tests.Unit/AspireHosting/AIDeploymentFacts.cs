using Aspire.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

public sealed class AIDeploymentFacts
{
    private static AIDeployment Chain() => new AIDeployment()
        .Device(d => d.Ollama().FoundryLocal().Attach("lmstudio", new Uri("http://localhost:1234/v1"))
            .Roles(r => r.Chat(KnownModels.Qwen35).Think(KnownModels.Qwen25Coder14B).Hear(KnownModels.WhisperLargeV3Turbo))
            .Prefetch(KnownModels.Qwen35))
        .Cloud(c => c.Roles(r => r.Chat(KnownModels.DeepSeekV41Flash).Think(KnownModels.Gpt56Luna).Embed(KnownModels.TextEmbedding3Small)))
        .Web(w => w.SearXng().MicrosoftLearn().Brave(cloudOnly: true));

    private static DeploymentProfile Profile(string topology)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = [$"--IntoChatOS:Topology={topology}", "--IntoChatOS:Shell:Enabled=false"],
            DisableDashboard = true,
        });
        return DeploymentProfile.From(builder);
    }

    private static IConfiguration Config(params (string Key, string Value)[] pairs)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.Select(static p => new KeyValuePair<string, string?>(p.Key, p.Value)))
            .Build();

    [Fact]
    public void AIDeployment_ResolvesTopologiesPrefetchAttachedServersRoleGuardsAndCloudOnlyLocalMode()
    {
        foreach (var (topology, device, cloud, search) in new[]
        {
            ("local", true, false, SearchProvider.Searxng),
            ("local+cloud", true, true, SearchProvider.Searxng),
            ("cloud", false, true, SearchProvider.Brave),
        })
        {
            var plan = Chain().Resolve(Profile(topology), Config());
            Assert.Equal(device, plan.Ai.Roles.Device.ContainsKey(ModelRole.Chat));
            Assert.Equal(cloud, plan.Ai.Roles.Cloud.ContainsKey(ModelRole.Chat));
            Assert.Equal(device, plan.Devices is not null);
            Assert.Equal(cloud, plan.Ai.Hosting.Llms.Contains(KnownModels.Gpt56Luna.Id.Value));
            Assert.Equal(search, plan.Web!.Provider);
        }

        var localPlan = Chain().Resolve(Profile("local"), Config());
        Assert.Empty(localPlan.Ai.Hosting.Llms);
        Assert.Equal(["qwen3.5:4b", "whisper-large-v3-turbo"], localPlan.Devices!.Prefetch);
        Assert.Equal("http://localhost:1234/v1", localPlan.Devices.Attach["lmstudio"].Url);

        var launcherPlan = Chain().Resolve(Profile("local"), Config((IntoChatOSHostingOptions.LocalModelKey, "qwen3:14b")));
        Assert.Equal("qwen3:14b", launcherPlan.Ai.Roles.Device[ModelRole.Chat]);
        Assert.Contains("qwen3:14b", launcherPlan.Devices!.Prefetch);

        Assert.Contains("Hear", Assert.Throws<ArgumentException>(() => new RoleBindings().Hear(KnownModels.Qwen35)).Message);
        Assert.Throws<ArgumentException>(() => new AIDeployment().Device(d => d.Roles(r => r.Chat(KnownModels.Gpt56Luna))).Resolve(Profile("local"), Config()));
        Assert.Throws<ArgumentException>(() => new AIDeployment().Cloud(c => c.Roles(r => r.Chat(KnownModels.Qwen35))).Resolve(Profile("cloud"), Config()));
        Assert.False(new AIDeployment().Web(w => w.SearXng()).Resolve(Profile("local"), Config()).Mcp!.Servers["microsoft-learn"].Enabled);

        var services = new ServiceCollection();
        services.AddSingleton(Config((IntoChatOSNames.TopologyKey, IntoChatOSNames.TopologyLocal), (IntoChatOSNames.LocalModelKey, "gemma4:e2b")));
        services.AddOptions<AIOptions>();
        AIClients.Add(services);
        using (var provider = services.BuildServiceProvider())
        {
            var configured = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AIOptions>>().Value;
            Assert.Equal((IntoChatOSNames.LocalOllamaEndpoint, "gemma4:e2b"), (configured.Ollama.Endpoint, configured.Roles.Device[ModelRole.Chat]));
        }

        // Cloud-only under local topology
        var cloudOnlyPlan = new AIDeployment()
            .Cloud(c => c.Roles(r => r.Chat(KnownModels.DeepSeekV41Flash).Think(KnownModels.Gpt56Luna).Embed(KnownModels.TextEmbedding3Small).Speak(KnownModels.Gpt4oMiniTts).Talk(KnownModels.GptRealtime)))
            .Web(w => w.Brave())
            .Resolve(Profile("local"), Config());
        Assert.Null(cloudOnlyPlan.Devices);
        Assert.Empty(cloudOnlyPlan.Ai.Roles.Device);
        Assert.Equal(SearchProvider.Brave, cloudOnlyPlan.Web!.Provider);
        var roleMap = RoleMaps.For(cloudOnlyPlan.Ai);
        Assert.Empty(roleMap.Device);
        Assert.Equal([KnownModels.DeepSeekV41Flash.Id], RoleMaps.Deployment(roleMap, IntoChatOSNames.TopologyLocal, ModelRole.Chat).ToArray());
        Assert.Equal(KnownModels.DeepSeekV41Flash.Id, RoleMaps.Explicit(cloudOnlyPlan.Ai, IntoChatOSNames.TopologyLocal, ModelRole.Chat));

        var hybridWeb = new AIDeployment().Cloud(c => c.Roles(r => r.Chat(KnownModels.DeepSeekV41Flash))).Web(w => w.SearXng().MicrosoftLearn().Brave(cloudOnly: true)).Resolve(Profile("local"), Config());
        Assert.Equal(SearchProvider.Brave, hybridWeb.Web!.Provider);
        Assert.True(hybridWeb.Mcp!.Servers["microsoft-learn"].Enabled);

        var appBuilder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false", "--IntoChatOS:Ollama:AutoContainer=false"],
            DisableDashboard = true,
        });
        var os = appBuilder.AddIntoChatOS("Modules").WithAI(ai => ai.Cloud(c => c.Roles(r => r.Chat(KnownModels.DeepSeekV41Flash).Embed(KnownModels.TextEmbedding3Small))).Web(w => w.Brave())).Resource.Composition;
        Assert.DoesNotContain("devices", os.Modules);
        Assert.Equal("false", os.Settings["IntoChatOS:Modules:devices:Options:Ollama:Enabled"]);
        Assert.DoesNotContain(os.ApplicationBuilder.Resources, static r => r.Name.Contains("ollama", StringComparison.OrdinalIgnoreCase));
    }
}

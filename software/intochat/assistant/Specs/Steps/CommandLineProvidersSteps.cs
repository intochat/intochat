using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Internal.Providers;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class CommandLineProvidersSteps(AssistantWorld world) : IDisposable
{
    private FakeAntigravityProgram? _program;
    private ProviderRouterSnapshotDto? _router;
    private ModelCard[] _cards = [];
    private AiAskResult? _answer;

    [Given("the Antigravity program is signed in on this machine")]
    public void GivenTheAntigravityProgramIsSignedIn()
    {
        _program = new FakeAntigravityProgram();
        world.AntigravitySearchPath = _program.SearchPath;
        world.UseRealClients = true;
    }

    [Given("the assistant runs with its real model clients")]
    public void GivenRealModelClients() => world.UseRealClients = true;

    [Given("command-line providers are switched off")]
    public void GivenCommandLineProvidersAreSwitchedOff() => world.CommandLineProviders = false;

    [Given("Ollama has the model {string}")]
    public void GivenOllamaHasTheModel(string name) => world.OllamaModels = [OllamaModel(name, capabilities: null)];

    [Given("Ollama has the model {string} with the capabilities {string}")]
    public void GivenOllamaHasTheModelWithCapabilities(string name, string capabilities)
        => world.OllamaModels = [OllamaModel(name, Split(capabilities))];

    [Given("the custom OpenAI server from the configuration lists the models {string}")]
    public void GivenTheConfiguredOpenAiServerLists(string ids) => world.CustomOpenAiModels = Split(ids);

    [Given("the custom OpenAI server from Settings lists the models {string}")]
    public void GivenTheSavedOpenAiServerLists(string ids)
    {
        world.CustomOpenAiModels = Split(ids);
        world.CustomOpenAiIsSavedInSettings = true;
    }

    [Given("no IntoChat cluster is connected")]
    public void GivenNoClusterIsConnected() => world.ClusterModels = [];

    [Given("the IntoChat cluster lists the models {string}")]
    public void GivenTheClusterLists(string ids) => world.ClusterModels = Split(ids);

    [Given("the IntoChat cluster lists the models {string} with the capabilities {string}")]
    public void GivenTheClusterListsWithCapabilities(string ids, string capabilities)
    {
        world.ClusterModels = Split(ids);
        world.ClusterModelCapabilities = Split(capabilities);
    }

    [Given("every cloud provider is connected")]
    public async Task GivenEveryCloudProviderIsConnected()
    {
        await world.BootAsync();
        foreach (var provider in (string[])["openrouter", "openai", "anthropic", "google"])
        {
            await world.Models.SetProviderConfiguredAsync(provider, true);
        }
    }

    [When("only the {string} provider is connected")]
    public async Task WhenOnlyTheProviderIsConnected(string provider)
    {
        await world.BootAsync();
        await world.Models.SetProviderConfiguredAsync(provider, true);
        _router = await world.Models.ReadRouterAsync();
    }

    [Given("the owner has chosen the model {string}")]
    [Given("the owner has saved the model {string}")]
    [When("the owner has saved the model {string}")]
    public async Task TheOwnerHasSavedTheModel(string modelId)
    {
        await world.BootAsync();
        _router = await world.Models.SelectRouterModelAsync(modelId);
    }

    [When("the owner switches Ollama on")]
    public async Task WhenTheOwnerSwitchesOllamaOn()
    {
        await world.BootAsync();
        await world.Models.SetProviderConfiguredAsync("ollama", true);
        _router = await world.Models.ReadRouterAsync();
    }

    [When("the owner binds the {string} role to {string}")]
    public async Task WhenTheOwnerBindsTheRole(string role, string modelId)
        => _router = await world.Models.BindRoleAsync(Enum.Parse<ModelRole>(role), new ModelId(modelId));

    [When("the model picker is read")]
    public async Task WhenTheModelPickerIsRead()
    {
        await world.BootAsync();
        _router = await world.Models.ReadRouterAsync();
    }

    [When("the model cards are read")]
    public async Task WhenTheModelCardsAreRead()
    {
        await world.BootAsync();
        _cards = (await world.Models.ReadAsync()).Models;
        Assert.NotEmpty(_cards);
    }

    [When("the owner asks {string}")]
    public async Task WhenTheOwnerAsks(string prompt)
    {
        var request = new AgentTurnRequested(
            ConversationId: "cli-1",
            UserEntryId: "u-1",
            AgentHandle: "ino",
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null);
        _answer = await world.AskGrain("cli-1").StartTurnAsync(request, []);
        Assert.True(_answer.Succeeded, _answer.Error);
    }

    [When("an app asks the assistant directly for the {string} role")]
    public async Task WhenAnAppAsksForTheRole(string role)
        => _answer = await world.AskGrain("note-1").AskAsync("Extract a title.", "Say pong", Enum.Parse<ModelRole>(role));

    [When("an app asks the assistant directly for the model {string}")]
    public async Task WhenAnAppAsksForTheModel(string modelId)
        => _answer = await world.AskGrain("note-1").AskAsync("Extract a title.", "Say pong", explicitModel: new ModelId(modelId));

    [When("the owner stops reading after the first words")]
    public async Task WhenTheOwnerStopsReading()
    {
        var (client, _) = await ResolveAsync(ModelRole.Medium, _router!.SelectedModelId);
        await foreach (var update in client.GetStreamingResponseAsync("Say pong", cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.Equal("pong", update.Text);
            break;
        }
    }

    [Then("the picker lists models of {string}")]
    public void ThenThePickerListsModelsOf(string providers)
    {
        foreach (var provider in Split(providers))
        {
            Assert.NotEmpty(Provider(provider).Models);
        }
    }

    [Then("every listed model resolves to the client of the provider that lists it")]
    public async Task ThenEveryListedModelResolvesToItsProvider()
    {
        // Four entries of the "intochat" row are routes to a model of another row. The next step checks them.
        var misrouted = new List<string>();
        foreach (var provider in _router!.Providers)
        {
            foreach (var model in provider.Models.Where(m => provider.ProviderId != "intochat" || !Routes.ContainsKey(m.ModelId)))
            {
                var (client, _) = await ResolveAsync(ModelRole.Medium, model.ModelId);
                if (ProviderOf(client) is var actual && actual != provider.ProviderId)
                {
                    misrouted.Add($"{provider.ProviderId}: {model.ModelId} -> {actual}");
                }
            }
        }

        Assert.Empty(misrouted);
    }

    [Then("every IntoChat route resolves to the model that it names")]
    public async Task ThenEveryRouteResolvesToTheModelItNames()
    {
        foreach (var (route, role) in Routes)
        {
            Assert.Contains(Provider("intochat").Models, m => m.ModelId == route);
            var named = Binding(role.ToString());
            Assert.True(named.IsReady);
            var owner = Assert.Single(
                _router!.Providers,
                p => p.Models.Any(m => m.ModelId == named.ResolvedModelId));

            var (client, modelId) = await ResolveAsync(ModelRole.Medium, route);

            Assert.Equal(named.ResolvedModelId, modelId);
            Assert.Equal(owner.ProviderId, ProviderOf(client));
        }
    }

    [Then("the picker does not list {string}")]
    public void ThenThePickerDoesNotList(string modelId)
        => Assert.DoesNotContain(_router!.Providers.SelectMany(static p => p.Models), m => m.ModelId == modelId);

    [Then("the picker marks {string} as the chosen model")]
    public void ThenThePickerMarks(string modelId) => Assert.Equal(modelId, _router!.SelectedModelId);

    [Then("a turn resolves to the client of {string} as {string}")]
    public async Task ThenATurnResolvesTo(string provider, string modelId)
    {
        var (client, resolvedId) = await ResolveAsync(ModelRole.Medium, _router!.SelectedModelId);
        Assert.Equal(provider, ProviderOf(client));
        Assert.Equal(modelId, resolvedId);
    }

    [Then("a turn is refused because {string}")]
    public async Task ThenATurnIsRefused(string reason)
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(ModelRole.Medium, _router!.SelectedModelId));
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
    }

    [Then("a {string} turn is refused because {string}")]
    public async Task ThenARoleTurnIsRefused(string role, string reason)
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(Enum.Parse<ModelRole>(role), modelId: null));
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
    }

    [Then("the {string} role reads as not ready")]
    public void ThenTheRoleReadsAsNotReady(string role)
        => Assert.False(Binding(role).IsReady, $"{role} resolved to '{Binding(role).ResolvedModelId}'.");

    [Then("the {string} role resolves to the client of {string}")]
    public async Task ThenTheRoleResolvesTo(string role, string provider)
    {
        Assert.True(Binding(role).IsReady);
        var (client, _) = await ResolveAsync(Enum.Parse<ModelRole>(role), modelId: null);
        Assert.Equal(provider, ProviderOf(client));
    }

    [Then("the {string} role resolves to the model {string}")]
    public async Task ThenTheRoleResolvesToTheModel(string role, string modelId)
    {
        var (_, resolvedId) = await ResolveAsync(Enum.Parse<ModelRole>(role), modelId: null);
        Assert.Equal(modelId, resolvedId);
    }

    [Then("the cards of {string} are shown")]
    public void ThenTheCardsAreShown(string provider)
        => Assert.Contains(_cards, c => c.Provider.ToString() == provider);

    [Then("no card of {string} is shown")]
    public void ThenNoCardIsShown(string providers)
        => Assert.DoesNotContain(_cards, c => Split(providers).Contains(c.Provider.ToString()));

    [Then("no command-line card has the Tools ability")]
    public void ThenNoCommandLineCardHasTools()
        => Assert.DoesNotContain(KnownModels.All, static c => IsCommandLine(c) && c.Can.HasFlag(ModelAbilities.Tools));

    [Then("no command-line card is shown")]
    public async Task ThenNoCommandLineCardIsShown()
        => Assert.DoesNotContain((await world.Models.ReadAsync()).Models, IsCommandLine);

    [Then("every {string} model has the subtitle {string}")]
    public void ThenEveryModelHasTheSubtitle(string provider, string subtitle)
        => Assert.All(Provider(provider).Models, m => Assert.Equal(subtitle, m.Subtitle));

    [Then("the picker lists no {string} provider")]
    public void ThenThePickerListsNoProvider(string provider)
        => Assert.DoesNotContain(
            _router!.Providers,
            p => p.ProviderId == provider || p.Models.Any(m => m.ModelId.StartsWith(provider + "/", StringComparison.OrdinalIgnoreCase)));

    [Then("the {string} provider lists no models")]
    public void ThenTheProviderListsNoModels(string provider) => Assert.Empty(Provider(provider).Models);

    [Then("the model got tools")]
    public void ThenTheModelGotTools()
        => Assert.Contains(world.ClientFactory.LastOptions?.Tools ?? [], static t => t.Name == "settings_update");

    [Then("the model got no tools")]
    public void ThenTheModelGotNoTools()
    {
        Assert.NotNull(world.ClientFactory.LastOptions);
        Assert.Empty(world.ClientFactory.LastOptions.Tools ?? []);
    }

    [Then("the custom OpenAI server was asked for the model {string}")]
    public void ThenTheCustomServerWasAskedForTheModel(string model)
    {
        var request = Assert.Single(world.ModelRequests);
        Assert.Equal(AssistantWorld.CustomOpenAiHost, request.Host);
        Assert.Equal(model, request.Model);
    }

    [Then("^the cluster was asked for the model \"(.*)\" with (tools|no tools)$")]
    public void ThenTheClusterWasAskedForTheModel(string model, string tools)
        => Assert.Equal(
            new ModelRequest(AssistantWorld.ClusterHost, model, HasTools: tools == "tools"),
            Assert.Single(world.ModelRequests));

    [Then("the answer is {string}")]
    public void ThenTheAnswerIs(string text) => Assert.Equal(text, _answer!.Text);

    [Then("the Antigravity program was asked for the model {string}")]
    public void ThenTheProgramWasAskedForTheModel(string model)
        => Assert.Contains(_program!.Starts, s => s.Arguments.Contains($"--model {model} ", StringComparison.Ordinal));

    [Then("every start of the Antigravity program was in an empty folder")]
    public void ThenEveryStartWasInAnEmptyFolder()
    {
        Assert.Contains(_program!.Starts, static s => s.Arguments.StartsWith("--print", StringComparison.Ordinal));
        Assert.All(_program.Starts, static s => Assert.Equal(0, s.Entries));
    }

    [Then("those folders are gone")]
    public void ThenThoseFoldersAreGone()
        => Assert.All(_program!.Starts, static s => Assert.False(Directory.Exists(s.Folder), s.Folder));

    [Then("the Antigravity program is no longer running")]
    public void ThenTheProgramIsNoLongerRunning()
    {
        var turn = Assert.Single(_program!.Starts, static s => s.Arguments.StartsWith("--print", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => System.Diagnostics.Process.GetProcessById(turn.ProcessId));
    }

    [Then("the Antigravity program was never started")]
    public void ThenTheProgramWasNeverStarted() => Assert.Empty(_program!.Starts);

    public void Dispose() => _program?.Dispose();

    private static readonly Dictionary<string, ModelRole> Routes = new()
    {
        ["intochat/auto"] = ModelRole.Medium,
        ["intochat/spark"] = ModelRole.Light,
        ["intochat/deep"] = ModelRole.Hard,
        ["intochat/vision"] = ModelRole.Vision,
    };

    private ModelProviderStatusDto Provider(string id) => Assert.Single(_router!.Providers, p => p.ProviderId == id);

    private ModelRoleBindingDto Binding(string role) => Assert.Single(_router!.RoleBindings!, b => b.Role == Enum.Parse<ModelRole>(role));

    private Task<(IChatClient Client, string ModelId)> ResolveAsync(ModelRole role, string? modelId)
        => world.Clients.CreateAsync(new BrainId("owner"), role, modelId is null ? null : new ModelId(modelId), _router, TestContext.Current.CancellationToken);

    private string ProviderOf(IChatClient client)
    {
        if (client.GetService<AntigravityCliChatClient>() is not null)
        {
            return "antigravity";
        }

        var metadata = client.GetService<ChatClientMetadata>();
        return metadata?.ProviderUri?.Host switch
        {
            "openrouter.ai" => "openrouter",
            AssistantWorld.CustomOpenAiHost => "openai",
            "api.openai.com" => world.CustomOpenAiModels.Length == 0 ? "openai" : "the public OpenAI server",
            AssistantWorld.ClusterHost => "intochat",
            "api.anthropic.com" => "anthropic",
            "generativelanguage.googleapis.com" => "google",
            "localhost" or "127.0.0.1" => "ollama",
            var other => $"unknown client ({metadata?.ProviderName}, {other})",
        };
    }

    private static bool IsCommandLine(ModelCard card) => ProviderTable.Get(card.Provider)?.Section == ModelSection.Agent;

    private static ModelDescriptorDto OllamaModel(string name, string[]? capabilities)
        => new($"ollama/{name}", name, "Local", IsLocal: true) { Capabilities = capabilities };

    private static string[] Split(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

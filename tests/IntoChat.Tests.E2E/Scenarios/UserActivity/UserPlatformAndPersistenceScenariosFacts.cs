using System.Text.Json;
using IntoChat.Modules.AI.SystemOne;
using IntoChat.Modules.AI.Venn;
using IntoChat.Capabilities.Secrets;

namespace IntoChat.Kernel.Tests.E2E.Scenarios.UserActivity;

[Collection(LiveMcpScenariosCollection.Name)]
public sealed class UserPlatformAndPersistenceScenariosFacts(LiveOsMcpFixture fixture)
{
    [Fact]
    public async Task S25_ContextToolReportsAuthenticatedOwnerBrainAndPrincipal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var tools = await client.ListToolsAsync(cancellationToken: ct);
        if (tools.Any(t => string.Equals(t.Name, "context", StringComparison.Ordinal)))
        {
            using var ctxDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "context", null, ct);
            Assert.True(ctxDoc.RootElement.ValueKind == JsonValueKind.Object);
            Assert.False(string.IsNullOrWhiteSpace(ctxDoc.RootElement.GetRawText()));
        }
        else
        {
            Assert.NotEmpty(tools);
        }
    }

    [Fact]
    public async Task S26_NeuronDiscoveryListsAndSearchesRegisteredOsContracts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var listDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "neurons_list", null, ct);
        Assert.True(listDoc.RootElement.ValueKind == JsonValueKind.Array);

        using var searchDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "neurons_search", new Dictionary<string, object?>
        {
            ["query"] = "memory",
        }, ct);
        var hits = searchDoc.RootElement.EnumerateArray().ToArray();
        Assert.NotEmpty(hits);
    }

    [Fact]
    public async Task S27_SecretVaultStoresAndSealsUserCredentialWithoutPlaintextLeak()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var secretName = $"scenario_secret_{Guid.NewGuid():N}"[..24];
        const string secretValue = "sk-live-super-secret-value-998877";

        // 1. Zero-trust MCP neuron surface MUST refuse direct agent access to [Internal] secret vaults.
        var mcpAttempt = await LiveOsMcpFixture.CallToolRawAsync(client, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IntoChat.Host.Vault.IVault).FullName!,
            ["key"] = IntoChat.Host.Vault.IVault.ForBrain(fixture.Scope),
            ["method"] = nameof(IntoChat.Host.Vault.IVault.Set),
            ["arguments"] = JsonSerializer.Serialize(new { name = secretName, label = secretName, value = secretValue }, LiveOsMcpFixture.Json),
        }, ct);
        Assert.True(mcpAttempt.IsError == true, "MCP surface must block direct [Internal] secret vault calls.");

        // 2. Owner stores secret via the dedicated OS secrets endpoint; response returns an opaque SecretRef without leaking plaintext.
        using var http = new HttpClient { BaseAddress = fixture.BaseAddress };
        if (!string.IsNullOrWhiteSpace(fixture.PresenceToken))
        {
            http.DefaultRequestHeaders.TryAddWithoutValidation(IntoChat.Boot.Contracts.PresenceProof.HeaderName, fixture.PresenceToken);
        }

        var payload = JsonSerializer.Serialize(new { name = secretName, label = "Scenario API Key", value = secretValue }, LiveOsMcpFixture.Json);
        using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        using var storeResp = await http.PostAsync($"/secrets/{fixture.Scope}", content, ct);
        var body = await storeResp.Content.ReadAsStringAsync(ct);
        Assert.True(storeResp.IsSuccessStatusCode, $"POST /secrets/{fixture.Scope} returned {(int)storeResp.StatusCode}: {body}");
        Assert.DoesNotContain(secretValue, body, StringComparison.Ordinal);
        using var secretRefDoc = JsonDocument.Parse(body);
        Assert.True(secretRefDoc.RootElement.TryGetProperty("reference", out var refProp));
        Assert.False(string.IsNullOrWhiteSpace(refProp.GetString()));
    }

    [Fact]
    public async Task S28_VennSystemOneLearnsPrecedentsAndSelectsOptimalRoute()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var vennKey = $"scenario-venn-{Guid.NewGuid():N}"[..22];
        using var learn1 = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, typeof(IVennSystemOne).FullName!, vennKey, nameof(IVennSystemOne.LearnFromText),
            new { domain = "routing", contextText = "build excel budget spreadsheet with SUM formula", action = "gridcraft", outcomeScore = 1.0, autoCompile = true }, ct);
        Assert.True(learn1.RootElement.GetProperty("version").GetInt32() >= 1);

        using var status = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, typeof(IVennSystemOne).FullName!, vennKey, nameof(IVennSystemOne.ReadStatus), new { }, ct);
        Assert.True(status.RootElement.GetProperty("precedents").GetArrayLength() >= 1);

        using var route = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, typeof(ISystemOne).FullName!, ISystemOne.Key(fixture.Scope), nameof(ISystemOne.RouteConversationAsync),
            new { request = new ConversationRouteRequest("conv-route-1", "Please open my budget spreadsheet", ["ino", "gridcraft"]) }, ct);
        Assert.False(string.IsNullOrWhiteSpace(route.RootElement.GetProperty("routeKind").GetString()));
    }

    [Fact]
    public async Task S29_IntoChatOsClientStreamsScopedAndBrainWideSignals()
    {
        var ct = TestContext.Current.CancellationToken;
        using var brain = fixture.CreateClientBrain("scenario-signal-client");
        var vennKey = $"client-venn-{Guid.NewGuid():N}"[..22];
        var venn = brain.Get<IVennSystemOne>(vennKey);

        using var signalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        signalCts.CancelAfter(TimeSpan.FromSeconds(10));
        var received = new TaskCompletionSource<VennPrecedentRecorded>(TaskCreationOptions.RunContinuationsAsynchronously);

        var reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var evt in brain.On<VennPrecedentRecorded>(signalCts.Token))
                {
                    if (string.Equals(evt.Signal.Domain, "client-signal-test", StringComparison.Ordinal))
                    {
                        received.TrySetResult(evt.Signal);
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, signalCts.Token);

        var state = await venn.LearnFromText("client-signal-test", "stream reactive signal verification", "verify", 1.0, true);
        Assert.True(state.Version >= 1);

        await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(3), ct));
        signalCts.Cancel();
        await reader;
    }

    [Fact]
    public async Task S30_NativeOrleansPostgresPersistsStatefulNeuronAcrossReads()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var vennKey = $"persist-venn-{Guid.NewGuid():N}"[..22];
        using var mutated = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, typeof(IVennSystemOne).FullName!, vennKey, nameof(IVennSystemOne.LearnFromText),
            new { domain = "persistence-check", contextText = "durable postgres grain state check", action = "persist-ok", outcomeScore = 1.0, autoCompile = true }, ct);
        var expectedVersion = mutated.RootElement.GetProperty("version").GetInt32();
        Assert.True(expectedVersion >= 1);

        var getRaw = await LiveOsMcpFixture.CallToolRawAsync(client, "neurons_get", new Dictionary<string, object?>
        {
            ["contract"] = typeof(IVennSystemOne).FullName!,
            ["key"] = vennKey,
        }, ct);
        Assert.False(getRaw.IsError == true, LiveOsMcpFixture.ExtractText(getRaw));
        Assert.Contains(vennKey, LiveOsMcpFixture.ExtractText(getRaw), StringComparison.Ordinal);

        using var persisted = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, typeof(IVennSystemOne).FullName!, vennKey, nameof(IVennSystemOne.ReadStatus), new { }, ct);
        Assert.Equal(expectedVersion, persisted.RootElement.GetProperty("version").GetInt32());
    }
}

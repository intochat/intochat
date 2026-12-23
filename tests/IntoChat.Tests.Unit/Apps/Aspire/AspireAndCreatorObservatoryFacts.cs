using System.Text.Json;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Aspire;
using IntoChat.Aspire.Screens;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Apps.Aspire;

/// <summary>
/// Sovereign OS Telemetry Observatory verification (#1055) for <see cref="AspireApp"/>:
/// surfaces <see cref="JarvisReadinessScorecard"/>, <c>os-a</c>/<c>os-b</c> replicas + Owner-gated <c>roll-kernel</c>,
/// <c>pin-vault</c> lock/RAM presence, and <c>operator_pool</c> active/parked &amp; RAM/CPU gauges.
/// </summary>
public sealed class AspireAndCreatorObservatoryFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AspireApp_RendersObservatoryTelemetry_And_EnforcesOwnerStandingOnRollKernel()
    {
        IPinVaultStatusReader pinReader = new FakePinVaultStatusReader();

        var resonance = new BrainResonanceCoordinator();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AspireAppState.ConfiguredUrlKey] = "http://localhost:18888",
                ["IntoChatOS:Kernel:ReplicaId"] = "os-a",
                ["IntoChatOS:Kernel:ReplicaStatus"] = "os-a:Healthy,os-b:Standby",
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton(pinReader)
            .AddSingleton(resonance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestHost.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<FakeAspireNeuron>();
        os.Register<AspireApp>();

        // Member caller cannot trigger roll-kernel; Owner standing triggers IAspire.Execute("os-b", "roll-kernel").
        var memberCaller = TestCallers.Stand(
            os.Edge.Person("member", "acct-member", OwnerBrain),
            Standing.Member);
        using (os.Edge.Enter(memberCaller))
        {
            var memberScreen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.aspire", "member-test"));
            await memberScreen.Dispatch(new Command(
                ".",
                "aspire.roll-kernel",
                JsonSerializer.SerializeToElement(new AspireRollKernel("os-b"), JsonSerializerOptions.Web)));
            await os.Idle();
            var memberWire = (await memberScreen.Read())!.View.GetRawText();
            Assert.Contains("Denied: roll-kernel requires Owner standing", memberWire, StringComparison.Ordinal);
        }

        Assert.Empty(FakeAspireNeuron.ExecutedCommands);

        using var ownerCaller = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "acct-owner", OwnerBrain), Standing.Owner));
        await using var ownerSession = await AppSession.OpenAsync<AspireApp>(os, brain: OwnerBrain, ct: Ct);
        await ownerSession.Send(new AspireRefreshObservatory(), Ct);
        await os.Idle();

        var wire = (await ownerSession.Refresh(Ct)).View.GetRawText();

        Assert.Contains("GI \\u00B7 S1", wire, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("os-a: Healthy", wire, StringComparison.Ordinal);
        Assert.Contains("os-b: Standby", wire, StringComparison.Ordinal);
        Assert.Contains("pin-vault: Unlocked (1/1)", wire, StringComparison.Ordinal);
        Assert.Contains("aspire:roll-kernel", wire, StringComparison.Ordinal);

        await ownerSession.Send(new AspireRollKernel("os-b"), Ct);
        await os.Idle();

        Assert.Contains(("os-b", "roll-kernel"), FakeAspireNeuron.ExecutedCommands);
        var afterRollWire = (await ownerSession.Refresh(Ct)).View.GetRawText();
        Assert.Contains("Rolled os-b", afterRollWire, StringComparison.Ordinal);

        // Verify honest "Unavailable" fallback when ReplicaStatus is unset and IAspire reports disconnected/empty.
        await using var unconfiguredOs = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        unconfiguredOs.Register<AspireApp>();
        unconfiguredOs.Register<DisconnectedAspireNeuron>();
        using var unconfiguredOwner = unconfiguredOs.Edge.Enter(unconfiguredOs.Edge.Person("owner", "acct-owner", OwnerBrain));
        await using var unconfiguredSession = await AppSession.OpenAsync<AspireApp>(unconfiguredOs, brain: OwnerBrain, ct: Ct);
        await unconfiguredSession.Send(new AspireRefreshObservatory(), Ct);
        await unconfiguredOs.Idle();
        var unconfiguredWire = (await unconfiguredSession.Refresh(Ct)).View.GetRawText();
        Assert.Contains("os-a: Unavailable", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("os-b: Unavailable", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("pin-vault: Unavailable", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("operator_pool: Disconnected", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("Brain / GI Observatory", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("Venn Heads", unconfiguredWire, StringComparison.Ordinal);
        Assert.Contains("Auto-Recompile", unconfiguredWire, StringComparison.Ordinal);
    }

    private sealed class FakePinVaultStatusReader : IPinVaultStatusReader
    {
        public void InvalidateCache() { }

        public ValueTask<PinVaultStatusSnapshot> ReadAsync(CancellationToken ct = default, bool forceRefresh = false)
            => ValueTask.FromResult(new PinVaultStatusSnapshot(
                Version: 2,
                Entries: [new PinVaultEntryMeta("sovereign-master", ReceiverPresent: true, UnlockedInRam: true)],
                VaultExists: true,
                EntryCount: 1));
    }

    [Neuron("aspire")]
    private sealed class FakeAspireNeuron : Neuron, IAspire
    {
        public static List<(string Resource, string Command)> ExecutedCommands { get; } = [];

        public FakeAspireNeuron()
        {
            ExecutedCommands.Clear();
        }

        public Task<AspireResources> Resources() => Task.FromResult(new AspireResources(
            Connected: true,
            Items:
            [
                new AspireResource("os-a", "Container", null, [new AspireInstanceView("os-a-0", "Running", "Healthy", [], DateTimeOffset.UtcNow, null, [])]),
                new AspireResource("os-b", "Container", null, [new AspireInstanceView("os-b-0", "Running", "Standby", [], DateTimeOffset.UtcNow, null, [])]),
            ]));

        public Task<string[]> ConsoleLog(string resource, int tail = 50) => Task.FromResult<string[]>([]);

        public Task<AspireCommandResult> Execute(string resource, string command)
        {
            ExecutedCommands.Add((resource, command));
            return Task.FromResult(new AspireCommandResult(resource, command, Accepted: true, Message: "Blue/green roll completed."));
        }

        public Task RecordLogAsync(AspireLogEntry entry) => Task.CompletedTask;
        public Task RecordTraceAsync(AspireTraceSpan span) => Task.CompletedTask;
    }

    [Neuron("aspire")]
    private sealed class DisconnectedAspireNeuron : Neuron, IAspire
    {
        public Task<AspireResources> Resources() => Task.FromResult(new AspireResources(Connected: false, Items: []));
        public Task<string[]> ConsoleLog(string resource, int tail = 50) => Task.FromResult<string[]>([]);
        public Task<AspireCommandResult> Execute(string resource, string command)
            => Task.FromResult(new AspireCommandResult(resource, command, Accepted: false, Reason: "unavailable"));
        public Task RecordLogAsync(AspireLogEntry entry) => Task.CompletedTask;
        public Task RecordTraceAsync(AspireTraceSpan span) => Task.CompletedTask;
    }
}

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Secrets;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Custody.Ephemeral;
using IntoChat.Tests.Unit.Invocation;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Runtime.Relay;
using IntoChat.Identity;
using IntoChat.Identity.Keys;
using IntoChat.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Kernel;

[Shareable]
[NeuronAlias("facts.kernel.relay.note"), DefaultNeuronType("facts.kernel.relay.note")]
public interface IKernelRelayEcho
{
    [Shared, global::Orleans.Concurrency.ReadOnly] Task<string> Echo(string text);
}

public sealed class KernelRelayEchoState;

internal static class KernelRelayEchoBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<IKernelRelayEcho>("facts.kernel.relay.note", null, static (_, _) => new KernelRelayEchoNeuron());
    }
}

[Neuron("facts.kernel.relay.note")]
public sealed class KernelRelayEchoNeuron : Neuron<KernelRelayEchoState>, IKernelRelayEcho
{
    [global::Orleans.Concurrency.ReadOnly]
    public Task<string> Echo(string text) => Task.FromResult($"echo:{text}");
}

public sealed class BrainRelayTransportKernelFacts
{
    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    [Fact]
    public async Task KernelDiResolvesTransportAndReceiverAndDegradesCleanlyWhenRelayUnconfigured()
    {
        await using var os = RingZeroTestHarness.Create();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICallerAmbient>(os.Callers);
        services.AddSingleton(os.Edge);
        services.AddSingleton<IntoChat.Host.Custody.IMasterKeyCustody, EphemeralRamMasterKeyCustody>();
        services.AddSingleton<IBrainKeySigner, BrainKeySigner>();
        services.AddKernelBrainRelayTransport();

        using var provider = services.BuildServiceProvider();

        var transport = provider.GetRequiredService<IBrainTransport>();
        var sealedTransport = Assert.IsType<SealedRelayBrainTransport>(transport);
        var receiver = provider.GetRequiredService<BrainEnvelopeReceiver>();
        var directory = provider.GetRequiredService<IBrainKeyDirectory>();
        var relayProvider = provider.GetRequiredService<BrainRelayClientProvider>();

        Assert.NotNull(sealedTransport);
        Assert.NotNull(receiver);
        Assert.NotNull(directory);
        Assert.False(relayProvider.IsConfigured);
        Assert.Null(relayProvider.TryGetClient());
        Assert.False(transport.IsRemote(new BrainId("bob")));
        Assert.False(transport.IsRemote(new BrainId("system")));
    }

    [Fact]
    public async Task IdentityBackedNonExportableSignerSealsAndOpensEnvelopesEndToEndWithoutExportingPrivateKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");

        RingZeroTestHarness? osRef = null;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(_ => osRef!.Edge);
        services.AddSingleton<ICallerAmbient>(new DelegatingCallerAmbient(() => osRef!.Callers));
        services.AddSingleton(_ => osRef!.Proxies);
        services.AddSingleton<ISecretSealer, InMemoryBrainSecretSealer>();
        services.AddSingleton<IntoChat.Host.Custody.IMasterKeyCustody, EphemeralRamMasterKeyCustody>();
        services.AddSingleton<IBrainKeySigner, BrainKeySigner>();
        services.AddKernelBrainRelayTransport();
        services.Configure<BrainRelayOptions>(options =>
        {
            options.RelayBaseUri = new Uri("https://relay.example");
        });

        await using var provider = services.BuildServiceProvider();
        await using var os = osRef = RingZeroTestHarness.Create(services: provider);
        os.Register(typeof(IdentityModule).Assembly);

        var signer = provider.GetRequiredService<IBrainKeySigner>();
        var directory = provider.GetRequiredService<IBrainKeyDirectory>();

        // 1. Obtain public keys through Identity-owned non-exportable signer (generates & seals keys inside BrainKeysNeuron).
        var alicePublicKeys = await signer.GetPublicKeysAsync(aliceBrain, ct);
        var bobPublicKeys = await signer.GetPublicKeysAsync(bobBrain, ct);
        Assert.NotEmpty(alicePublicKeys.SigningKey);
        Assert.NotEmpty(bobPublicKeys.SigningKey);
        Assert.False(alicePublicKeys.Matches(bobPublicKeys));

        // 2. Pin each brain's public keys & account binding in the Kernel directory.
        var kernelDirectory = provider.GetRequiredService<BrainRelayKeyDirectory>();
        await directory.PinAsync(aliceBrain, alicePublicKeys, ct);
        await directory.PinAsync(bobBrain, bobPublicKeys, ct);
        kernelDirectory.PinAccount(bobBrain, "bob");

        // Fail-closed verifyCallerAccount rejects spoofed accounts and accepts the bound account.
        Assert.True(await kernelDirectory.VerifyCallerAccountAsync(bobBrain, "bob", ct));
        Assert.False(await kernelDirectory.VerifyCallerAccountAsync(bobBrain, "alice", ct));
        Assert.False(await kernelDirectory.VerifyCallerAccountAsync(new BrainId("unknown"), "bob", ct));

        // Silent key replacement for a pinned brain must fail closed.
        using var rogueKeys = BrainKeyPair.Generate();
        await Assert.ThrowsAsync<CryptographicException>(() =>
            directory.PinAsync(bobBrain, rogueKeys.ExportPublicKeys(), ct).AsTask());

        // 3. Alice's echo neuron exposes [Shared] Echo for Bob.
        var echoId = new NeuronId(aliceBrain, "facts.kernel.relay.note", "echo-1");

        // 4. Wire BrainEnvelopeReceiver with non-null fail-closed scoped verifyCallerAccount and SealedRelayBrainTransport.
        var receiver = TestRelayFactory.CreateReceiver(
            isLocalBrain: brain => brain == aliceBrain,
            signer: signer,
            scopedKeyLookup: kernelDirectory.GetPinnedKeysForAsync,
            edge: os.Edge,
            invoke: os.InvokeLocalAsync,
            post: os.PostLocalAsync,
            timeProvider: clock,
            scopedVerifyCallerAccount: kernelDirectory.VerifyCallerAccountForAsync);

        var captured = new List<BrainEnvelope>();
        var transport = TestRelayFactory.CreateTransport(
            signer: signer,
            keyLookup: directory.GetPinnedKeysAsync,
            callers: os.Callers,
            relay: async (envelope, token) =>
            {
                captured.Add(envelope);
                var reply = await receiver.DeliverAsync(envelope, token).ConfigureAwait(false);
                captured.Add(reply);
                return reply;
            },
            isRemote: brain => brain == aliceBrain,
            localBrain: bobBrain,
            timeProvider: clock);

        // 5. Bob invokes Alice's offered neuron through SealedRelayBrainTransport; private keys never leave BrainKeysNeuron.
        using (os.Edge.Enter(os.Edge.Person("bob", "bob", bobBrain)))
        {
            var call = new RuntimeInvocation(
                Behavior: string.Empty,
                Contract: "facts.kernel.relay.note",
                Key: echoId.ToString(),
                Method: nameof(IKernelRelayEcho.Echo),
                Arguments: [JsonSerializer.SerializeToElement("non-exportable-e2ee", RuntimeProtocol.Json)]);
            var result = await transport.InvokeRemoteAsync(echoId, call, ct);
            Assert.NotNull(result);
            Assert.Equal("echo:non-exportable-e2ee", result.Value.GetString());
        }

        // 6. Spoofed CallerAccount from Bob's brain is rejected fail-closed by BrainEnvelopeReceiver.
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", bobBrain)))
        {
            var call = new RuntimeInvocation(
                Behavior: string.Empty,
                Contract: "facts.kernel.relay.note",
                Key: echoId.ToString(),
                Method: nameof(IKernelRelayEcho.Echo),
                Arguments: [JsonSerializer.SerializeToElement("spoof", RuntimeProtocol.Json)]);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => transport.InvokeRemoteAsync(echoId, call, ct));
        }

        // 7. Cold-start inbound delivery with empty in-memory pins and callers.Current == null reads IFriends(targetBrain).List() under module scope.
        var coldDirectory = new BrainRelayKeyDirectory(provider, callers: null);
        Assert.Null(os.Callers.Current);
        var charlieBrain = new BrainId("charlie");
        using var charlieKeys = BrainKeyPair.Generate();
        await coldDirectory.PinForAsync(aliceBrain, charlieBrain, charlieKeys.ExportPublicKeys(), ct);
        coldDirectory.PinAccountFor(aliceBrain, charlieBrain, "charlie");
        // Multi-brain isolation: charlie's pin under aliceBrain is not visible under bobBrain.
        Assert.Null(await coldDirectory.GetPinnedKeysForAsync(bobBrain, charlieBrain, ct));
        Assert.False(await coldDirectory.VerifyCallerAccountForAsync(bobBrain, charlieBrain, "charlie", ct));
        Assert.True(await coldDirectory.VerifyCallerAccountForAsync(aliceBrain, charlieBrain, "charlie", ct));

        Assert.True(captured.Count >= 2);
        foreach (var envelope in captured)
        {
            Assert.DoesNotContain("non-exportable-e2ee", Encoding.UTF8.GetString(envelope.Ciphertext), StringComparison.Ordinal);
        }
    }
}

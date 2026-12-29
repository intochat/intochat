using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Invocation;

[Shareable]
[NeuronAlias("facts.transport.note"), DefaultNeuronType("facts.transport.note")]
public interface IRemoteSecretNote
{
    [Shared, global::Orleans.Concurrency.ReadOnly] Task<string> Read();
    Task Write(string text);
    [Shared] Task WriteShared(string text);
}

public sealed record RemoteSecretNoteState(string Text)
{
    public RemoteSecretNoteState() : this(string.Empty) { }
}

[Signal("facts.transport.note-changed")]
public sealed record RemoteSecretNoteChanged(string Text) : Signal;

internal static class RemoteSecretNoteBridgeRegistration
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, RemoteSecretNoteNeuron> Instances = new(StringComparer.Ordinal);

#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<IRemoteSecretNote>(
            "facts.transport.note",
            null,
            static (_, id) => Instances.GetOrAdd(id.ToString(), static _ => new RemoteSecretNoteNeuron()));
    }
}

[Neuron("facts.transport.note")]
public sealed class RemoteSecretNoteNeuron : Neuron<RemoteSecretNoteState>, IRemoteSecretNote
{
    [global::Orleans.Concurrency.ReadOnly]
    public Task<string> Read() => Task.FromResult(State.Text);

    public async Task Write(string text)
    {
        await Save(new RemoteSecretNoteState(text), new RemoteSecretNoteChanged(text)).ConfigureAwait(true);
    }

    public Task WriteShared(string text) => Write(text);
}

public sealed class BrainTransportFacts
{
    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    private sealed class SingleServiceProvider(Type serviceType, object instance) : IServiceProvider
    {
        public object? GetService(Type requested) => requested == serviceType ? instance : null;
    }

    [Fact]
    public async Task TwoSeparateTestOSInstancesExchangeOfferedCallsThroughSealedOpaqueRelay()
    {
        var ct = TestContext.Current.CancellationToken;
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        Dictionary<BrainId, BrainPublicKeys> directory = new() { [aliceBrain] = aliceKeys.ExportPublicKeys(), [bobBrain] = bobKeys.ExportPublicKeys() };

        await using var aliceOS = RingZeroTestHarness.Create();
        var captured = new List<BrainEnvelope>();
        RingZeroTestHarness? bobOSRef = null;
        var bobTransport = BuildRelayPair(aliceBrain, bobBrain, aliceKeys, bobKeys, directory, aliceOS, captured, () => bobOSRef!.Callers);
        await using var bobOS = RingZeroTestHarness.Create(services: new SingleServiceProvider(typeof(IBrainTransport), bobTransport));
        bobOSRef = bobOS;

        var noteId = new NeuronId(aliceBrain, "facts.transport.note", "customer-1");
        const string secretText = "secret-customer-data";
        await SeedSharedSecretNoteAsync(aliceOS, aliceBrain, noteId, secretText);
        await AssertBobReadsSealedEnvelopesAndCannotWriteAsync(bobOS, bobBrain, noteId, secretText, captured);
    }

    private static SealedRelayBrainTransport BuildRelayPair(
        BrainId aliceBrain, BrainId bobBrain, BrainKeyPair aliceKeys, BrainKeyPair bobKeys,
        Dictionary<BrainId, BrainPublicKeys> directory, RingZeroTestHarness aliceOS, List<BrainEnvelope> captured, Func<ICallerAmbient> getBobCallers)
    {
        var aliceReceiver = TestRelayFactory.CreateReceiver(aliceBrain, aliceKeys, b => directory.GetValueOrDefault(b), aliceOS.Edge,
            aliceOS.InvokeLocalAsync, (t, c) => aliceOS.PostLocalAsync(t, c));
        return TestRelayFactory.CreateTransport(bobBrain, bobKeys, directory.GetValueOrDefault, new DelegatingCallerAmbient(getBobCallers),
            async (req, tok) => { captured.Add(req); Assert.Equal(aliceBrain, req.To); var res = await aliceReceiver.DeliverAsync(req, tok).ConfigureAwait(false); captured.Add(res); return res; });
    }

    private static async Task SeedSharedSecretNoteAsync(RingZeroTestHarness aliceOS, BrainId aliceBrain, NeuronId noteId, string secretText)
    {
        using (aliceOS.Edge.Enter(aliceOS.Edge.Person("alice", "alice", aliceBrain)))
        {
            await aliceOS.Get<IRemoteSecretNote>(noteId).Write(secretText);
        }
    }

    private static async Task AssertBobReadsSealedEnvelopesAndCannotWriteAsync(
        RingZeroTestHarness bobOS, BrainId bobBrain, NeuronId noteId, string secretText, List<BrainEnvelope> captured)
    {
        using (bobOS.Edge.Enter(bobOS.Edge.Person("bob", "bob", bobBrain)))
        {
            Assert.Equal(secretText, await bobOS.Get<IRemoteSecretNote>(noteId).Read());
            AssertSealedEnvelopesOpaque(captured, secretText);
            var writeError = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bobOS.Get<IRemoteSecretNote>(noteId).Write("tamper"));
            Assert.Contains("Cross-brain security violation:", writeError.Message, StringComparison.Ordinal);
        }
    }

    private static void AssertSealedEnvelopesOpaque(List<BrainEnvelope> captured, string secretText)
    {
        Assert.Equal(2, captured.Count);
        var secretBytes = Encoding.UTF8.GetBytes(secretText);
        foreach (var envelope in captured)
        {
            Assert.NotEmpty(envelope.Ciphertext);
            Assert.NotEmpty(envelope.Signature);
            Assert.NotNull(envelope.EphemeralPublicKey);
            Assert.NotNull(envelope.Nonce);
            Assert.NotNull(envelope.Tag);
            Assert.Equal(-1, envelope.Ciphertext.AsSpan().IndexOf(secretBytes));
            Assert.DoesNotContain(secretText, Encoding.UTF8.GetString(envelope.Ciphertext), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TamperedCiphertextOrWrongSignatureIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        using var attackerKeys = BrainKeyPair.Generate();

        var plaintext = "confidential-payload"u8.ToArray();
        var sealedEnvelope = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-1", plaintext, bobKeys, aliceKeys.ExportPublicKeys());
        Assert.Equal(plaintext, BrainEnvelopeSealer.Open(sealedEnvelope, aliceKeys, bobKeys.ExportPublicKeys()));

        var tamperedCiphertext = (byte[])sealedEnvelope.Ciphertext.Clone();
        tamperedCiphertext[0] ^= 0xFF;
        var tamperedEnvelope = sealedEnvelope with { Ciphertext = tamperedCiphertext };
        Assert.Throws<CryptographicException>(() => BrainEnvelopeSealer.Open(tamperedEnvelope, aliceKeys, bobKeys.ExportPublicKeys()));

        var forgedEnvelope = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-2", plaintext, attackerKeys, aliceKeys.ExportPublicKeys());
        Assert.Throws<CryptographicException>(() => BrainEnvelopeSealer.Open(forgedEnvelope, aliceKeys, bobKeys.ExportPublicKeys()));

        await AssertReceiverRejectsTamperedAndForgedAsync(aliceBrain, bobBrain, aliceKeys, bobKeys, tamperedEnvelope, forgedEnvelope, ct);
    }

    private static async Task AssertReceiverRejectsTamperedAndForgedAsync(
        BrainId aliceBrain, BrainId bobBrain, BrainKeyPair aliceKeys, BrainKeyPair bobKeys,
        BrainEnvelope tamperedEnvelope, BrainEnvelope forgedEnvelope, CancellationToken ct)
    {
        var targetInvoked = false;
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = TestRelayFactory.CreateReceiver(aliceBrain, aliceKeys, b => b == bobBrain ? bobKeys.ExportPublicKeys() : null, aliceOS.Edge,
            (t, c, tok) => { targetInvoked = true; return aliceOS.InvokeLocalAsync(t, c, tok); });
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(tamperedEnvelope, ct));
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(forgedEnvelope, ct));
        Assert.False(targetInvoked);
    }
}

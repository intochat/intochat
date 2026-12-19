using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class HttpBrainRelayEndToEndFacts
{
    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    private sealed class SingleServiceProvider(Type serviceType, object instance) : IServiceProvider
    {
        public object? GetService(Type requested) => requested == serviceType ? instance : null;
    }

    private static HttpBrainRelayClient CreateRelayClient(HttpClient http, Uri baseUri, BrainId brainId) =>
        new(
            http,
            baseUri,
            (request, _) =>
            {
                request.Headers.Add("X-Brain-Id", brainId.Value);
                return ValueTask.CompletedTask;
            });

    [Fact]
    public async Task BobCallsAlicesOfferedNeuronOverRealHttpRelayWithZeroPlaintextOnWire()
    {
        var ct = TestContext.Current.CancellationToken;
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        Dictionary<BrainId, BrainPublicKeys> directory = new() { [aliceBrain] = aliceKeys.ExportPublicKeys(), [bobBrain] = bobKeys.ExportPublicKeys() };

        await using var relayServer = LoopbackBrainRelayServer.Start();
        using var aliceHttp = new HttpClient();
        using var bobHttp = new HttpClient();
        HttpBrainRelayClient aliceClient = CreateRelayClient(aliceHttp, relayServer.BaseUri, aliceBrain), bobClient = CreateRelayClient(bobHttp, relayServer.BaseUri, bobBrain);

        await using var aliceOS = TestOS.Local();
        aliceOS.Register<RemoteSecretNoteNeuron>();
        var receiver = CreateReceiver(aliceBrain, aliceKeys, directory, aliceOS);

        TestOS? bobOSRef = null;
        var transport = new SealedRelayBrainTransport(bobBrain, bobKeys, b => directory.GetValueOrDefault(b), new DelegatingCallerAmbient(() => bobOSRef!.Callers), bobClient.SendAndWaitReplyAsync);
        await using var bobOS = TestOS.Local(o => o.Services = new SingleServiceProvider(typeof(IBrainTransport), transport));
        bobOSRef = bobOS;

        var noteId = new NeuronId(aliceBrain, "facts.transport.note", "http-note-1");
        const string secretText = "secret-over-http";
        await SeedNoteAndOfferAsync(aliceOS, aliceBrain, noteId, secretText, ct);
        await ExerciseRemoteCallOverRelayAsync(aliceClient, receiver, bobOS, bobBrain, noteId, secretText, relayServer, ct);
    }

    private static BrainEnvelopeReceiver CreateReceiver(
        BrainId aliceBrain,
        BrainKeyPair aliceKeys,
        Dictionary<BrainId, BrainPublicKeys> directory,
        TestOS aliceOS) =>
        new(
            aliceBrain,
            aliceKeys,
            brain => directory.TryGetValue(brain, out var keys) ? keys : null,
            aliceOS.Edge,
            (target, call, token) => aliceOS.InvokeLocalAsync(target, call, token),
            (target, call) => aliceOS.PostLocalAsync(target, call));

    private static async Task SeedNoteAndOfferAsync(
        TestOS aliceOS,
        BrainId aliceBrain,
        NeuronId noteId,
        string secretText,
        CancellationToken ct)
    {
        using (aliceOS.Edge.Enter(aliceOS.Edge.Person("alice", "alice", aliceBrain)))
        {
            await aliceOS.Get<IRemoteSecretNote>(noteId).Write(secretText);
            var offers = aliceOS.Get<IOffers>(new NeuronId(aliceBrain, "component.offers", IOffers.DefaultKey));
            await offers.Offer(noteId, "bob", Role.Viewer, ct);
        }
    }

    private static async Task ExerciseRemoteCallOverRelayAsync(
        HttpBrainRelayClient aliceClient,
        BrainEnvelopeReceiver receiver,
        TestOS bobOS,
        BrainId bobBrain,
        NeuronId noteId,
        string secretText,
        LoopbackBrainRelayServer relayServer,
        CancellationToken ct)
    {
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pollTask = aliceClient.RunPollLoopAsync(receiver, pollCts.Token);
        try
        {
            using (bobOS.Edge.Enter(bobOS.Edge.Person("bob", "bob", bobBrain)))
            {
                Assert.Equal(secretText, await bobOS.Get<IRemoteSecretNote>(noteId).Read());
                AssertZeroPlaintextOnWire(relayServer.CapturedBodies.ToArray(), secretText);
                var writeError = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    bobOS.Get<IRemoteSecretNote>(noteId).Write("tamper"));
                Assert.Contains("offer.read-only", writeError.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            await pollCts.CancelAsync();
            await pollTask;
        }
    }

    private static void AssertZeroPlaintextOnWire(string[] captured, string secretText)
    {
        Assert.True(captured.Length >= 2, $"Expected at least 2 captured HTTP bodies (request + reply), got {captured.Length}.");
        foreach (var body in captured)
        {
            Assert.DoesNotContain(secretText, body, StringComparison.Ordinal);
            Assert.Contains("\"ciphertext\"", body, StringComparison.Ordinal);
            Assert.Contains("\"signature\"", body, StringComparison.Ordinal);
        }
    }
}

using IntoChat.Software.Notes.Contracts;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.UI;
using IntoChat.Software.Notes.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Notes.Specs;

[Binding]
public sealed class NotesSteps : IAsyncDisposable
{
    private SoftwareTestHarness<NotesSoftware>? _harness;
    private ManualTimeProvider? _clock;
    private InMemoryNotesStorage? _storage;
    private RecordingOutcome? _lastOutcome;
    private INotesScreen? _screen;
    private string _lastViewJson = string.Empty;
    private long _notesSavedCount;
    private MeterListener? _meterListener;

    private INotesRecorder Recorder => _harness!.Get<INotesRecorder>();

    [When(@"""(.*)"" records a (\d+)-second (?:meeting|dictation) clip and stops recording")]
    public async Task WhenRecordsClipAndStops(string user, int seconds)
    {
        _clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero));
        _storage = new InMemoryNotesStorage();

        _harness = await SoftwareTestHarness<NotesSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(_clock);
                services.AddSingleton<IStorageMounts>(new SingleMountStorageMounts(user, _storage));
                services.AddSingleton<IModelFabric>(new FakeModelFabric("Discussed Q4 roadmap and agreed to ship Slice 3A."));
                services.AddSingleton<IAiAsk>(new FakeAiAsk("# Q4 Roadmap\n- Ship Slice 3A"));
            });

        var recordingId = await Recorder.StartRecordingAsync();
        await Recorder.AppendAudioAsync(recordingId, [1, 2, 3, 4]);
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        _lastOutcome = await Recorder.StopRecordingAsync(recordingId);
    }

    [Then(@"raw audio and structured markdown are persisted in IntoChat\.Sdk\.Storage")]
    public void ThenAudioAndMarkdownPersisted()
    {
        Assert.NotNull(_lastOutcome);
        Assert.True(_lastOutcome!.IndexedToMemory);
        Assert.NotNull(_lastOutcome.AudioRef);
        Assert.NotNull(_lastOutcome.NoteRef);

        Assert.True(_storage!.Files.ContainsKey($"notes/{_lastOutcome.RecordingId}.wav"));
        Assert.True(_storage.Files.ContainsKey($"notes/{_lastOutcome.RecordingId}.md"));
    }

    [Then(@"an ""(.*)"" signal is emitted with source ""(.*)"" and both StorageRefs")]
    public async Task ThenEpisodeCapturedEmitted(string signalName, string expectedSource)
    {
        Assert.Equal("os.memory.episode-captured", signalName);
        EpisodeCaptured? captured = null;
        for (var i = 0; i < 50; i++)
        {
            captured = _harness!.EmittedSignals<EpisodeCaptured>().FirstOrDefault();
            if (captured is not null)
            {
                break;
            }

            await Task.Delay(20);
        }

        Assert.NotNull(captured);
        Assert.Equal(expectedSource, captured!.SourceSoftware);
        Assert.Equal(2, captured.GroundingRefs.Length);
        Assert.Contains(captured.GroundingRefs, r => r.Uri.Value == _lastOutcome!.AudioRef!.Uri.Value);
        Assert.Contains(captured.GroundingRefs, r => r.Uri.Value == _lastOutcome!.NoteRef!.Uri.Value);
    }

    [Then(@"a ""(.*)"" signal is emitted with the transcribed text")]
    public async Task ThenDictationCompletedEmitted(string signalName)
    {
        Assert.Equal("notes.dictation.completed", signalName);
        Assert.NotNull(_lastOutcome);
        Assert.False(_lastOutcome!.IndexedToMemory);

        DictationCompleted? dictation = null;
        for (var i = 0; i < 50; i++)
        {
            dictation = _harness!.EmittedSignals<DictationCompleted>().FirstOrDefault();
            if (dictation is not null)
            {
                break;
            }

            await Task.Delay(20);
        }

        Assert.NotNull(dictation);
        Assert.Equal("Discussed Q4 roadmap and agreed to ship Slice 3A.", dictation!.Text);
    }

    [Then(@"(\d+) ""(.*)"" signals are emitted")]
    public void ThenSignalCountIs(int expectedCount, string signalName)
    {
        Assert.Equal("os.memory.episode-captured", signalName);
        var count = _harness!.EmittedSignals<EpisodeCaptured>().Count;
        Assert.Equal(expectedCount, count);
    }

    [Given(@"the owner opens ""(.*)""")]
    public async Task GivenOwnerOpensNotesScreen(string screenAlias)
    {
        Assert.Equal("app.notes", screenAlias);
        _notesSavedCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.notes.saved")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.notes.saved")
            {
                Interlocked.Add(ref _notesSavedCount, measurement);
            }
        });
        _meterListener.Start();

        _harness = await SoftwareTestHarness<NotesSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner");
        _screen = _harness.Get<INotesScreen>("default");
        var screen = (NotesScreen)_screen;
        await screen.On(new NotesOpen());
        _lastViewJson = ViewValidation.Serialize(screen.Render());
        Assert.DoesNotContain("\"kind\":\"emptyState\"", _lastViewJson, StringComparison.Ordinal);
    }

    [When(@"the owner renames tab ""(.*)"" to ""(.*)"" and opens the ""/"" slash menu")]
    public async Task WhenOwnerRenamesTabAndOpensSlashMenu(string _, string newTitle)
    {
        var screen = (NotesScreen)_screen!;
        await screen.On(new NotesRenameNotebook(newTitle, "arch"));
        await screen.On(new NotesToggleSlashMenu());
        _lastViewJson = ViewValidation.Serialize(screen.Render());
        await screen.On(new NotesInsertSlashBlock("checklist"));
    }

    [Then(@"the tab displays ""(.*)"" with color ""(.*)"" and the slash menu offers ""(.*)""")]
    public void ThenTabDisplaysAndSlashMenuOffers(string expectedTitle, string expectedColor, string expectedSlashItem)
    {
        Assert.Contains(expectedTitle, _lastViewJson, StringComparison.Ordinal);
        Assert.Contains(expectedColor, _lastViewJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedSlashItem, _lastViewJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _notesSavedCount) >= 1, "Expected intochat.notes.saved >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class FakeModelFabric(string text) : FakeNeuronBase, IModelFabric
    {
        public Task<ModelFabricCapabilitiesDto> DescribeCapabilitiesAsync(CancellationToken ct = default)
            => Task.FromResult(new ModelFabricCapabilitiesDto("Test", []));

        public Task<ModelReply> CompleteAsync(FabricChatRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<ModelDelta> StreamAsync(FabricChatRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<string> ClassifyJsonAsync(string prompt, string jsonSchema, string? systemPrompt = null, ModelRole role = ModelRole.Light, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default)
            => Task.FromResult(new TranscriptResult(text, "en", "whisper-fake"));

        public async IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
            IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
            SttOptions? options = null,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield return new TranscriptDelta(text, IsFinal: true, Language: "en");
        }

        public async IAsyncEnumerable<AudioChunk> SynthesizeAsync(string text, TtsOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<VoiceSessionHandle> OpenVoiceSessionAsync(VoiceSessionConfig config, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IntoChat.Sdk.AI.Media.ImageGenerationResult> GenerateImageAsync(IntoChat.Sdk.AI.Media.ImageGenerationRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<float[][]> EmbedAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeAiAsk(string response) : FakeNeuronBase, IAiAsk
    {
        public Task<AiAskResult> AskAsync(
            string systemPrompt,
            string userPrompt,
            ModelRole role = ModelRole.Medium,
            ModelId? explicitModel = null,
            string[]? toolSources = null,
            CancellationToken ct = default)
            => Task.FromResult(new AiAskResult(response, "fast-fake"));

        public Task<AiAskResult> StartTurnAsync(
            AgentTurnRequested request,
            ChatTurnMessage[] history,
            CancellationToken ct = default)
            => Task.FromResult(new AiAskResult(response, "fast-fake"));

        public Task CancelTurnAsync(string runId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private abstract class FakeNeuronBase : INeuron
    {
        public Task Fire(Impulse<Signal> impulse) => Task.CompletedTask;

        public async IAsyncEnumerable<Impulse<Signal>> Propagate(
            Impulse<Signal> impulse,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task Connect(SynapseEdge edge, CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect(SynapseId id, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask<SynapseEdge[]> Synapses() => ValueTask.FromResult<SynapseEdge[]>([]);
        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class SingleMountStorageMounts(string brain, IStorage storage) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brainId, CancellationToken ct = default)
        {
            var id = string.IsNullOrEmpty(brainId.Value) ? brain : brainId.Value;
            IReadOnlyList<StorageMount> list = [new StorageMount($"{id}/local/default", "local", storage)];
            return Task.FromResult(list);
        }
    }

    private sealed class InMemoryNotesStorage : IStorage
    {
        public ConcurrentDictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor("Local Disk", "local-disk", Quota.Unknown, ItemFlags.Read | ItemFlags.Write));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<Item> Stat(ItemId id, CancellationToken ct = default)
            => Task.FromResult(new Item(id, id.Value, ItemKind.File, 0, null, ItemFlags.Read));

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
        {
            var bytes = Files.TryGetValue(id.Value.TrimStart('/'), out var found) ? found : [];
            return Task.FromResult(new Content(bytes, "application/octet-stream", bytes.LongLength));
        }

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
        {
            var folder = (plan.TargetFolder?.Value ?? string.Empty).Trim('/');
            var key = string.IsNullOrEmpty(folder) ? plan.Name! : $"{folder}/{plan.Name}";
            Files[key] = (plan.Inline ?? ReadOnlyMemory<byte>.Empty).ToArray();
            return Task.FromResult(new OperationId($"op-{Guid.NewGuid():N}"));
        }

        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}

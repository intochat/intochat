using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable MEAI001 // Speech client abstractions are evaluation APIs.

namespace IntoChat.OS.Tests.Unit.Modules.AI.Memory;

public sealed class MemoryImportPipelineFacts
{
    private static readonly BrainId Brain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InoCalendarAndPlaudScriptsImportTheirOwnSchemasStepByStep()
    {
        var root = Directory.CreateTempSubdirectory("intochat-import-").FullName;
        try
        {
            var files = new FileAttachmentStore(Path.Combine(root, "attachments"));
            var (calendar, plaud) = await SaveArchivesAsync(files, root);
            var index = new LocalHybridVectorMemoryIndex();
            var graph = new RecordingGraphStore();
            var services = new ServiceCollection()
                .AddSingleton(files)
                .AddSingleton<IVectorMemoryIndex>(index)
                .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
                .AddSingleton<IRelateGraphs>(new SingleGraph(graph))
                .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
                .AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner())
                .AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults("ino"))
                .AddSingleton(TimeProvider.System)
                .BuildServiceProvider();

            await using var os = TestOS.Local(o => { o.DefaultBrain = Brain; o.Services = services; });
            os.Register(typeof(ConversationNeuron).Assembly);
            os.Register<RelateGraphNeuron>();
            os.Register<BehaviorHostNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
            var host = os.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            var source = InoBehaviorScripts.ReadSource(InoBehaviorScripts.MemoryImportScript);
            var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
            var mount = await host.Mount(InoBehaviorScripts.MemoryImportScriptId, source, sha, InoBehaviorScripts.ExperienceId, Ct);
            Assert.True(mount.Succeeded, string.Join("; ", mount.Errors));

            var work = os.Brain.Get<IWork>();

            await os.Brain.Publish(new AttachmentStored(
                calendar.Id, calendar.FileName, calendar.MediaType, "conversations/main"), Ct);
            await WaitForWorkAsync(work, InoBehaviorScripts.MemoryImportScriptId, calendar.Id);

            await os.Brain.Publish(new AttachmentStored(
                plaud.Id, plaud.FileName, plaud.MediaType, "conversations/main"), Ct);
            await WaitForWorkAsync(work, InoBehaviorScripts.MemoryImportScriptId, plaud.Id);

            // Verify each imported meeting & recording lives as its own authoritative IMemoryEntry grain Blob!
            var meetingGrain = await os.Brain.Get<IMemoryEntry>("cal:ev-1").Read(Ct);
            Assert.NotNull(meetingGrain);
            Assert.Equal(MemoryEntryKind.CalendarMeeting, meetingGrain!.Kind);
            Assert.Equal("Budget review", meetingGrain.Title);

            var recordingGrain = await os.Brain.Get<IMemoryEntry>("plaud:rec-1").Read(Ct);
            Assert.NotNull(recordingGrain);
            Assert.Equal(MemoryEntryKind.PlaudRecording, recordingGrain!.Kind);
            Assert.NotEmpty(recordingGrain.Transcript);

            // Verify Qdrant vector index carries MemoryId pointers back to the IMemoryEntry grains!
            var meetingHits = await index.SearchAsync(Brain.Value, new PersonalMemorySearchRequest("budget review Marta"), Ct);
            Assert.Contains(meetingHits, static h => h.Kind == "meeting" && h.Title == "Budget review" && h.MemoryId == "cal:ev-1");
            var transcriptHits = await index.SearchAsync(Brain.Value, new PersonalMemorySearchRequest("Qdrant migration plan"), Ct);
            Assert.Contains(transcriptHits, static h => h.Kind == "recording" && h.RecordingFileId == "rec-1" && h.MemoryId == "plaud:rec-1");

            // Verify RelateDB graph holds entity edges + Memory pointer nodes!
            Assert.Contains(graph.Nodes, static c => c == "Meeting:eventId=ev-1");
            Assert.Contains(graph.Nodes, static c => c == "Recording:fileId=rec-1");
            Assert.Contains(graph.Nodes, static c => c == "Memory:memoryId=cal:ev-1");
            Assert.Contains(graph.Nodes, static c => c == "Memory:memoryId=plaud:rec-1");
            Assert.Contains(graph.Nodes, static c => c.StartsWith("Person:key=", StringComparison.Ordinal));
            Assert.Contains(graph.Nodes, static c => c.StartsWith("Topic:name=", StringComparison.Ordinal));
            Assert.Contains(graph.Nodes, static c => c.StartsWith("ActionItem:id=", StringComparison.Ordinal));
            Assert.Contains(graph.Relationships, static r => r == "Person-[ATTENDED]->Meeting");
            Assert.Contains(graph.Relationships, static r => r == "Recording-[RECORDING_OF]->Meeting");
            Assert.Contains(graph.Relationships, static r => r == "Memory-[MEMORY_OF]->Meeting");
            Assert.Contains(graph.Relationships, static r => r == "Memory-[MEMORY_OF]->Recording");
            Assert.Contains(graph.Relationships, static r => r == "Recording-[COVERS_TOPIC]->Topic");
            Assert.Contains(graph.Relationships, static r => r == "Recording-[PRODUCED_ACTION]->ActionItem");
            Assert.Contains(graph.Relationships, static r => r == "ActionItem-[ASSIGNED_TO]->Person");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ChunkedUploadStagesToDiskAndRewindsOnRetry()
    {
        var root = Directory.CreateTempSubdirectory("intochat-chunked-").FullName;
        try
        {
            var store = new FileAttachmentStore(root);
            var payload = new byte[40_000];
            "SQLite format 3\0"u8.CopyTo(payload);
            payload[^1] = 42;
            var session = new FileAttachmentStore.ChunkedUploadSession("calendar.sqlite", AttachmentValidator.SqliteMediaType, payload.Length, null, Brain.Value);

            var uploadId = await store.BeginChunkedAsync(Brain, session, Ct);
            await store.AppendChunkAsync(Brain, uploadId, 0, new MemoryStream(payload[..25_000]), 32_000, payload.Length, Ct);
            await store.AppendChunkAsync(Brain, uploadId, 0, new MemoryStream(payload[..25_000]), 32_000, payload.Length, Ct); // retry rewinds
            var uploaded = await store.AppendChunkAsync(Brain, uploadId, 25_000, new MemoryStream(payload[25_000..]), 32_000, payload.Length, Ct);
            var saved = await store.CompleteChunkedAsync(Brain, uploadId, session, Ct);

            Assert.Equal(payload.Length, uploaded);
            Assert.Equal(payload.Length, saved.SizeBytes);
            Assert.Equal(payload, await File.ReadAllBytesAsync((await store.TryResolveBlobPathAsync(Brain, saved.Id, Ct))!, Ct));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ChunkedUploadRejectsGapsAndForeignContent()
    {
        var root = Directory.CreateTempSubdirectory("intochat-chunked-").FullName;
        try
        {
            var store = new FileAttachmentStore(root);
            var session = new FileAttachmentStore.ChunkedUploadSession("x.sqlite", AttachmentValidator.SqliteMediaType, 20, null, Brain.Value);
            var uploadId = await store.BeginChunkedAsync(Brain, session, Ct);

            await Assert.ThrowsAsync<AttachmentValidationException>(() =>
                store.AppendChunkAsync(Brain, uploadId, 5, new MemoryStream(new byte[5]), 32, 20, Ct));
            await store.AppendChunkAsync(Brain, uploadId, 0, new MemoryStream(Encoding.ASCII.GetBytes("MZ not a database!!!")), 32, 20, Ct);
            await Assert.ThrowsAsync<AttachmentValidationException>(() => store.CompleteChunkedAsync(Brain, uploadId, session, Ct));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FoundryCatalogPrefixIsStrippedFromSpeechModelIds()
    {
        var inner = new CapturingSpeechToText();
        using var client = new ProviderClientBuilder.DeploymentNormalizingSpeechToTextClient(inner);

        await client.GetTextAsync(new MemoryStream([1]), new SpeechToTextOptions { ModelId = "foundry/gpt-4o-transcribe" }, Ct);

        Assert.Equal("gpt-4o-transcribe", inner.LastModelId);
        Assert.Null(ProviderClientBuilder.DeploymentNormalizingTextToSpeechClient.Normalize(null));
        Assert.Equal("gpt-4o-mini-tts", ProviderClientBuilder.DeploymentNormalizingTextToSpeechClient.Normalize(new TextToSpeechOptions { ModelId = "foundry/gpt-4o-mini-tts" })!.ModelId);
    }

    private static async Task WaitForWorkAsync(IWork work, string owner, string key)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            if ((await work.List(Ct)).Any(run =>
                    string.Equals(run.Owner, owner, StringComparison.Ordinal) &&
                    string.Equals(run.Key, key, StringComparison.Ordinal) &&
                    string.Equals(run.Phase, "completed", StringComparison.Ordinal)))
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Import '{owner}' did not complete work for '{key}'.");
            }

            await Task.Delay(50, Ct);
        }
    }

    private static async Task<(IntoChat.OS.Modules.Flutter.Conversations.AttachmentRef Calendar, IntoChat.OS.Modules.Flutter.Conversations.AttachmentRef Plaud)> SaveArchivesAsync(FileAttachmentStore files, string root)
    {
        var start = DateTimeOffset.Parse("2026-06-10T14:00:00Z").ToUnixTimeMilliseconds();

        var calendarPath = Path.Combine(root, "calendar.sqlite");
        await using (var db = new SqliteConnection($"Data Source={calendarPath};Pooling=False"))
        {
            await db.OpenAsync(Ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = $"""
                CREATE TABLE events (event_ref TEXT, event_id TEXT, title TEXT, description TEXT, start_ms INTEGER, end_ms INTEGER, attendees_emails TEXT, location TEXT);
                INSERT INTO events VALUES ('ev-1', 'e1', 'Budget review', 'Q3 numbers with Marta', {start}, {start + 3_600_000}, 'marta@example.com, jeff@example.com', NULL);
                INSERT INTO events VALUES ('ev-2', 'e2', 'Standup', NULL, {start + 86_400_000}, {start + 86_400_000 + 900_000}, '', NULL);
                INSERT INTO events VALUES ('ev-3', 'e3', 'Retro', NULL, {start + 172_800_000}, {start + 172_800_000 + 3_600_000}, '', 'Room 4');
                """;
            await cmd.ExecuteNonQueryAsync(Ct);
        }

        var plaudPath = Path.Combine(root, "plaud.sqlite");
        await using (var db = new SqliteConnection($"Data Source={plaudPath};Pooling=False"))
        {
            await db.OpenAsync(Ct);
            await using var cmd = db.CreateCommand();
            const string outlineJson = """[{"start_time":0,"end_time":60000,"topic":"Qdrant Migration Plan"}]""";
            cmd.CommandText = $"""
                CREATE TABLE recordings (file_id TEXT, name TEXT, start_at_ms INTEGER, primary_summary_md TEXT, polished_transcript_text TEXT, transcript_text TEXT, outline_json TEXT);
                INSERT INTO recordings VALUES ('rec-1', 'Budget call', {start + 120_000}, '## Action Items' || char(10) || '### @Jeff' || char(10) || '- Send the Qdrant migration plan', 'Jeff: we agreed on the Qdrant migration plan' || char(10) || 'Marta: numbers look fine', 'raw', '{outlineJson}');
                INSERT INTO recordings VALUES ('rec-2', 'Walk and talk', {start + 999_000_000}, NULL, '', 'Just thinking out loud', NULL);
                """;
            await cmd.ExecuteNonQueryAsync(Ct);
        }

        return (await SaveAsync(files, calendarPath, "calendar.sqlite"), await SaveAsync(files, plaudPath, "plaud.sqlite"));
    }

    private static async Task<IntoChat.OS.Modules.Flutter.Conversations.AttachmentRef> SaveAsync(FileAttachmentStore files, string path, string fileName)
    {
        var bytes = await File.ReadAllBytesAsync(path, Ct);
        var validated = AttachmentValidator.ValidateUpload(fileName, AttachmentValidator.SqliteMediaType, bytes);
        var saved = await files.SaveAsync(Brain, null, validated, bytes, null, Ct);
        return new IntoChat.OS.Modules.Flutter.Conversations.AttachmentRef(saved.Id, saved.Kind, saved.FileName, saved.MediaType, saved.SizeBytes, saved.Url);
    }

    private sealed class NoSecretsRedactor : ISecretRedactor
    {
        public static readonly NoSecretsRedactor Instance = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class SingleGraph(IRelateGraphStore store) : IRelateGraphs
    {
        public IRelateGraphStore For(BrainId brain) => store;
    }

    private sealed class RecordingGraphStore : IRelateGraphStore
    {
        public ConcurrentQueue<string> Nodes { get; } = new();
        public ConcurrentQueue<string> Relationships { get; } = new();
        public bool IsAvailable => true;
        public string? UnavailableReason => null;

        public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(1000, AllowWrites: false), ct);

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
        {
            if (!bounds.AllowWrites && cypher.Contains("MATCH (m:Meeting)", StringComparison.Ordinal))
            {
                var start = DateTimeOffset.Parse("2026-06-10T14:00:00Z").ToUnixTimeMilliseconds();
                var row = new Dictionary<string, object?> { ["id"] = "ev-1", ["title"] = "Budget review", ["at"] = start };
                return Task.FromResult(new RelateQueryResult(["id", "title", "at"], [row], 1.0));
            }

            if (bounds.AllowWrites && parameters is not null && parameters.TryGetValue("rows", out var rawRows))
            {
                var nodeMatch = System.Text.RegularExpressions.Regex.Match(cypher, @"MERGE\s+\(n:(?<label>\w+)\s+\{(?<prop>\w+):\s*row\.key\}");
                var relMatch = System.Text.RegularExpressions.Regex.Match(cypher, @"MERGE\s+\(a:(?<from>\w+)\s+.*?\)\s+MERGE\s+\(b:(?<to>\w+)\s+.*?\)\s+MERGE\s+\(a\)-\[:(?<rel>\w+)\]->\(b\)");
                if (rawRows is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Array } jsonArr)
                {
                    foreach (var el in jsonArr.EnumerateArray())
                    {
                        if (nodeMatch.Success && el.TryGetProperty("key", out var kEl))
                        {
                            Nodes.Enqueue($"{nodeMatch.Groups["label"].Value}:{nodeMatch.Groups["prop"].Value}={kEl}");
                        }
                        else if (relMatch.Success)
                        {
                            Relationships.Enqueue($"{relMatch.Groups["from"].Value}-[{relMatch.Groups["rel"].Value}]->{relMatch.Groups["to"].Value}");
                        }
                    }
                }
                else if (rawRows is System.Collections.IEnumerable rows)
                {
                    foreach (var item in rows)
                    {
                        if (item is IReadOnlyDictionary<string, object?> map)
                        {
                            if (nodeMatch.Success && map.TryGetValue("key", out var k))
                            {
                                Nodes.Enqueue($"{nodeMatch.Groups["label"].Value}:{nodeMatch.Groups["prop"].Value}={k}");
                            }
                            else if (relMatch.Success)
                            {
                                Relationships.Enqueue($"{relMatch.Groups["from"].Value}-[{relMatch.Groups["rel"].Value}]->{relMatch.Groups["to"].Value}");
                            }
                        }
                    }
                }
            }

            return Task.FromResult(new RelateQueryResult([], [], 1.0));
        }

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            Nodes.Enqueue($"{label}:{keyProperty}={keyValue}");
            return Task.FromResult(new RelateQueryResult([], [], 1.0));
        }

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            Relationships.Enqueue($"{fromLabel}-[{relationshipType}]->{toLabel}");
            return Task.FromResult(new RelateQueryResult([], [], 1.0));
        }

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), IsAvailable: true));

        public void Dispose() { }
    }

    private sealed class CapturingSpeechToText : ISpeechToTextClient
    {
        public string? LastModelId { get; private set; }

        public Task<SpeechToTextResponse> GetTextAsync(Stream audioSpeechStream, SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastModelId = options?.ModelId;
            return Task.FromResult(new SpeechToTextResponse("ok"));
        }

        public IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(Stream audioSpeechStream, SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}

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
            var work = os.Brain.Get<IWork>();
            var conversation = os.Brain.Get<IntoChat.OS.Modules.Flutter.Conversations.IConversation>("conversations/main");

            // Posting a message with .sqlite attachments triggers native in-process MemoryIngestionNeuron ([Reacts])
            // with zero out-of-process sandbox script dependency!
            await conversation.PostUserMessage("IMPORT MY CALENDAR", [calendar], clientMessageId: "import-cal-1", ct: Ct);
            await WaitForWorkAsync(work, InoBehaviorScripts.MemoryImportScriptId, calendar.Id);

            await conversation.PostUserMessage("IMPORT MY PLAUD", [plaud], clientMessageId: "import-plaud-1", ct: Ct);
            await WaitForWorkAsync(work, InoBehaviorScripts.MemoryImportScriptId, plaud.Id);

            var imports = await os.Brain.Get<IPersonalMemory>().ListImports(Ct);
            Assert.Equal(2, imports.Length);
            Assert.All(imports, static j => Assert.Equal("completed", j.Phase));

            // Verify each imported meeting & recording lives as its own authoritative IMemoryEntry grain Blob!
            var meetingGrain = await os.Brain.Get<IMemoryEntry>("cal:ev-1").Read(Ct);
            Assert.NotNull(meetingGrain);
            Assert.Equal(MemoryEntryKind.CalendarMeeting, meetingGrain!.Kind);
            Assert.Equal("Budget review", meetingGrain.Title);

            var recordingGrain = await os.Brain.Get<IMemoryEntry>("plaud:rec-1").Read(Ct);
            Assert.NotNull(recordingGrain);
            Assert.Equal(MemoryEntryKind.PlaudRecording, recordingGrain!.Kind);
            Assert.NotEmpty(recordingGrain.Transcript);

            var secondPageRecording = await os.Brain.Get<IMemoryEntry>("plaud:rec-3").Read(Ct);
            Assert.NotNull(secondPageRecording);
            Assert.Equal("Second page follow-up", secondPageRecording!.Title);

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

    [Fact]
    public async Task ExternalOAuthBrainTurnStampsVerifiedPrincipalInsteadOfAccountAndUnifiesMemoryStores()
    {
        var extPrincipal = "ext-00e94b38c7fa3b1b5de1366691bf0b46";
        var extAccount = $"account-{extPrincipal}";
        var extBrain = new BrainId($"brain-{extPrincipal}");

        var index = new LocalHybridVectorMemoryIndex();
        var graph = new RecordingGraphStore();
        var identity = new StubOAuthIdentityClient(extBrain.Value, extAccount, extPrincipal);
        DigitalBrain.Access.EdgeAuthority? capturedEdge = null;
        var services = new ServiceCollection()
            .AddSingleton<IVectorMemoryIndex>(index)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IRelateGraphs>(new SingleGraph(graph))
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .AddSingleton<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>(identity)
            .AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults("ino"))
            .AddSingleton(TimeProvider.System)
            .AddSingleton(_ => capturedEdge ?? throw new InvalidOperationException("EdgeAuthority not yet captured."));

        await using var os = TestOS.Local(o => { o.DefaultBrain = extBrain; o.Services = services.BuildServiceProvider(); });
        capturedEdge = os.Edge;
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<IntoChat.OS.Modules.AI.PersonalMemoryNeuron>();
        os.Register<MemoryEntryNeuron>();
        os.Register<MemoryConsolidationNeuron>();
        os.Register<IntoChat.OS.Modules.AI.AgentTurnEngineNeuron>();
        os.Register<RelateGraphNeuron>();
        os.Register<CapturingCallerLlmNeuron>();

        // 1. User signed in via OAuth (PrincipalId = "ext-...", AccountId = "account-ext-...", BrainId = "brain-ext-...")
        using (os.Edge.Enter(os.Edge.Person(extPrincipal, extAccount, extBrain)))
        {
            var memory = os.Brain.Get<IMemory>();
            var fact = await memory.RememberFact("customer", "Prefers bilingual RelateDB graphs");
            var rule = await memory.RememberRule("imports", "Import Calendar before Plaud for meeting correlation");

            // Phase 2 unification: IMemory writes automatically project into IPersonalMemory grains + vector index!
            var factEntry = await os.Brain.Get<IPersonalMemory>().ReadEntry($"fact:{fact.Id}", Ct);
            Assert.NotNull(factEntry);
            Assert.Equal(MemoryEntryKind.Fact, factEntry!.Kind);

            var ruleEntry = await os.Brain.Get<IPersonalMemory>().ReadEntry($"note:{rule.Id}", Ct);
            Assert.NotNull(ruleEntry);
            Assert.Equal(MemoryEntryKind.Rule, ruleEntry!.Kind);
        }

        // 2. Simulate Scheduler / Router / 2s Watchdog firing AgentTurnEngineNeuron with OriginPersonAccount = "account-ext-..."
        CapturingCallerLlmNeuron.LastCapturedFor = null;
        using (os.Edge.Enter(os.Edge.Scheduler(extBrain)))
        {
            var outcome = await os.Brain.Get<IntoChat.OS.Modules.AI.Agents.IAgentTurnEngine>().ExecuteTurnAsync(
                new IntoChat.OS.Modules.AI.Agents.AgentTurnRequest(
                    "ino",
                    "conversations/main",
                    "Do you have access to my memories?",
                    MessageId: "said/turn-1",
                    OriginPersonAccount: extAccount),
                Ct);
            Assert.True(outcome.Succeeded, outcome.Error);
        }

        // Verify the turn stamped Principal = "ext-..." (NOT "account-ext-..."), and CapabilityGrantPolicy admits Agent!
        Assert.NotNull(CapturingCallerLlmNeuron.LastCapturedFor);
        Assert.Equal(extPrincipal, CapturingCallerLlmNeuron.LastCapturedFor!.Principal);
        Assert.Equal(extAccount, CapturingCallerLlmNeuron.LastCapturedFor.Account);

        var agentCaller = os.Edge.Agent(CapturingCallerLlmNeuron.LastCapturedFor, extBrain, "conversations/main");
        var member = new DigitalBrain.Capabilities.Identity.Member
        {
            PrincipalId = extPrincipal,
            AccountId = extAccount,
            BrainId = extBrain.Value,
            Role = DigitalBrain.Capabilities.Identity.MemberRole.Owner,
            DisplayName = "OAuth Customer",
        };
        var decision = IntoChat.OS.Modules.Identity.Grants.CapabilityGrantPolicy.Evaluate(
            agentCaller,
            new DigitalBrain.Capabilities.Identity.CallRequest
            {
                TargetNeuron = $"ai.personal-memory/{extBrain.Value}/main",
                Operation = "ai.personal-memory.Search",
            },
            member,
            []);
        Assert.NotNull(decision);
        Assert.True(decision!.Allowed, decision.Explanation);

        await os.Idle();
        // Verify settled 1:1 conversation turn also created Memory-[MEMORY_OF]->Episode in RelateDB!
        Assert.Contains(graph.Relationships, static r => r == "Memory-[MEMORY_OF]->Episode");
        Assert.Contains(graph.Relationships, static r => r == "Person-[PARTICIPATED_IN]->Episode");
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
                INSERT INTO recordings VALUES ('rec-3', 'Second page follow-up', {start + 999_900_000}, NULL, '', 'Verifies multi-page TestClock pump chaining', NULL);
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

    [DigitalBrain.Neurons.Neuron("ai.llm"), DigitalBrain.Neurons.StatelessNeuron]
    private sealed class CapturingCallerLlmNeuron : DigitalBrain.Neurons.Neuron, ILLM
    {
        public static DigitalBrain.Access.Actor.Person? LastCapturedFor { get; set; }

        public Task<IntoChat.OS.Modules.AI.Inference.ModelDescriptor> Describe(ModelSelection? selection = null) => throw new NotSupportedException();
        public Task<IntoChat.OS.Modules.AI.Inference.InferenceResult> Generate(IntoChat.OS.Modules.AI.Inference.InferenceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async IAsyncEnumerable<IntoChat.OS.Modules.AI.Inference.InferenceUpdate> GenerateStreaming(IntoChat.OS.Modules.AI.Inference.InferenceRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastCapturedFor = Context.Caller?.For;
            yield return new IntoChat.OS.Modules.AI.Inference.InferenceUpdate("assistant", [new IntoChat.OS.Modules.AI.Inference.AiText("Yes, I have full access to your memories.")], "stop", null, null, null, request.Model?.Model);
            await Task.CompletedTask;
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default) => Task.FromResult("{}");

        public async IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastCapturedFor = Context.Caller?.For;
            yield return "Yes, I have full access to your memories.";
            await Task.CompletedTask;
        }
    }

    private sealed class StubOAuthIdentityClient(string brainId, string accountId, string principalId)
        : IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient
    {
        private readonly DigitalBrain.Capabilities.Identity.Account _account = new()
        {
            AccountId = accountId,
            Name = "OAuth Customer",
            OwnerPrincipalId = principalId,
        };

        private readonly DigitalBrain.Capabilities.Identity.Member _owner = new()
        {
            PrincipalId = principalId,
            AccountId = accountId,
            BrainId = brainId,
            Role = DigitalBrain.Capabilities.Identity.MemberRole.Owner,
            DisplayName = "OAuth Customer",
        };

        public Task<DigitalBrain.Capabilities.Identity.Account?> ReadAccount(string id)
            => Task.FromResult(string.Equals(id, accountId, StringComparison.Ordinal) ? _account : null);
        public Task<DigitalBrain.Capabilities.Identity.Account?> OwnerOfBrain(string id)
            => Task.FromResult(string.Equals(id, brainId, StringComparison.Ordinal) ? _account : null);
        public Task<DigitalBrain.Capabilities.Identity.Member?> Membership(string b, string p)
            => Task.FromResult(string.Equals(b, brainId, StringComparison.Ordinal) && string.Equals(p, principalId, StringComparison.Ordinal) ? _owner : null);
        public Task EnsureAccount(DigitalBrain.Capabilities.Identity.Account account) => Task.CompletedTask;
        public Task<DigitalBrain.Capabilities.Identity.BrainProvision> CreateBrain(string a, string p, string op, string dn, DigitalBrain.Capabilities.Identity.BrainKind kind) => throw new NotSupportedException();
        public Task<DigitalBrain.Capabilities.Identity.BrainProvision> EnsureBrain(DigitalBrain.Capabilities.Identity.Member owner) => throw new NotSupportedException();
        public Task<DigitalBrain.Capabilities.Identity.BrainProvision> ProvisionOwner(DigitalBrain.Capabilities.Identity.Member owner) => throw new NotSupportedException();
        public Task<bool> IsRegistered(string p) => Task.FromResult(string.Equals(p, principalId, StringComparison.Ordinal));
        public Task<DigitalBrain.Capabilities.Identity.BrainProvision> RegisterPrincipal(string p, string dn) => throw new NotSupportedException();
        public Task<DigitalBrain.Capabilities.Identity.BrainProvision?> CompleteRegistration(string p) => throw new NotSupportedException();
        public Task<DigitalBrain.Capabilities.Identity.BrainEntry[]> BrainsOf(string p) => Task.FromResult<DigitalBrain.Capabilities.Identity.BrainEntry[]>([new(brainId, DigitalBrain.Capabilities.Identity.BrainKind.Personal)]);
        public Task<DigitalBrain.Capabilities.Identity.BrainKind> KindOf(string b) => Task.FromResult(DigitalBrain.Capabilities.Identity.BrainKind.Personal);
        public Task<bool> BrainExists(string b) => Task.FromResult(string.Equals(b, brainId, StringComparison.Ordinal));
        public Task<DigitalBrain.Capabilities.Identity.Member?> EnsureMember(DigitalBrain.Capabilities.Identity.Member member) => Task.FromResult<DigitalBrain.Capabilities.Identity.Member?>(member);
        public Task RemoveMember(string b, string a) => Task.CompletedTask;
        public Task RemovePrincipalMember(string b, string p) => Task.CompletedTask;
        public Task<DigitalBrain.Capabilities.Identity.CallDecision?> Authorize(DigitalBrain.Access.Caller? caller, DigitalBrain.Capabilities.Identity.CallRequest request) => Task.FromResult<DigitalBrain.Capabilities.Identity.CallDecision?>(DigitalBrain.Capabilities.Identity.CallDecision.Allow());
        public Task<DigitalBrain.Capabilities.Identity.Grant[]> ListGrants(string b) => Task.FromResult<DigitalBrain.Capabilities.Identity.Grant[]>([]);
        public Task<DigitalBrain.Capabilities.Identity.Grant> GrantAsOwner(string b, DigitalBrain.Capabilities.Identity.Grant grant) => Task.FromResult(grant);
        public Task RevokeAsOwner(string b, string grantId) => Task.CompletedTask;
    }
}

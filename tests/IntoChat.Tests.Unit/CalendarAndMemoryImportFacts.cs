using System.Net;
using System.Text;
using Google.Software.Calendar;
using Google.Software.Calendar.Contracts;
using Google.Software.Calendar.Internal;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Internal;
using IntoChat.Software.Memory.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MemoryScope = IntoChat.Sdk.Memory.MemoryScope;

namespace IntoChat.Tests.Unit;

public sealed class CalendarAndMemoryImportFacts
{
    [Fact]
    public async Task GoogleCalendarSoftware_RegistersReadOnlyOAuthConnectorAndContributors()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        GoogleCalendarSoftware.ConfigureServices(services, config);
        using var provider = services.BuildServiceProvider();

        var def = provider.GetRequiredService<ConnectorDefinition>();
        Assert.Equal("google-calendar", def.Id);
        Assert.Equal("Google Calendar", def.DisplayName);
        Assert.Single(def.OAuthMethods);
        var oauth = def.OAuthMethods[0];
        Assert.True(oauth.Pkce);
        Assert.Equal([GoogleCalendarSoftware.ReadOnlyScope], oauth.Scopes);
        Assert.DoesNotContain(oauth.Scopes, static s => s.Contains("calendar.events", StringComparison.OrdinalIgnoreCase));

        var descriptor = provider.GetServices<IConnectorDescriptor>().Single();
        var info = await descriptor.DescribeConnectorAsync(TestContext.Current.CancellationToken);
        Assert.Equal("google-calendar", info.Id);
        Assert.Equal("Google Calendar", info.DisplayName);

        var settings = provider.GetServices<ISettingsContributor>().Single().DescribeSettings();
        Assert.Equal(SettingsSectionId.Connections, settings.Section);

        var tools = provider.GetServices<ISoftwareToolContributor>().Single().DescribeTools();
        Assert.All(tools, static t => Assert.False(t.RequiresApproval));
        Assert.Contains(tools, static t => t.Name == "gcal_sync_memory");
    }

    [Fact]
    public async Task GoogleCalendarSync_PaginatesFiltersCancelledUsesIncrementalSyncTokenAndDeduplicates()
    {
        var handler = new FakeGoogleCalendarHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://www.googleapis.com/") };
        var api = new GoogleCalendarApiClient(http);
        var memory = new RecordingMemory();
        var sync = new GoogleCalendarSync(new InMemoryNeuronState<GoogleCalendarSyncState>(), api, injectedMemory: memory);

        var first = await sync.SyncNowAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, first.CalendarsSynced);
        Assert.Equal(2, first.EventsImported);
        Assert.Equal(0, first.EventsUpdated);
        Assert.Equal(1, first.EventsSkippedCancelled);

        var tokens = await sync.GetSyncTokensAsync(TestContext.Current.CancellationToken);
        Assert.Equal("sync-token-1", tokens["primary"]);

        // Verify canonical cal:{eventId} keys and graph metadata in memory
        Assert.Equal(2, memory.Drafts.Count);
        Assert.Contains(memory.Drafts, static d =>
            d.Kind == "meeting"
            && d.GroundingRefs is [var r, ..] && r.Uri.Value == "cal:evt-1"
            && d.Body.Contains("Calendar: Work", StringComparison.Ordinal)
            && d.Body.Contains("MeetingSeries: series-weekly", StringComparison.Ordinal)
            && d.Body.Contains("alice@example.com", StringComparison.Ordinal));
        Assert.DoesNotContain(memory.Drafts, static d => d.GroundingRefs?.Any(static r => r.Uri.Value == "cal:evt-cancelled") == true);

        // Second sync returns unchanged event + same token -> idempotent (0 imported, 0 updated)
        var second = await sync.SyncNowAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, second.EventsImported);
        Assert.Equal(0, second.EventsUpdated);
        Assert.Equal(2, memory.Drafts.Count);

        // Third sync simulates HTTP 410 Gone -> clears syncToken and performs full resync with updated title
        handler.SimulateGoneOnce = true;
        handler.UpdatedTitleForEvt1 = "Q4 Planning (Updated)";
        var third = await sync.SyncNowAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, third.EventsImported);
        Assert.Equal(1, third.EventsUpdated);
        Assert.Equal("sync-token-2", (await sync.GetSyncTokensAsync(TestContext.Current.CancellationToken))["primary"]);
    }

    [Fact]
    public void MemoryAttachmentValidator_ValidatesIcsAndSqliteHeadersAndRejectsInvalidInputs()
    {
        var validIcs = Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n");
        var icsResult = MemoryAttachmentValidator.Validate("team.ics", validIcs);
        Assert.True(icsResult.IsValid);
        Assert.Equal("text/calendar", icsResult.MediaType);

        // UTF-8 BOM is accepted
        var bomIcs = Encoding.UTF8.GetPreamble().Concat(validIcs).ToArray();
        Assert.True(MemoryAttachmentValidator.Validate("bom.ics", bomIcs).IsValid);

        // Missing BEGIN:VCALENDAR header is rejected with clear error
        var badIcs = Encoding.UTF8.GetBytes("NOT A CALENDAR FILE");
        var badIcsRes = MemoryAttachmentValidator.Validate("broken.ics", badIcs);
        Assert.False(badIcsRes.IsValid);
        Assert.Contains("BEGIN:VCALENDAR", badIcsRes.ErrorMessage, StringComparison.Ordinal);

        // Invalid UTF-8 bytes rejected
        var invalidUtf8 = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
        var utf8Res = MemoryAttachmentValidator.Validate("corrupt.ics", invalidUtf8);
        Assert.False(utf8Res.IsValid);
        Assert.Contains("UTF-8", utf8Res.ErrorMessage, StringComparison.Ordinal);

        // Valid SQLite magic header accepted
        var sqliteMagic = "SQLite format 3\0"u8.ToArray();
        var sqliteRes = MemoryAttachmentValidator.Validate("calendar.sqlite", sqliteMagic);
        Assert.True(sqliteRes.IsValid);
        Assert.Equal("application/vnd.sqlite3", sqliteRes.MediaType);

        // Invalid SQLite magic header rejected
        var badSqlite = Encoding.UTF8.GetBytes("not a sqlite database");
        var badSqliteRes = MemoryAttachmentValidator.Validate("fake.sqlite", badSqlite);
        Assert.False(badSqliteRes.IsValid);
        Assert.Contains("SQLite", badSqliteRes.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MeetingArchiveImporter_ParsesIcsSkipsCancelledAndSupportsSqliteFormats()
    {
        var ct = TestContext.Current.CancellationToken;
        var ics = """
            BEGIN:VCALENDAR
            VERSION:2.0
            X-WR-CALNAME:Product Team
            BEGIN:VEVENT
            UID:evt-ics-42
            SUMMARY:Weekly Design
             Review
            DTSTART:20261201T170000Z
            DTEND:20261201T180000Z
            ORGANIZER;CN=Alice:mailto:alice@example.com
            ATTENDEE;CN=Bob:mailto:bob@example.com
            RRULE:FREQ=WEEKLY;BYDAY=TU
            LOCATION:Room 4B
            DESCRIPTION:Discuss calendar OAuth and memory import.
            END:VEVENT
            BEGIN:VEVENT
            UID:evt-ics-cancelled
            SUMMARY:Cancelled Sync
            STATUS:CANCELLED
            END:VEVENT
            END:VCALENDAR
            """;

        var memory = new RecordingMemory();
        var icsResult = await MeetingArchiveImporter.ImportBytesAsync("product.ics", Encoding.UTF8.GetBytes(ics), memory, ct: ct);
        Assert.True(icsResult.Succeeded);
        Assert.Equal(1, icsResult.ImportedCount);
        Assert.Equal(1, icsResult.SkippedCancelledCount);
        Assert.Single(icsResult.Records);
        Assert.Equal("cal:evt-ics-42", icsResult.Records[0].CanonicalKey);
        Assert.Equal("Weekly DesignReview", icsResult.Records[0].Title);
        Assert.Contains("Calendar: Product Team", icsResult.Records[0].Body, StringComparison.Ordinal);
        Assert.Contains("Bob <bob@example.com>", icsResult.Records[0].Body, StringComparison.Ordinal);
        Assert.Contains("MeetingSeries: FREQ=WEEKLY;BYDAY=TU", icsResult.Records[0].Body, StringComparison.Ordinal);

        // Test calendar.sqlite
        var calDbPath = Path.Combine(Path.GetTempPath(), $"cal-test-{Guid.NewGuid():N}.sqlite");
        var plaudDbPath = Path.Combine(Path.GetTempPath(), $"plaud-test-{Guid.NewGuid():N}.sqlite");
        var unknownDbPath = Path.Combine(Path.GetTempPath(), $"unknown-test-{Guid.NewGuid():N}.sqlite");
        try
        {
            await CreateCalendarSqliteAsync(calDbPath, ct);
            var calRes = await MeetingArchiveImporter.ImportFileAsync(calDbPath, memory, ct);
            Assert.True(calRes.Succeeded);
            Assert.Equal("calendar.sqlite", calRes.SourceKind);
            Assert.Equal(1, calRes.ImportedCount);
            Assert.Equal(1, calRes.SkippedCancelledCount);
            Assert.Equal("cal:evt-sql-1", calRes.Records[0].CanonicalKey);

            await CreatePlaudSqliteAsync(plaudDbPath, ct);
            var plaudRes = await MeetingArchiveImporter.ImportFileAsync(plaudDbPath, memory, ct);
            Assert.True(plaudRes.Succeeded);
            Assert.Equal("plaud.sqlite", plaudRes.SourceKind);
            Assert.Equal(1, plaudRes.ImportedCount);
            Assert.Equal("plaud:rec-99", plaudRes.Records[0].CanonicalKey);
            Assert.Equal("recording", plaudRes.Records[0].Kind);

            await CreateUnknownSqliteAsync(unknownDbPath, ct);
            var unknownRes = await MeetingArchiveImporter.ImportFileAsync(unknownDbPath, memory, ct);
            Assert.False(unknownRes.Succeeded);
            Assert.Contains("calendar.sqlite", unknownRes.Message, StringComparison.Ordinal);
            Assert.Contains("plaud.sqlite", unknownRes.Message, StringComparison.Ordinal);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(calDbPath)) { File.Delete(calDbPath); }
            if (File.Exists(plaudDbPath)) { File.Delete(plaudDbPath); }
            if (File.Exists(unknownDbPath)) { File.Delete(unknownDbPath); }
        }
    }

    [Fact]
    public async Task Screens_ExposeGoogleCalendarConnectionAndGuidedMemoryImportWithoutEmojiTofu()
    {
        // 1. ConnectionsScreen lists Google Calendar with Sign in / Probe / Sync now / Disconnect
        var connScreen = new ConnectionsScreen(new InMemoryNeuronState<ConnectionsScreenState>());
        await connScreen.On(new SelectConnectionSignal("google-calendar"));
        var connPub = await connScreen.Read();
        Assert.NotNull(connPub);
        var connJson = connPub!.View.GetRawText();
        Assert.Contains("Google Calendar", connJson, StringComparison.Ordinal);
        Assert.Contains("btn:conn-connect:google-calendar", connJson, StringComparison.Ordinal);
        Assert.Contains("btn:conn-sync:google-calendar", connJson, StringComparison.Ordinal);
        Assert.Contains("calendar.readonly", connJson, StringComparison.Ordinal);
        Assert.False(ViewValidation.TryFindEmojiTofu(connJson, out _));

        // 2. BrainMemoryScreen renders Import meeting history panel and imports an .ics file
        var memScreen = new BrainMemoryScreen(new InMemoryNeuronState<BrainMemoryScreenState>());
        await memScreen.OnActivateAsync(TestContext.Current.CancellationToken);
        var memPub = await memScreen.Read();
        Assert.NotNull(memPub);
        var memJson = memPub!.View.GetRawText();
        Assert.Contains("Import meeting history", memJson, StringComparison.Ordinal);
        Assert.Contains("Connect Google Calendar", memJson, StringComparison.Ordinal);
        Assert.Contains("dropzone:memory-import", memJson, StringComparison.Ordinal);
        Assert.False(ViewValidation.TryFindEmojiTofu(memJson, out _));

        var tempIcs = Path.Combine(Path.GetTempPath(), $"screen-import-{Guid.NewGuid():N}.ics");
        try
        {
            await File.WriteAllTextAsync(
                tempIcs,
                "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:ui-evt-1\r\nSUMMARY:Launch Sync\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n",
                TestContext.Current.CancellationToken);
            await memScreen.On(new MemoryScreenImportFile(tempIcs));
            var afterImport = (await memScreen.Read())!.View.GetRawText();
            Assert.Contains("Imported 1 meeting(s)", afterImport, StringComparison.Ordinal);
            Assert.Contains("Launch Sync", afterImport, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(tempIcs)) { File.Delete(tempIcs); }
        }

        // 3. ChatScreen empty hero surfaces Google Calendar and meeting history import
        var chatScreen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>());
        await chatScreen.OnActivateAsync(TestContext.Current.CancellationToken);
        var chatPub = await chatScreen.Open();
        Assert.NotNull(chatPub);
        var chatJson = chatPub!.View.GetRawText();
        Assert.Contains("Connect Google Calendar", chatJson, StringComparison.Ordinal);
        Assert.Contains("Import meeting history (.ics / .sqlite)", chatJson, StringComparison.Ordinal);
        Assert.False(ViewValidation.TryFindEmojiTofu(chatJson, out _));
    }

    private static async Task CreateCalendarSqliteAsync(string path, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE events (
                event_ref TEXT PRIMARY KEY,
                summary TEXT,
                description TEXT,
                start_ms INTEGER,
                end_ms INTEGER,
                status TEXT,
                calendar_name TEXT
            );
            INSERT INTO events VALUES ('evt-sql-1', 'Board Prep', 'Review metrics', 1764547200000, 1764550800000, 'confirmed', 'Primary');
            INSERT INTO events VALUES ('evt-sql-2', 'Cancelled Call', '', 1764547200000, 1764550800000, 'cancelled', 'Primary');
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task CreatePlaudSqliteAsync(string path, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE recordings (
                id TEXT PRIMARY KEY,
                title TEXT,
                transcript TEXT,
                created_ms INTEGER
            );
            INSERT INTO recordings VALUES ('rec-99', 'Customer Interview', 'We need one-click calendar sync.', 1764547200000);
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task CreateUnknownSqliteAsync(string path, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TABLE unrelated_items (id INTEGER PRIMARY KEY, note TEXT);";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private sealed class FakeGoogleCalendarHandler : HttpMessageHandler
    {
        public bool SimulateGoneOnce { get; set; }
        public string UpdatedTitleForEvt1 { get; set; } = "Q4 Planning";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri?.PathAndQuery ?? string.Empty;
            if (uri.Contains("calendarList", StringComparison.Ordinal))
            {
                const string calJson = """
                    {
                      "items": [
                        { "id": "primary", "summary": "Work", "primary": true, "timeZone": "UTC" }
                      ]
                    }
                    """;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, calJson));
            }

            if (uri.Contains("syncToken=sync-token-1", StringComparison.Ordinal))
            {
                if (SimulateGoneOnce)
                {
                    SimulateGoneOnce = false;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Gone));
                }

                var unchangedJson = $$"""
                    {
                      "items": [
                        {
                          "id": "evt-1",
                          "summary": "{{UpdatedTitleForEvt1}}",
                          "status": "confirmed",
                          "recurringEventId": "series-weekly",
                          "start": { "dateTime": "2026-12-10T15:00:00Z" },
                          "end": { "dateTime": "2026-12-10T16:00:00Z" },
                          "organizer": { "email": "alice@example.com" },
                          "attendees": [{ "email": "alice@example.com", "displayName": "Alice", "organizer": true }]
                        }
                      ],
                      "nextSyncToken": "sync-token-1"
                    }
                    """;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, unchangedJson));
            }

            if (uri.Contains("pageToken=page-2", StringComparison.Ordinal))
            {
                var token = UpdatedTitleForEvt1 == "Q4 Planning" ? "sync-token-1" : "sync-token-2";
                var page2Json = $$"""
                    {
                      "items": [
                        {
                          "id": "evt-2",
                          "summary": "1:1 Check-in",
                          "status": "confirmed",
                          "start": { "dateTime": "2026-12-11T10:00:00Z" },
                          "end": { "dateTime": "2026-12-11T10:30:00Z" }
                        },
                        {
                          "id": "evt-cancelled",
                          "summary": "Skip Me",
                          "status": "cancelled"
                        }
                      ],
                      "nextSyncToken": "{{token}}"
                    }
                    """;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, page2Json));
            }

            var page1Json = $$"""
                {
                  "items": [
                    {
                      "id": "evt-1",
                      "summary": "{{UpdatedTitleForEvt1}}",
                      "status": "confirmed",
                      "recurringEventId": "series-weekly",
                      "start": { "dateTime": "2026-12-10T15:00:00Z" },
                      "end": { "dateTime": "2026-12-10T16:00:00Z" },
                      "organizer": { "email": "alice@example.com" },
                      "attendees": [{ "email": "alice@example.com", "displayName": "Alice", "organizer": true }]
                    }
                  ],
                  "nextPageToken": "page-2"
                }
                """;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, page1Json));
        }

        private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json)
            => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class RecordingMemory : IMemory
    {
        public List<MemoryDraft> Drafts { get; } = [];

        public Task<string> RememberAsync(MemoryDraft draft, CancellationToken ct = default)
        {
            Drafts.Add(draft);
            return Task.FromResult($"mem-{Drafts.Count}");
        }

        public Task<MemoryContext> GetContextAsync(string query, MemoryScope scope, int limit = 8, CancellationToken ct = default)
            => Task.FromResult(new MemoryContext([], [], [], string.Empty));
        public Task<string> RememberPreferenceAsync(string key, string title, string value, MemoryScope? scope = null, CancellationToken ct = default)
            => Task.FromResult("mem-pref");
        public Task<MemoryTurnPack> AssembleTurnPackAsync(string query, MemoryScope scope, int limit = 8, CancellationToken ct = default)
            => Task.FromResult(new MemoryTurnPack([], [], [], string.Empty));
        public Task<MemoryHit[]> SearchAsync(MemoryQuery query, CancellationToken ct = default)
            => Task.FromResult(Array.Empty<MemoryHit>());
        public Task<MemoryHit[]> ExpandNeighborsAsync(string memoryId, MemoryScope callerScope, int kHops = 2, CancellationToken ct = default)
            => Task.FromResult(Array.Empty<MemoryHit>());
        public Task<string?> ReadGroundedSourceAsync(string memoryId, MemoryScope callerScope, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
        public Task<bool> ForgetAsync(string memoryId, CancellationToken ct = default)
            => Task.FromResult(true);
        Task INeuron.Fire(Impulse<Signal> impulse) => Task.CompletedTask;
        IAsyncEnumerable<Impulse<Signal>> INeuron.Propagate(Impulse<Signal> impulse, CancellationToken ct) => AsyncEnumerable.Empty<Impulse<Signal>>();
        Task INeuron.Connect(SynapseEdge edge, CancellationToken ct) => Task.CompletedTask;
        Task INeuron.Disconnect(SynapseId synapseId, CancellationToken ct) => Task.CompletedTask;
        ValueTask<SynapseEdge[]> INeuron.Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
        Task INeuron.Reinforce(CauseId cause, Outcome outcome, CancellationToken ct) => Task.CompletedTask;
    }
}

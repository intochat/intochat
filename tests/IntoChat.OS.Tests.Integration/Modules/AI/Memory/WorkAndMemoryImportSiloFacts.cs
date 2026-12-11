using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Apps.Tests.Integration.Ino;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Flutter.Screens;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Integration.Modules.AI.Memory;

[Collection(nameof(InoSiloCollection))]
public sealed class WorkAndMemoryImportSiloFacts(InoSiloFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkItemGrain_DurableJournaling_MultiPageSqliteImport_LargeSqliteBounds_And_ScreenDirectoryInoRead_SucceedOnRealOrleansSilo()
    {
        var brain = fixture.NewBrain("silo-work-import");
        var brainId = new BrainId(brain);
        using var person = fixture.AsPerson(brain);

        // 1. Verify AttachmentDescriptor enforces 512 MiB for SQLite archives (e.g. 298 MB plaud.sqlite) and 25 MiB for regular files
        var largeSqlite = new AttachmentValidator.AttachmentDescriptor(
            AttachmentValidator.KindFile,
            AttachmentValidator.SqliteMediaType,
            298_369_024L);
        largeSqlite.EnsureValidStoredSize("plaud-298mb");

        var oversizedRegularFile = new AttachmentValidator.AttachmentDescriptor(
            AttachmentValidator.KindFile,
            "application/pdf",
            30_000_000L);
        Assert.Throws<ArgumentException>(() => oversizedRegularFile.EnsureValidStoredSize("oversized-pdf"));

        // 2. Exercise WorkNeuron -> WorkItemGrain (Orleans DurableGrain) + active-task retention when terminal history rotates
        var work = SiloNeurons.Get<IWork>(fixture.Services, new NeuronId(brainId, "ai.work", IWork.DefaultKey));
        var activePinned = await work.Begin("silo.test", "long-running-ask", "Pinned Active Ask", 100, "conversations/main", Ct);
        Assert.Equal("running", activePinned.Phase);

        var started = await work.Begin("silo.test", "job-1", "Silo DurableGrain Check", 5, "conversations/main", Ct);
        await work.Advance(started.WorkId, 2, cursor: 100, ct: Ct);
        var blocked = await work.Block(started.WorkId, new WorkBlockReason.UserInputBlock("Confirm?", ["yes", "no"]), resumeCursor: 100, ct: Ct);
        Assert.Equal("blocked", blocked.Phase);

        var resumed = await work.Unblock(started.WorkId, "yes", Ct);
        Assert.Equal("running", resumed.Phase);
        Assert.Equal(2, resumed.Done);
        Assert.Equal(100, resumed.Cursor);

        await work.PublishEvent(
            started.WorkId,
            new WorkEvent.ArtifactProduced(started.WorkId, "silo.test", "conversations/main", DateTimeOffset.UtcNow, "report", "memory://ok"),
            Ct);
        await work.Complete(started.WorkId, Ct);

        // Verify MergeRunCatalog never evicts active running/blocked work even after 140 terminal jobs finish
        var simulatedCatalog = new[] { activePinned };
        for (var i = 0; i < 140; i++)
        {
            var term = new WorkSnapshot($"term-{i}", "silo.test", $"k-{i}", "Done", "conversations/main", "completed", 1, 1, 0, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            simulatedCatalog = WorkNeuron.MergeRunCatalog(simulatedCatalog, term);
        }
        Assert.Contains(simulatedCatalog, r => r.WorkId == activePinned.WorkId && r.Phase == "running");

        var inspected = await work.Inspect(started.WorkId, Ct);
        Assert.NotNull(inspected);
        Assert.Equal("completed", inspected!.Phase);
        Assert.Equal(5, inspected.Done);

        // 3. Exercise multi-page (70 rows = 64 + 6 across 2 bounded ImportPage turns) SQLite import on the real Orleans silo
        var sqliteBytes = BuildMultiPageCalendarSqlite(70);
        var files = fixture.Services.GetRequiredService<FileAttachmentStore>();
        var validated = AttachmentValidator.ValidateUpload("calendar.sqlite", AttachmentValidator.SqliteMediaType, sqliteBytes);
        var saved = await files.SaveAsync(brainId, null, validated, sqliteBytes, null, Ct);
        var attachmentRef = new AttachmentRef(saved.Id, saved.Kind, saved.FileName, saved.MediaType, saved.SizeBytes, saved.Url);

        var conversation = SiloNeurons.Get<IConversation>(fixture.Services, new NeuronId(brainId, "conversation", "conversations/import-silo"));
        await conversation.PostUserMessage(
            "Import my calendar",
            [attachmentRef],
            clientMessageId: "msg-silo-cal-1",
            ct: Ct);

        var personalMemory = SiloNeurons.Get<IPersonalMemory>(fixture.Services, new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(25);
        WorkSnapshot? importWork = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var imports = await personalMemory.ListImports(Ct);
            importWork = imports.FirstOrDefault(w => w.Key == saved.Id);
            if (importWork is { Phase: "completed" or "failed" })
            {
                break;
            }
            await Task.Delay(100, Ct);
        }

        Assert.NotNull(importWork);
        Assert.Null(importWork!.Error);
        Assert.Equal("completed", importWork.Phase);
        Assert.Equal(70, importWork.Done);

        var entries = await personalMemory.ListEntries(kind: nameof(MemoryEntryKind.CalendarMeeting), take: 100, ct: Ct);
        Assert.Equal(70, entries.Length);
        Assert.Contains(entries, static e => e.Title.Contains("Silo Meeting #1", StringComparison.Ordinal));
        Assert.Contains(entries, static e => e.Title.Contains("Silo Meeting #70", StringComparison.Ordinal));

        // 4. Verify mid-flight cancellation via IWork.Cancel & IPersonalMemory.CancelImport on DurableGrain
        var cancellableRun = await work.Begin("ino/ino-memory-import", "att-cancel-1", "plaud.sqlite", 794, "conversations/import-silo", Ct);
        await work.Advance(cancellableRun.WorkId, 24, cursor: 24, ct: Ct);
        var cancelledSnap = await personalMemory.CancelImport("att-cancel-1", "Stopped by user", Ct);
        Assert.NotNull(cancelledSnap);
        Assert.Equal("cancelled", cancelledSnap!.Phase);
        var inspectedCancelled = await work.Inspect(cancellableRun.WorkId, Ct);
        Assert.NotNull(inspectedCancelled);
        Assert.Equal("cancelled", inspectedCancelled!.Phase);

        // 5. Verify heavy multi-page Cyrillic Plaud archive (40 recordings across 2 pages of 32, including a 40k-char Cyrillic transcript
        // exceeding 700 KB when JSON-escaped) imports cleanly under NeuronBinder's 1 MiB argument cap without polluting InstanceDirectory.
        var heavyPlaudBytes = BuildHeavyCyrillicPlaudSqlite(recordingCount: 40, segmentsPerRecording: 220, includeMaxCyrillicRecording: true);
        var plaudValidated = AttachmentValidator.ValidateUpload("plaud-heavy.sqlite", AttachmentValidator.SqliteMediaType, heavyPlaudBytes);
        var plaudSaved = await files.SaveAsync(brainId, null, plaudValidated, heavyPlaudBytes, null, Ct);
        var plaudRef = new AttachmentRef(plaudSaved.Id, plaudSaved.Kind, plaudSaved.FileName, plaudSaved.MediaType, plaudSaved.SizeBytes, plaudSaved.Url);

        await conversation.PostUserMessage(
            "Import heavy Plaud",
            [plaudRef],
            clientMessageId: "msg-silo-plaud-heavy",
            ct: Ct);

        var plaudDeadline = DateTimeOffset.UtcNow.AddSeconds(25);
        WorkSnapshot? plaudWork = null;
        while (DateTimeOffset.UtcNow < plaudDeadline)
        {
            var imports = await personalMemory.ListImports(Ct);
            plaudWork = imports.FirstOrDefault(w => w.Key == plaudSaved.Id);
            if (plaudWork is { Phase: "completed" or "failed" })
            {
                break;
            }
            await Task.Delay(100, Ct);
        }

        Assert.NotNull(plaudWork);
        Assert.Null(plaudWork!.Error);
        Assert.Equal("completed", plaudWork.Phase);
        Assert.Equal(40, plaudWork.Done);

        var oversizedEntry = await personalMemory.ReadEntry("plaud:heavy-rec-1", Ct);
        Assert.NotNull(oversizedEntry);
        Assert.NotEmpty(oversizedEntry!.Transcript);

        var instanceDirectory = fixture.Services.GetRequiredService<Orleans.IGrainFactory>()
            .GetGrain<DigitalBrain.Runtime.Orleans.IInstanceDirectory>(DigitalBrain.Runtime.Orleans.InstanceDirectoryKey.Of(brain, IMemoryEntry.Type));
        Assert.Empty(await instanceDirectory.List());

        // 6. Verify ScreenDirectoryNeuron.Read("ino") resolves cleanly without activating unhosted 'app.ino' or 'ino' screen grains
        var screenDir = SiloNeurons.Get<IScreenDirectory>(fixture.Services, new NeuronId(brainId, IScreenDirectory.TypeName, "main"));
        var inoSnap = await screenDir.Read("ino");
        Assert.Null(inoSnap);
    }

    private static byte[] BuildHeavyCyrillicPlaudSqlite(int recordingCount, int segmentsPerRecording, bool includeMaxCyrillicRecording = false)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"silo-plaud-{Guid.NewGuid():N}.sqlite");
        try
        {
            var start = DateTimeOffset.Parse("2026-12-10T14:00:00Z").ToUnixTimeMilliseconds();
            var cyrillicSentence = "Обсуждение архитектуры распределённой памяти, графа знаний RelateDB и векторного поиска Qdrant для продакшн импорта записей клиента.";
            using (var conn = new SqliteConnection($"Data Source={tempFile};Pooling=False"))
            {
                conn.Open();
                using var tx = conn.BeginTransaction();
                using (var create = conn.CreateCommand())
                {
                    create.Transaction = tx;
                    create.CommandText = """
                        CREATE TABLE recordings (file_id TEXT, name TEXT, start_at_ms INTEGER, primary_summary_md TEXT, transcript_text TEXT, outline_json TEXT);
                        CREATE TABLE transcript_segments (file_id TEXT, content_type TEXT, segment_index INTEGER, speaker TEXT, text TEXT);
                        """;
                    create.ExecuteNonQuery();
                }

                for (var r = 1; r <= recordingCount; r++)
                {
                    var segCount = includeMaxCyrillicRecording && r == 1 ? 350 : segmentsPerRecording;
                    using (var insRec = conn.CreateCommand())
                    {
                        insRec.Transaction = tx;
                        insRec.CommandText = "INSERT INTO recordings VALUES ($id, $name, $at, $sum, '', NULL);";
                        insRec.Parameters.AddWithValue("$id", $"heavy-rec-{r}");
                        insRec.Parameters.AddWithValue("$name", $"Совещание по архитектуре #{r}");
                        insRec.Parameters.AddWithValue("$at", start + (r * 600_000L));
                        insRec.Parameters.AddWithValue("$sum", includeMaxCyrillicRecording && r == 1
                            ? string.Concat(Enumerable.Repeat("Итоги совещания по архитектуре памяти и графа. ", 120))
                            : $"Итоги совещания #{r}: проверен импорт больших транскриптов.");
                        insRec.ExecuteNonQuery();
                    }

                    using var insSeg = conn.CreateCommand();
                    insSeg.Transaction = tx;
                    insSeg.CommandText = "INSERT INTO transcript_segments VALUES ($id, 'POLISHED_TRANSCRIPT', $idx, $spk, $txt);";
                    var pId = insSeg.Parameters.Add("$id", SqliteType.Text);
                    var pIdx = insSeg.Parameters.Add("$idx", SqliteType.Integer);
                    var pSpk = insSeg.Parameters.Add("$spk", SqliteType.Text);
                    var pTxt = insSeg.Parameters.Add("$txt", SqliteType.Text);
                    pId.Value = $"heavy-rec-{r}";
                    for (var s = 0; s < segCount; s++)
                    {
                        pIdx.Value = s;
                        pSpk.Value = (s % 2 == 0) ? "Спикер А" : "Спикер Б";
                        pTxt.Value = $"{cyrillicSentence} Сегмент #{s}.";
                        insSeg.ExecuteNonQuery();
                    }
                }

                tx.Commit();
            }

            return File.ReadAllBytes(tempFile);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private static byte[] BuildMultiPageCalendarSqlite(int count)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"silo-cal-{Guid.NewGuid():N}.sqlite");
        try
        {
            var start = DateTimeOffset.Parse("2026-12-10T10:00:00Z").ToUnixTimeMilliseconds();
            using (var conn = new SqliteConnection($"Data Source={tempFile};Pooling=False"))
            {
                conn.Open();
                using var tx = conn.BeginTransaction();
                using (var create = conn.CreateCommand())
                {
                    create.Transaction = tx;
                    create.CommandText = "CREATE TABLE events (event_ref TEXT, event_id TEXT, title TEXT, description TEXT, start_ms INTEGER, end_ms INTEGER, attendees_emails TEXT, location TEXT);";
                    create.ExecuteNonQuery();
                }

                for (var i = 1; i <= count; i++)
                {
                    using var insert = conn.CreateCommand();
                    insert.Transaction = tx;
                    var t = start + (i * 3_600_000L);
                    insert.CommandText = $"INSERT INTO events VALUES ('silo-ev-{i}', 'e{i}', 'Silo Meeting #{i}', 'Verify bounded page pump #{i}', {t}, {t + 1_800_000L}, 'alice@example.com', 'Zoom');";
                    insert.ExecuteNonQuery();
                }

                tx.Commit();
            }

            return File.ReadAllBytes(tempFile);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}

using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Universal SQLite export importer + recall helper orchestrated by the <c>sqlite-importer.cs</c> behavior script.
/// Writes structured entities/relations to <see cref="IRelateGraph"/> and vectors/payloads to <see cref="IQdrant"/>.
/// </summary>
public static class SqliteImportOrchestrator
{
    public const int DefaultVectorSize = 128;

    public static async Task<SqliteImportCompleted> ImportAsync(
        IRelateGraph relate,
        IQdrant qdrant,
        SqliteImportRequested request,
        Func<string, float[]>? embed = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(relate);
        ArgumentNullException.ThrowIfNull(qdrant);
        ArgumentNullException.ThrowIfNull(request);

        var embedder = embed ?? HashEmbed;
        var vectorSize = embedder("probe").Length;
        await qdrant.EnsureCollectionAsync(request.Collection, vectorSize, ct);

        var graphNodes = 0;
        var points = new List<QdrantPoint>();

        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = request.SqlitePath,
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString();

        await using var conn = new SqliteConnection(cs);
        await conn.OpenAsync(ct);

        var tables = await ListTablesAsync(conn, ct);

        if (tables.Contains("events", StringComparer.OrdinalIgnoreCase))
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, title, description, start_at, attendees FROM events";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var id = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetString(0);
                var title = reader.IsDBNull(1) ? "Untitled event" : reader.GetString(1);
                var desc = reader.IsDBNull(2) ? "" : reader.GetString(2);
                var startAt = reader.IsDBNull(3) ? "" : reader.GetString(3);
                var attendees = reader.IsDBNull(4) ? "" : reader.GetString(4);

                await relate.UpsertNodeAsync("Meeting", "id", id, new Dictionary<string, object?>
                {
                    ["title"] = title,
                    ["occurredAt"] = startAt,
                    ["brainId"] = request.BrainId,
                }, ct);
                graphNodes++;

                foreach (var person in attendees.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    await relate.UpsertRelationshipAsync("Person", "name", person, "ATTENDED", "Meeting", "id", id, ct: ct);
                    graphNodes++;
                }

                var text = $"{title}. {desc}. Attendees: {attendees}".Trim();
                points.Add(new QdrantPoint(
                    DeterministicGuid($"{request.BrainId}:calendar:{id}"),
                    embedder(text),
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["brainId"] = request.BrainId,
                        ["source"] = "calendar",
                        ["externalId"] = id,
                        ["title"] = title,
                        ["text"] = text,
                        ["occurredAt"] = startAt,
                        ["attendees"] = attendees,
                    }));
            }
        }

        if (tables.Contains("recordings", StringComparer.OrdinalIgnoreCase))
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, title, transcript, recorded_at, speaker FROM recordings";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var id = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetString(0);
                var title = reader.IsDBNull(1) ? "Untitled recording" : reader.GetString(1);
                var transcript = reader.IsDBNull(2) ? "" : reader.GetString(2);
                var recordedAt = reader.IsDBNull(3) ? "" : reader.GetString(3);
                var speaker = reader.IsDBNull(4) ? "" : reader.GetString(4);

                await relate.UpsertNodeAsync("Recording", "id", id, new Dictionary<string, object?>
                {
                    ["title"] = title,
                    ["occurredAt"] = recordedAt,
                    ["brainId"] = request.BrainId,
                }, ct);
                graphNodes++;

                if (!string.IsNullOrWhiteSpace(speaker))
                {
                    await relate.UpsertRelationshipAsync("Person", "name", speaker, "SPOKE_IN", "Recording", "id", id, ct: ct);
                    graphNodes++;
                }

                var text = $"{title}. {speaker}: {transcript}".Trim();
                points.Add(new QdrantPoint(
                    DeterministicGuid($"{request.BrainId}:plaud:{id}"),
                    embedder(text),
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["brainId"] = request.BrainId,
                        ["source"] = "plaud",
                        ["externalId"] = id,
                        ["title"] = title,
                        ["text"] = text,
                        ["occurredAt"] = recordedAt,
                        ["speaker"] = speaker,
                    }));
            }
        }

        if (points.Count > 0)
        {
            await qdrant.UpsertAsync(request.Collection, [.. points], ct);
        }

        return new SqliteImportCompleted(request.BrainId, request.SourceKind, request.SqlitePath, graphNodes, points.Count);
    }

    public static Task<QdrantHit[]> RecallAsync(
        IQdrant qdrant,
        string brainId,
        string question,
        string collection = "brain_memory",
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        int limit = 5,
        Func<string, float[]>? embed = null,
        CancellationToken ct = default)
    {
        var embedder = embed ?? HashEmbed;
        var vector = embedder(question);
        return qdrant.SearchAsync(collection, vector, new QdrantFilter(BrainId: brainId, From: from, To: to), limit, ct);
    }

    /// <summary>Deterministic feature-hashed bag-of-tokens embedding for zero-key tests and offline fallback.</summary>
    public static float[] HashEmbed(string text)
    {
        var vec = new float[DefaultVectorSize];
        if (string.IsNullOrWhiteSpace(text)) { return vec; }
        foreach (var token in text.ToLowerInvariant().Split([' ', '\t', '\r', '\n', '.', ',', ';', ':', '?', '!', '-', '_', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length < 2) { continue; }
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            var bucket = BitConverter.ToUInt32(hash, 0) % DefaultVectorSize;
            vec[bucket] += 1f;
        }
        var norm = (float)Math.Sqrt(vec.Sum(static x => (double)x * x));
        if (norm > 0f)
        {
            for (var i = 0; i < vec.Length; i++) { vec[i] /= norm; }
        }
        return vec;
    }

    public static Guid DeterministicGuid(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        return new Guid(bytes);
    }

    private static async Task<HashSet<string>> ListTablesAsync(SqliteConnection conn, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(0)) { set.Add(reader.GetString(0)); }
        }
        return set;
    }
}

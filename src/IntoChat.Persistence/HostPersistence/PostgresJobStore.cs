using DigitalBrain;
using IntoChat.Jobs;
using Npgsql;

namespace IntoChat.Host.Persistence;

public sealed class PostgresJobStore(NpgsqlDataSource dataSource) : IJobStore
{
    public async Task UpsertAsync(BrainId brain, Job job, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO jobs (brain_id, job_id, owner, title, status, done_steps, total_steps, started_at, summary, prompt, error, finished_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
            ON CONFLICT (brain_id, job_id)
            DO UPDATE SET
                owner = EXCLUDED.owner,
                title = EXCLUDED.title,
                status = EXCLUDED.status,
                done_steps = EXCLUDED.done_steps,
                total_steps = EXCLUDED.total_steps,
                summary = EXCLUDED.summary,
                prompt = EXCLUDED.prompt,
                error = EXCLUDED.error,
                finished_at = EXCLUDED.finished_at
            """);
        _ = cmd.Parameters.AddWithValue(brain.Value);
        _ = cmd.Parameters.AddWithValue(job.Id);
        _ = cmd.Parameters.AddWithValue(job.Owner);
        _ = cmd.Parameters.AddWithValue(job.Title);
        _ = cmd.Parameters.AddWithValue((short)job.Status);
        _ = cmd.Parameters.AddWithValue(job.DoneSteps);
        _ = cmd.Parameters.AddWithValue(job.TotalSteps);
        _ = cmd.Parameters.AddWithValue(job.StartedAt);
        _ = cmd.Parameters.AddWithValue((object?)job.Summary ?? DBNull.Value);
        _ = cmd.Parameters.AddWithValue((object?)job.Prompt ?? DBNull.Value);
        _ = cmd.Parameters.AddWithValue((object?)job.Error ?? DBNull.Value);
        _ = cmd.Parameters.AddWithValue((object?)job.FinishedAt ?? DBNull.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<Job?> GetAsync(BrainId brain, string id, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT job_id, owner, title, status, done_steps, total_steps, started_at, summary, prompt, error, finished_at
            FROM jobs
            WHERE brain_id = $1 AND job_id = $2
            """);
        _ = cmd.Parameters.AddWithValue(brain.Value);
        _ = cmd.Parameters.AddWithValue(id);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadJob(reader) : null;
    }

    public async Task<Job[]> ListAsync(BrainId brain, bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT job_id, owner, title, status, done_steps, total_steps, started_at, summary, prompt, error, finished_at
            FROM jobs
            WHERE brain_id = $1
              AND ($2 OR status IN (0, 1))
              AND ($3::text IS NULL OR owner ILIKE '%' || $3 || '%')
            ORDER BY started_at DESC
            LIMIT 64
            """);
        _ = cmd.Parameters.AddWithValue(brain.Value);
        _ = cmd.Parameters.AddWithValue(includeRecentTerminal);
        _ = cmd.Parameters.AddWithValue(string.IsNullOrWhiteSpace(owner) ? DBNull.Value : owner.Trim());
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Job> results = [];
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            results.Add(ReadJob(reader));
        }

        return [.. results];
    }

    private static Job ReadJob(NpgsqlDataReader r) => new(
        r.GetString(0),
        r.GetString(1),
        r.GetString(2),
        (JobStatus)r.GetInt16(3),
        r.GetInt32(4),
        r.GetInt32(5),
        r.GetFieldValue<DateTimeOffset>(6),
        r.IsDBNull(7) ? null : r.GetString(7),
        r.IsDBNull(8) ? null : r.GetString(8),
        r.IsDBNull(9) ? null : r.GetString(9),
        r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10));
}

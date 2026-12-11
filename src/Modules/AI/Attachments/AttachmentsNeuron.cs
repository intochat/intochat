using DigitalBrain.Neurons;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.AI.Attachments;

[Neuron("ai.attachments")]
internal sealed class AttachmentsNeuron(FileAttachmentStore files) : Neuron, IAttachments
{
    public async Task<string[]> Tables(string attachmentId, CancellationToken ct = default)
    {
        var rows = await Query(
            attachmentId,
            "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name",
            [],
            IAttachments.MaxRows,
            ct).ConfigureAwait(true);
        return [.. rows.Select(static r => r[0]).Where(static n => !string.IsNullOrWhiteSpace(n)).Select(static n => n!)];
    }

    public async Task<string[]> Columns(string attachmentId, string table, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var trimmed = table.Trim();
        if (!trimmed.All(static ch => char.IsLetterOrDigit(ch) || ch == '_'))
        {
            throw new ArgumentException($"Invalid SQLite table identifier '{table}'.", nameof(table));
        }

        var rows = await Query(
            attachmentId,
            $"SELECT name FROM pragma_table_info('{trimmed}')",
            [],
            256,
            ct).ConfigureAwait(true);
        return [.. rows.Select(static r => r[0]).Where(static n => !string.IsNullOrWhiteSpace(n)).Select(static n => n!)];
    }

    public async Task<string?[][]> Query(string attachmentId, string sql, string?[] parameters, int maxRows, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        if (maxRows is < 1 or > IAttachments.MaxRows) { throw new ArgumentOutOfRangeException(nameof(maxRows)); }
        var trimmed = sql.Trim().TrimEnd(';');
        if (trimmed.Contains(';', StringComparison.Ordinal)
            || !(trimmed.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("WITH ", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Only a single SELECT statement is allowed.", nameof(sql));
        }

        var meta = await files.TryReadMetadataAsync(Id.Brain, attachmentId, ct).ConfigureAwait(true);
        if (meta is null || !AttachmentValidator.IsSqliteMediaType(meta.MediaType)
            || await files.TryResolveBlobPathAsync(Id.Brain, attachmentId, ct).ConfigureAwait(true) is not { } path)
        {
            throw new ArgumentException($"Attachment '{attachmentId}' is not a SQLite attachment of this brain.", nameof(attachmentId));
        }

        // Mode=ReadOnly is the enforcement boundary: the attachment can never be modified.
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync(ct).ConfigureAwait(true);
        await using var command = connection.CreateCommand();
        command.CommandText = trimmed;
        command.CommandTimeout = 30;
        for (var i = 0; i < (parameters ?? []).Length; i++)
        {
            command.Parameters.AddWithValue($"@p{i}", (object?)parameters![i] ?? DBNull.Value);
        }

        var rows = new List<string?[]>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(true);
        while (rows.Count < maxRows && await reader.ReadAsync(ct).ConfigureAwait(true))
        {
            var row = new string?[reader.FieldCount];
            for (var c = 0; c < row.Length; c++)
            {
                row[c] = reader.IsDBNull(c) ? null : Convert.ToString(reader.GetValue(c), System.Globalization.CultureInfo.InvariantCulture);
            }
            rows.Add(row);
        }

        return [.. rows];
    }
}

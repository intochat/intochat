using System.Globalization;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Persistence;
using Npgsql;

namespace IntoChat.OS.Host.Persistence;

public sealed class PostgresBrainPersistenceStore(NpgsqlDataSource dataSource) : IBrainPersistenceStore
{
    public async ValueTask UpsertNeuronAsync(BrainId brainId, PersistedNeuronRecord neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        await using var cmd = dataSource.CreateCommand(
            """
            INSERT INTO digitalbrain_neurons (brain_id, neuron_id, threshold_override, updated_at)
            VALUES ($1, $2, $3, now())
            ON CONFLICT (brain_id, neuron_id)
            DO UPDATE SET threshold_override = EXCLUDED.threshold_override, updated_at = now();
            """);
        _ = cmd.Parameters.AddWithValue(brainId.Value);
        _ = cmd.Parameters.AddWithValue(neuron.Id.ToString());
        _ = cmd.Parameters.AddWithValue(neuron.ThresholdOverride.HasValue ? neuron.ThresholdOverride.Value : DBNull.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct);
    }

    public async ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            "DELETE FROM digitalbrain_neurons WHERE brain_id = $1 AND neuron_id = $2;");
        _ = cmd.Parameters.AddWithValue(brainId.Value);
        _ = cmd.Parameters.AddWithValue(neuronId.ToString());
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async ValueTask<IReadOnlyList<PersistedNeuronRecord>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            "SELECT neuron_id, threshold_override FROM digitalbrain_neurons WHERE brain_id = $1 ORDER BY neuron_id;");
        _ = cmd.Parameters.AddWithValue(brainId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        List<PersistedNeuronRecord> records = [];
        while (await reader.ReadAsync(ct))
        {
            var id = NeuronId.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            float? threshold = await reader.IsDBNullAsync(1, ct) ? null : reader.GetFloat(1);
            records.Add(new PersistedNeuronRecord(id, threshold));
        }

        return records;
    }

    public async ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var cmd = dataSource.CreateCommand(
            """
            INSERT INTO digitalbrain_synapses (brain_id, synapse_id, type_name, synapse_utf8, updated_at)
            VALUES ($1, $2, $3, $4, now())
            ON CONFLICT (brain_id, synapse_id)
            DO UPDATE SET type_name = EXCLUDED.type_name, synapse_utf8 = EXCLUDED.synapse_utf8, updated_at = now();
            """);
        _ = cmd.Parameters.AddWithValue(brainId.Value);
        _ = cmd.Parameters.AddWithValue(record.Id.Value);
        _ = cmd.Parameters.AddWithValue(record.TypeName);
        _ = cmd.Parameters.AddWithValue(record.SynapseUtf8);
        _ = await cmd.ExecuteNonQueryAsync(ct);
    }

    public async ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            "DELETE FROM digitalbrain_synapses WHERE brain_id = $1 AND synapse_id = $2;");
        _ = cmd.Parameters.AddWithValue(brainId.Value);
        _ = cmd.Parameters.AddWithValue(synapseId.Value);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            "SELECT synapse_id, type_name, synapse_utf8 FROM digitalbrain_synapses WHERE brain_id = $1 ORDER BY synapse_id;");
        _ = cmd.Parameters.AddWithValue(brainId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        List<PersistedSynapseRecord> records = [];
        while (await reader.ReadAsync(ct))
        {
            var id = new SynapseId(reader.GetString(0));
            var typeName = reader.GetString(1);
            var bytes = reader.GetFieldValue<byte[]>(2);
            records.Add(new PersistedSynapseRecord(id, typeName, bytes));
        }

        return records;
    }

    public async ValueTask CommitStreamCursorAsync(
        string topicKey,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            """
            INSERT INTO digitalbrain_stream_cursors (topic_key, subscription_id, cursor_value, updated_at)
            VALUES ($1, $2, $3, now())
            ON CONFLICT (topic_key, subscription_id)
            DO UPDATE SET cursor_value = GREATEST(digitalbrain_stream_cursors.cursor_value, EXCLUDED.cursor_value), updated_at = now();
            """);
        _ = cmd.Parameters.AddWithValue(topicKey);
        _ = cmd.Parameters.AddWithValue(subscriptionId);
        _ = cmd.Parameters.AddWithValue(cursor);
        _ = await cmd.ExecuteNonQueryAsync(ct);
    }

    public async ValueTask<long?> GetStreamCursorAsync(
        string topicKey,
        string subscriptionId,
        CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            "SELECT cursor_value FROM digitalbrain_stream_cursors WHERE topic_key = $1 AND subscription_id = $2;");
        _ = cmd.Parameters.AddWithValue(topicKey);
        _ = cmd.Parameters.AddWithValue(subscriptionId);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is long value ? value : null;
    }
}

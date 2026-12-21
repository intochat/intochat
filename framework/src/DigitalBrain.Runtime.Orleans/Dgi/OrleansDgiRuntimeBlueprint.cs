using DigitalBrain.Dgi;
using DigitalBrain.Runtime;

namespace DigitalBrain.Runtime.Orleans.Dgi;

public interface IOrleansBrainFieldGrain : IGrainWithStringKey
{
    Task MountSynapsesAsync(PortableSynapseGraph graph, AuthorityRing ring);

    Task UnmountSynapsesAsync(string packId);

    Task<PortableSynapseGraph> ExportSynapsesAsync(SynapseExportQuery? query);

    Task RecordOutcomeValenceAsync(string traceId, float valence);
}

public static class PostgresDgiSchemaV1
{
    public const string CreateFourTableAppendOnlySchemaSql = """
        CREATE TABLE IF NOT EXISTS dgi_neuron_states (
            neuron_id       TEXT PRIMARY KEY,
            brain_id        TEXT NOT NULL,
            state_json      JSONB NOT NULL,
            etag            TEXT NOT NULL,
            updated_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );

        CREATE TABLE IF NOT EXISTS dgi_signal_wal (
            brain_id        TEXT NOT NULL,
            sequence        BIGINT NOT NULL,
            signal_id       TEXT NOT NULL,
            trace_id        TEXT NOT NULL,
            signal_name     TEXT NOT NULL,
            publisher_id    TEXT NOT NULL,
            ring            SMALLINT NOT NULL,
            valence         REAL NOT NULL,
            envelope_json   JSONB NOT NULL,
            created_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
            PRIMARY KEY (brain_id, sequence)
        );

        CREATE INDEX IF NOT EXISTS ix_dgi_signal_wal_topic
            ON dgi_signal_wal (brain_id, signal_name, sequence);

        CREATE TABLE IF NOT EXISTS dgi_synapse_topology (
            brain_id        TEXT NOT NULL,
            synapse_id      TEXT NOT NULL,
            pack_id         TEXT NULL,
            ring            SMALLINT NOT NULL,
            polarity        SMALLINT NOT NULL,
            base_weight     REAL NOT NULL,
            delta_weight    REAL NOT NULL,
            synapse_json    JSONB NOT NULL,
            updated_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
            PRIMARY KEY (brain_id, synapse_id)
        );

        CREATE TABLE IF NOT EXISTS dgi_stream_cursors (
            subscription_id TEXT PRIMARY KEY,
            brain_id        TEXT NOT NULL,
            topic_key       TEXT NOT NULL,
            last_sequence   BIGINT NOT NULL,
            updated_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """;
}

public sealed class OrleansPersistentStreamRoutingPolicy
{
    public const string DurableStreamProviderName = "DgiPersistentStreams";
    public const string EphemeralBroadcastProviderName = "DgiEphemeralBroadcast";

    public static (string ProviderName, string StreamNamespace, string StreamKey) MapTopic(
        StreamTopicKey topic,
        bool isEphemeral)
    {
        var provider = isEphemeral ? EphemeralBroadcastProviderName : DurableStreamProviderName;
        var streamNs = $"dgi.signal.{topic.SignalName}";
        var streamKey = string.IsNullOrWhiteSpace(topic.SourceKey)
            ? topic.Brain.Value
            : $"{topic.Brain.Value}/{topic.SourceKey}";
        return (provider, streamNs, streamKey);
    }
}

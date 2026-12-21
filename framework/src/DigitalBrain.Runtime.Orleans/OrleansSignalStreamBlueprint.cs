using DigitalBrain.Streams;
using DigitalBrain.Synapses;

namespace DigitalBrain.Runtime.Orleans;

public interface IBrainTopologyGrain : IGrainWithStringKey
{
    Task MountKnowledgeGraphAsync(KnowledgeGraphPackage package, AuthorityRing ring);

    Task UnmountKnowledgeGraphAsync(string knowledgePackId);

    Task<KnowledgeGraphPackage> ExportKnowledgeGraphAsync(KnowledgeExportQuery? query);

    Task RecordVerificationOutcomeAsync(string correlationTraceId, OutcomeValence outcome);
}

public static class OrleansSignalStreamRoutingPolicy
{
    public const string PersistentStreamProviderName = "DigitalBrainPersistentStreams";
    public const string EphemeralBroadcastProviderName = "DigitalBrainEphemeralBroadcast";

    public static (string ProviderName, string StreamNamespace, string StreamKey) ResolveRoute(
        SignalStreamTopic topic,
        bool isEphemeralSignal)
    {
        var provider = isEphemeralSignal ? EphemeralBroadcastProviderName : PersistentStreamProviderName;
        var streamNamespace = $"digitalbrain.signals.{topic.SignalTypeName}";
        return (provider, streamNamespace, topic.Brain.Value);
    }
}

public static class PostgresBrainPersistenceSchema
{
    public const string FourTableAppendOnlyDdl = """
        CREATE TABLE IF NOT EXISTS brain_neuron_states (
            neuron_id       TEXT PRIMARY KEY,
            brain_id        TEXT NOT NULL,
            state_json      JSONB NOT NULL,
            etag            TEXT NOT NULL,
            updated_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );

        CREATE TABLE IF NOT EXISTS brain_signal_wal (
            brain_id             TEXT NOT NULL,
            sequence             BIGINT NOT NULL,
            signal_id            TEXT NOT NULL,
            correlation_trace_id TEXT NOT NULL,
            signal_type_name     TEXT NOT NULL,
            publisher_id         TEXT NOT NULL,
            authority_ring       SMALLINT NOT NULL,
            outcome_valence      REAL NOT NULL,
            envelope_json        JSONB NOT NULL,
            created_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
            PRIMARY KEY (brain_id, sequence)
        );

        CREATE INDEX IF NOT EXISTS ix_brain_signal_wal_topic
            ON brain_signal_wal (brain_id, signal_type_name, sequence);

        CREATE TABLE IF NOT EXISTS brain_synapse_topology (
            brain_id           TEXT NOT NULL,
            synapse_id         TEXT NOT NULL,
            knowledge_pack_id  TEXT NULL,
            authority_ring     SMALLINT NOT NULL,
            base_weight        REAL NOT NULL,
            learned_delta      REAL NOT NULL,
            descriptor_json    JSONB NOT NULL,
            updated_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
            PRIMARY KEY (brain_id, synapse_id)
        );

        CREATE TABLE IF NOT EXISTS brain_stream_cursors (
            subscription_id TEXT PRIMARY KEY,
            brain_id        TEXT NOT NULL,
            topic_key       TEXT NOT NULL,
            last_sequence   BIGINT NOT NULL,
            updated_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """;
}

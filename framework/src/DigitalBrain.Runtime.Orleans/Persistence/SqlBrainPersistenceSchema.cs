namespace DigitalBrain.Runtime.Orleans.Persistence;

public static class SqlBrainPersistenceSchema
{
    public const string SqliteWalDdl = """
        PRAGMA journal_mode = WAL;
        PRAGMA synchronous = NORMAL;

        CREATE TABLE IF NOT EXISTS brain_neuron_state (
            neuron_id TEXT PRIMARY KEY,
            payload BLOB NOT NULL,
            etag TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS brain_signal_wal (
            brain_id TEXT NOT NULL,
            signal_type TEXT NOT NULL,
            sequence INTEGER NOT NULL,
            envelope_utf8 BLOB NOT NULL,
            occurred_at TEXT NOT NULL,
            PRIMARY KEY (brain_id, signal_type, sequence)
        );

        CREATE TABLE IF NOT EXISTS brain_synapses (
            brain_id TEXT NOT NULL,
            synapse_id TEXT NOT NULL,
            pack_id TEXT NULL,
            synapse_utf8 BLOB NOT NULL,
            learned_delta REAL NOT NULL DEFAULT 0.0,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (brain_id, synapse_id)
        );

        CREATE INDEX IF NOT EXISTS ix_brain_synapses_pack
            ON brain_synapses (brain_id, pack_id);

        CREATE TABLE IF NOT EXISTS brain_stream_cursors (
            brain_id TEXT NOT NULL,
            signal_type TEXT NOT NULL,
            subscription_id TEXT NOT NULL,
            cursor_sequence INTEGER NOT NULL,
            PRIMARY KEY (brain_id, signal_type, subscription_id)
        );
        """;

    public const string PostgresDdl = """
        CREATE TABLE IF NOT EXISTS brain_neuron_state (
            neuron_id TEXT PRIMARY KEY,
            payload BYTEA NOT NULL,
            etag TEXT NOT NULL,
            updated_at TIMESTAMPTZ NOT NULL
        );

        CREATE TABLE IF NOT EXISTS brain_signal_wal (
            brain_id TEXT NOT NULL,
            signal_type TEXT NOT NULL,
            sequence BIGINT NOT NULL,
            envelope_utf8 BYTEA NOT NULL,
            occurred_at TIMESTAMPTZ NOT NULL,
            PRIMARY KEY (brain_id, signal_type, sequence)
        );

        CREATE TABLE IF NOT EXISTS brain_synapses (
            brain_id TEXT NOT NULL,
            synapse_id TEXT NOT NULL,
            pack_id TEXT NULL,
            synapse_utf8 BYTEA NOT NULL,
            learned_delta REAL NOT NULL DEFAULT 0.0,
            updated_at TIMESTAMPTZ NOT NULL,
            PRIMARY KEY (brain_id, synapse_id)
        );

        CREATE INDEX IF NOT EXISTS ix_brain_synapses_pack
            ON brain_synapses (brain_id, pack_id);

        CREATE TABLE IF NOT EXISTS brain_stream_cursors (
            brain_id TEXT NOT NULL,
            signal_type TEXT NOT NULL,
            subscription_id TEXT NOT NULL,
            cursor_sequence BIGINT NOT NULL,
            PRIMARY KEY (brain_id, signal_type, subscription_id)
        );

        CREATE OR REPLACE FUNCTION notify_brain_signal_wal() RETURNS trigger AS $$
        BEGIN
            PERFORM pg_notify('brain_signal_wal', NEW.brain_id || ':' || NEW.signal_type || ':' || NEW.sequence);
            RETURN NEW;
        END;
        $$ LANGUAGE plpgsql;

        DROP TRIGGER IF EXISTS trg_notify_brain_signal_wal ON brain_signal_wal;
        CREATE TRIGGER trg_notify_brain_signal_wal
            AFTER INSERT ON brain_signal_wal
            FOR EACH ROW EXECUTE FUNCTION notify_brain_signal_wal();
        """;
}

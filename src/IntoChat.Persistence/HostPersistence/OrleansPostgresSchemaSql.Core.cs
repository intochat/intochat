namespace IntoChat.Host.Persistence;

internal static partial class OrleansPostgresSchemaSql
{
    internal const string CoreTablesDdl = """
        CREATE TABLE IF NOT EXISTS OrleansQuery
        (
            QueryKey varchar(64) NOT NULL,
            QueryText varchar(8000) NOT NULL,
            CONSTRAINT OrleansQuery_Key PRIMARY KEY (QueryKey)
        );

        CREATE TABLE IF NOT EXISTS OrleansMembershipVersionTable
        (
            DeploymentId varchar(150) NOT NULL,
            Timestamp timestamptz(3) NOT NULL DEFAULT now(),
            Version integer NOT NULL DEFAULT 0,
            CONSTRAINT PK_OrleansMembershipVersionTable_DeploymentId PRIMARY KEY (DeploymentId)
        );

        CREATE TABLE IF NOT EXISTS OrleansMembershipTable
        (
            DeploymentId varchar(150) NOT NULL,
            Address varchar(45) NOT NULL,
            Port integer NOT NULL,
            Generation integer NOT NULL,
            SiloName varchar(150) NOT NULL,
            HostName varchar(150) NOT NULL,
            Status integer NOT NULL,
            ProxyPort integer NULL,
            SuspectTimes varchar(8000) NULL,
            StartTime timestamptz(3) NOT NULL,
            IAmAliveTime timestamptz(3) NOT NULL,
            CONSTRAINT PK_MembershipTable_DeploymentId PRIMARY KEY (DeploymentId, Address, Port, Generation),
            CONSTRAINT FK_MembershipTable_MembershipVersionTable_DeploymentId FOREIGN KEY (DeploymentId) REFERENCES OrleansMembershipVersionTable (DeploymentId)
        );

        CREATE TABLE IF NOT EXISTS OrleansStorage
        (
            GrainIdHash integer NOT NULL,
            GrainIdN0 bigint NOT NULL,
            GrainIdN1 bigint NOT NULL,
            GrainTypeHash integer NOT NULL,
            GrainTypeString varchar(512) NOT NULL,
            GrainIdExtensionString varchar(512) NULL,
            ServiceId varchar(150) NOT NULL,
            PayloadBinary bytea NULL,
            ModifiedOn timestamptz(3) NOT NULL,
            Version integer NULL
        );

        CREATE INDEX IF NOT EXISTS IX_OrleansStorage ON OrleansStorage USING HASH (GrainIdHash);

        CREATE TABLE IF NOT EXISTS OrleansRemindersTable
        (
            ServiceId varchar(150) NOT NULL,
            GrainId varchar(150) NOT NULL,
            ReminderName varchar(150) NOT NULL,
            StartTime timestamptz(3) NOT NULL,
            Period bigint NOT NULL,
            GrainHash integer NOT NULL,
            Version integer NOT NULL,
            CONSTRAINT PK_RemindersTable_ServiceId_GrainId_ReminderName PRIMARY KEY (ServiceId, GrainId, ReminderName)
        );

        CREATE TABLE IF NOT EXISTS digitalbrain_neurons
        (
            brain_id text NOT NULL,
            neuron_id text NOT NULL,
            threshold_override real NULL,
            updated_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT pk_digitalbrain_neurons PRIMARY KEY (brain_id, neuron_id)
        );

        CREATE TABLE IF NOT EXISTS digitalbrain_synapses
        (
            brain_id text NOT NULL,
            synapse_id text NOT NULL,
            type_name text NOT NULL,
            synapse_utf8 bytea NOT NULL,
            updated_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT pk_digitalbrain_synapses PRIMARY KEY (brain_id, synapse_id)
        );

        CREATE TABLE IF NOT EXISTS digitalbrain_stream_cursors
        (
            topic_key text NOT NULL,
            subscription_id text NOT NULL,
            cursor_value bigint NOT NULL,
            updated_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT pk_digitalbrain_stream_cursors PRIMARY KEY (topic_key, subscription_id)
        );

        CREATE TABLE IF NOT EXISTS resource_grants
        (
            owner_brain_id text NOT NULL,
            resource_id text NOT NULL,
            grantee_id text NOT NULL,
            role smallint NOT NULL,
            granted_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT pk_resource_grants PRIMARY KEY (owner_brain_id, resource_id, grantee_id)
        );

        CREATE INDEX IF NOT EXISTS ix_resource_grants_grantee ON resource_grants (owner_brain_id, grantee_id);

        CREATE TABLE IF NOT EXISTS intochat_schema_migrations
        (
            version integer NOT NULL,
            name text NOT NULL,
            applied_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT pk_intochat_schema_migrations PRIMARY KEY (version)
        );

        CREATE TABLE IF NOT EXISTS delta_envelopes
        (
            brain_id text NOT NULL,
            seq bigserial NOT NULL,
            envelope_id text NOT NULL,
            payload bytea NOT NULL,
            created_unix_ms bigint NOT NULL,
            CONSTRAINT pk_delta_envelopes PRIMARY KEY (brain_id, seq)
        );

        CREATE TABLE IF NOT EXISTS jobs
        (
            brain_id text NOT NULL,
            job_id text NOT NULL,
            owner text NOT NULL,
            title text NOT NULL,
            status smallint NOT NULL,
            done_steps integer NOT NULL,
            total_steps integer NOT NULL,
            started_at timestamptz NOT NULL,
            summary text NULL,
            prompt text NULL,
            error text NULL,
            finished_at timestamptz NULL,
            CONSTRAINT pk_jobs PRIMARY KEY (brain_id, job_id)
        );

        CREATE INDEX IF NOT EXISTS ix_jobs_brain_started ON jobs (brain_id, started_at DESC);

        CREATE TABLE IF NOT EXISTS brain_vectors
        (
            brain_id text NOT NULL,
            collection text NOT NULL,
            entry_id text NOT NULL,
            kind text NOT NULL,
            title text NOT NULL DEFAULT '',
            body_text text NOT NULL DEFAULT '',
            body_tsv tsvector NOT NULL,
            embedding real[] NOT NULL DEFAULT '{}',
            occurred_at_ms bigint NOT NULL DEFAULT 0,
            metadata_json text NULL,
            inhibited_at_ms bigint NULL,
            CONSTRAINT pk_brain_vectors PRIMARY KEY (brain_id, collection, entry_id)
        );

        CREATE INDEX IF NOT EXISTS ix_brain_vectors_tsv ON brain_vectors USING GIN (body_tsv);
        CREATE INDEX IF NOT EXISTS ix_brain_vectors_brain_active ON brain_vectors (brain_id, collection) WHERE inhibited_at_ms IS NULL;

        CREATE TABLE IF NOT EXISTS brain_graph_csr
        (
            brain_id text NOT NULL,
            payload bytea NOT NULL,
            updated_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT pk_brain_graph_csr PRIMARY KEY (brain_id)
        );
        """;

    internal const string PostgresFunctionsDdl = """
        CREATE OR REPLACE FUNCTION update_i_am_alive_time(
            deployment_id OrleansMembershipTable.DeploymentId%TYPE,
            address_arg OrleansMembershipTable.Address%TYPE,
            port_arg OrleansMembershipTable.Port%TYPE,
            generation_arg OrleansMembershipTable.Generation%TYPE,
            i_am_alive_time OrleansMembershipTable.IAmAliveTime%TYPE)
          RETURNS void AS
        $func$
        BEGIN
            UPDATE OrleansMembershipTable as d
            SET IAmAliveTime = i_am_alive_time
            WHERE
                d.DeploymentId = deployment_id AND deployment_id IS NOT NULL
                AND d.Address = address_arg AND address_arg IS NOT NULL
                AND d.Port = port_arg AND port_arg IS NOT NULL
                AND d.Generation = generation_arg AND generation_arg IS NOT NULL;
        END
        $func$ LANGUAGE plpgsql;

        CREATE OR REPLACE FUNCTION insert_membership_version(
            DeploymentIdArg OrleansMembershipTable.DeploymentId%TYPE)
          RETURNS TABLE(row_count integer) AS
        $func$
        DECLARE
            RowCountVar int := 0;
        BEGIN
            BEGIN
                INSERT INTO OrleansMembershipVersionTable (DeploymentId)
                SELECT DeploymentIdArg
                ON CONFLICT (DeploymentId) DO NOTHING;
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                ASSERT RowCountVar <> 0, 'no rows affected, rollback';
                RETURN QUERY SELECT RowCountVar;
            EXCEPTION WHEN assert_failure THEN
                RETURN QUERY SELECT RowCountVar;
            END;
        END
        $func$ LANGUAGE plpgsql;

        CREATE OR REPLACE FUNCTION insert_membership(
            DeploymentIdArg OrleansMembershipTable.DeploymentId%TYPE,
            AddressArg OrleansMembershipTable.Address%TYPE,
            PortArg OrleansMembershipTable.Port%TYPE,
            GenerationArg OrleansMembershipTable.Generation%TYPE,
            SiloNameArg OrleansMembershipTable.SiloName%TYPE,
            HostNameArg OrleansMembershipTable.HostName%TYPE,
            StatusArg OrleansMembershipTable.Status%TYPE,
            ProxyPortArg OrleansMembershipTable.ProxyPort%TYPE,
            StartTimeArg OrleansMembershipTable.StartTime%TYPE,
            IAmAliveTimeArg OrleansMembershipTable.IAmAliveTime%TYPE,
            VersionArg OrleansMembershipVersionTable.Version%TYPE)
          RETURNS TABLE(row_count integer) AS
        $func$
        DECLARE
            RowCountVar int := 0;
        BEGIN
            BEGIN
                INSERT INTO OrleansMembershipTable
                (DeploymentId, Address, Port, Generation, SiloName, HostName, Status, ProxyPort, StartTime, IAmAliveTime)
                SELECT DeploymentIdArg, AddressArg, PortArg, GenerationArg, SiloNameArg, HostNameArg, StatusArg, ProxyPortArg, StartTimeArg, IAmAliveTimeArg
                ON CONFLICT (DeploymentId, Address, Port, Generation) DO NOTHING;
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                UPDATE OrleansMembershipVersionTable
                SET Timestamp = now(), Version = Version + 1
                WHERE DeploymentId = DeploymentIdArg AND DeploymentIdArg IS NOT NULL
                    AND Version = VersionArg AND VersionArg IS NOT NULL
                    AND RowCountVar > 0;
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                ASSERT RowCountVar <> 0, 'no rows affected, rollback';
                RETURN QUERY SELECT RowCountVar;
            EXCEPTION WHEN assert_failure THEN
                RETURN QUERY SELECT RowCountVar;
            END;
        END
        $func$ LANGUAGE plpgsql;

        CREATE OR REPLACE FUNCTION update_membership(
            DeploymentIdArg OrleansMembershipTable.DeploymentId%TYPE,
            AddressArg OrleansMembershipTable.Address%TYPE,
            PortArg OrleansMembershipTable.Port%TYPE,
            GenerationArg OrleansMembershipTable.Generation%TYPE,
            StatusArg OrleansMembershipTable.Status%TYPE,
            SuspectTimesArg OrleansMembershipTable.SuspectTimes%TYPE,
            IAmAliveTimeArg OrleansMembershipTable.IAmAliveTime%TYPE,
            VersionArg OrleansMembershipVersionTable.Version%TYPE)
          RETURNS TABLE(row_count integer) AS
        $func$
        DECLARE
            RowCountVar int := 0;
        BEGIN
            BEGIN
                UPDATE OrleansMembershipVersionTable
                SET Timestamp = now(), Version = Version + 1
                WHERE DeploymentId = DeploymentIdArg AND DeploymentIdArg IS NOT NULL
                    AND Version = VersionArg AND VersionArg IS NOT NULL;
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                UPDATE OrleansMembershipTable
                SET Status = StatusArg, SuspectTimes = SuspectTimesArg, IAmAliveTime = IAmAliveTimeArg
                WHERE DeploymentId = DeploymentIdArg AND DeploymentIdArg IS NOT NULL
                    AND Address = AddressArg AND AddressArg IS NOT NULL
                    AND Port = PortArg AND PortArg IS NOT NULL
                    AND Generation = GenerationArg AND GenerationArg IS NOT NULL
                    AND RowCountVar > 0;
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                ASSERT RowCountVar <> 0, 'no rows affected, rollback';
                RETURN QUERY SELECT RowCountVar;
            EXCEPTION WHEN assert_failure THEN
                RETURN QUERY SELECT RowCountVar;
            END;
        END
        $func$ LANGUAGE plpgsql;
        """;
}

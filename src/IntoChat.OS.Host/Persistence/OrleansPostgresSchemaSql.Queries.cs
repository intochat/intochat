namespace IntoChat.OS.Host.Persistence;

internal static partial class OrleansPostgresSchemaSql
{
    internal const string StorageAndReminderFunctionsDdl = """
        CREATE OR REPLACE FUNCTION writetostorage(
            _grainidhash integer,
            _grainidn0 bigint,
            _grainidn1 bigint,
            _graintypehash integer,
            _graintypestring character varying,
            _grainidextensionstring character varying,
            _serviceid character varying,
            _grainstateversion integer,
            _payloadbinary bytea)
          RETURNS TABLE(newgrainstateversion integer)
          LANGUAGE 'plpgsql'
        AS $function$
        DECLARE
            _newGrainStateVersion integer := _GrainStateVersion;
            RowCountVar integer := 0;
        BEGIN
            IF _GrainStateVersion IS NOT NULL THEN
                UPDATE OrleansStorage
                SET PayloadBinary = _PayloadBinary, ModifiedOn = (now() at time zone 'utc'), Version = Version + 1
                WHERE
                    GrainIdHash = _grainidhash AND _grainidhash IS NOT NULL
                    AND GrainTypeHash = _graintypehash AND _graintypehash IS NOT NULL
                    AND GrainIdN0 = _grainidn0 AND _grainidn0 IS NOT NULL
                    AND GrainIdN1 = _grainidn1 AND _grainidn1 IS NOT NULL
                    AND GrainTypeString = _graintypestring AND _graintypestring IS NOT NULL
                    AND ((_grainidextensionstring IS NOT NULL AND GrainIdExtensionString IS NOT NULL AND GrainIdExtensionString = _grainidextensionstring)
                        OR (_grainidextensionstring IS NULL AND GrainIdExtensionString IS NULL))
                    AND ServiceId = _serviceid AND _serviceid IS NOT NULL
                    AND Version IS NOT NULL AND Version = _GrainStateVersion AND _GrainStateVersion IS NOT NULL;
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                IF RowCountVar > 0 THEN
                    _newGrainStateVersion := _GrainStateVersion + 1;
                END IF;
            END IF;

            IF _GrainStateVersion IS NULL THEN
                INSERT INTO OrleansStorage
                (GrainIdHash, GrainIdN0, GrainIdN1, GrainTypeHash, GrainTypeString, GrainIdExtensionString, ServiceId, PayloadBinary, ModifiedOn, Version)
                SELECT _grainidhash, _grainidn0, _grainidn1, _graintypehash, _graintypestring, _grainidextensionstring, _serviceid, _PayloadBinary, (now() at time zone 'utc'), 1
                WHERE NOT EXISTS (
                    SELECT 1 FROM OrleansStorage
                    WHERE GrainIdHash = _grainidhash AND _grainidhash IS NOT NULL
                        AND GrainTypeHash = _graintypehash AND _graintypehash IS NOT NULL
                        AND GrainIdN0 = _grainidn0 AND _grainidn0 IS NOT NULL
                        AND GrainIdN1 = _grainidn1 AND _grainidn1 IS NOT NULL
                        AND GrainTypeString = _graintypestring AND _graintypestring IS NOT NULL
                        AND ((_grainidextensionstring IS NOT NULL AND GrainIdExtensionString IS NOT NULL AND GrainIdExtensionString = _grainidextensionstring)
                            OR (_grainidextensionstring IS NULL AND GrainIdExtensionString IS NULL))
                        AND ServiceId = _serviceid AND _serviceid IS NOT NULL
                );
                GET DIAGNOSTICS RowCountVar = ROW_COUNT;
                IF RowCountVar > 0 THEN
                    _newGrainStateVersion := 1;
                END IF;
            END IF;

            RETURN QUERY SELECT _newGrainStateVersion AS NewGrainStateVersion;
        END
        $function$;

        CREATE OR REPLACE FUNCTION upsert_reminder_row(
            ServiceIdArg OrleansRemindersTable.ServiceId%TYPE,
            GrainIdArg OrleansRemindersTable.GrainId%TYPE,
            ReminderNameArg OrleansRemindersTable.ReminderName%TYPE,
            StartTimeArg OrleansRemindersTable.StartTime%TYPE,
            PeriodArg OrleansRemindersTable.Period%TYPE,
            GrainHashArg OrleansRemindersTable.GrainHash%TYPE)
          RETURNS TABLE(version integer) AS
        $func$
        DECLARE
            VersionVar int := 0;
        BEGIN
            INSERT INTO OrleansRemindersTable (ServiceId, GrainId, ReminderName, StartTime, Period, GrainHash, Version)
            SELECT ServiceIdArg, GrainIdArg, ReminderNameArg, StartTimeArg, PeriodArg, GrainHashArg, 0
            ON CONFLICT (ServiceId, GrainId, ReminderName)
            DO UPDATE SET
                StartTime = excluded.StartTime,
                Period = excluded.Period,
                GrainHash = excluded.GrainHash,
                Version = OrleansRemindersTable.Version + 1
            RETURNING OrleansRemindersTable.Version INTO STRICT VersionVar;
            RETURN QUERY SELECT VersionVar AS versionr;
        END
        $func$ LANGUAGE plpgsql;

        CREATE OR REPLACE FUNCTION delete_reminder_row(
            ServiceIdArg OrleansRemindersTable.ServiceId%TYPE,
            GrainIdArg OrleansRemindersTable.GrainId%TYPE,
            ReminderNameArg OrleansRemindersTable.ReminderName%TYPE,
            VersionArg OrleansRemindersTable.Version%TYPE)
          RETURNS TABLE(row_count integer) AS
        $func$
        DECLARE
            RowCountVar int := 0;
        BEGIN
            DELETE FROM OrleansRemindersTable
            WHERE ServiceId = ServiceIdArg AND ServiceIdArg IS NOT NULL
                AND GrainId = GrainIdArg AND GrainIdArg IS NOT NULL
                AND ReminderName = ReminderNameArg AND ReminderNameArg IS NOT NULL
                AND Version = VersionArg AND VersionArg IS NOT NULL;
            GET DIAGNOSTICS RowCountVar = ROW_COUNT;
            RETURN QUERY SELECT RowCountVar;
        END
        $func$ LANGUAGE plpgsql;
        """;

    internal static readonly (string Key, string Text)[] OrleansQueries =
    [
        ("UpdateIAmAlivetimeKey",
            "SELECT * FROM update_i_am_alive_time(@DeploymentId, @Address, @Port, @Generation, @IAmAliveTime);"),
        ("InsertMembershipVersionKey",
            "SELECT * FROM insert_membership_version(@DeploymentId);"),
        ("InsertMembershipKey",
            "SELECT * FROM insert_membership(@DeploymentId, @Address, @Port, @Generation, @SiloName, @HostName, @Status, @ProxyPort, @StartTime, @IAmAliveTime, @Version);"),
        ("UpdateMembershipKey",
            "SELECT * FROM update_membership(@DeploymentId, @Address, @Port, @Generation, @Status, @SuspectTimes, @IAmAliveTime, @Version);"),
        ("MembershipReadRowKey",
            """
            SELECT v.DeploymentId, m.Address, m.Port, m.Generation, m.SiloName, m.HostName, m.Status, m.ProxyPort, m.SuspectTimes, m.StartTime, m.IAmAliveTime, v.Version
            FROM OrleansMembershipVersionTable v
            LEFT OUTER JOIN OrleansMembershipTable m ON v.DeploymentId = m.DeploymentId
                AND Address = @Address AND @Address IS NOT NULL
                AND Port = @Port AND @Port IS NOT NULL
                AND Generation = @Generation AND @Generation IS NOT NULL
            WHERE v.DeploymentId = @DeploymentId AND @DeploymentId IS NOT NULL;
            """),
        ("MembershipReadAllKey",
            """
            SELECT v.DeploymentId, m.Address, m.Port, m.Generation, m.SiloName, m.HostName, m.Status, m.ProxyPort, m.SuspectTimes, m.StartTime, m.IAmAliveTime, v.Version
            FROM OrleansMembershipVersionTable v
            LEFT OUTER JOIN OrleansMembershipTable m ON v.DeploymentId = m.DeploymentId
            WHERE v.DeploymentId = @DeploymentId AND @DeploymentId IS NOT NULL;
            """),
        ("DeleteMembershipTableEntriesKey",
            """
            DELETE FROM OrleansMembershipTable WHERE DeploymentId = @DeploymentId AND @DeploymentId IS NOT NULL;
            DELETE FROM OrleansMembershipVersionTable WHERE DeploymentId = @DeploymentId AND @DeploymentId IS NOT NULL;
            """),
        ("CleanupDefunctSiloEntriesKey",
            """
            DELETE FROM OrleansMembershipTable
            WHERE DeploymentId = @DeploymentId AND @DeploymentId IS NOT NULL
                AND IAmAliveTime < @IAmAliveTime AND Status != 3;
            """),
        ("GatewaysQueryKey",
            """
            SELECT Address, ProxyPort, Generation
            FROM OrleansMembershipTable
            WHERE DeploymentId = @DeploymentId AND @DeploymentId IS NOT NULL
                AND Status = @Status AND @Status IS NOT NULL
                AND ProxyPort > 0;
            """),
        ("WriteToStorageKey",
            "SELECT * FROM WriteToStorage(@GrainIdHash, @GrainIdN0, @GrainIdN1, @GrainTypeHash, @GrainTypeString, @GrainIdExtensionString, @ServiceId, @GrainStateVersion, @PayloadBinary);"),
        ("ClearStorageKey",
            """
            UPDATE OrleansStorage
            SET PayloadBinary = NULL, ModifiedOn = (now() at time zone 'utc'), Version = Version + 1
            WHERE GrainIdHash = @GrainIdHash AND @GrainIdHash IS NOT NULL
                AND GrainTypeHash = @GrainTypeHash AND @GrainTypeHash IS NOT NULL
                AND GrainIdN0 = @GrainIdN0 AND @GrainIdN0 IS NOT NULL
                AND GrainIdN1 = @GrainIdN1 AND @GrainIdN1 IS NOT NULL
                AND GrainTypeString = @GrainTypeString AND @GrainTypeString IS NOT NULL
                AND ((@GrainIdExtensionString IS NOT NULL AND GrainIdExtensionString IS NOT NULL AND GrainIdExtensionString = @GrainIdExtensionString)
                    OR (@GrainIdExtensionString IS NULL AND GrainIdExtensionString IS NULL))
                AND ServiceId = @ServiceId AND @ServiceId IS NOT NULL
                AND Version IS NOT NULL AND Version = @GrainStateVersion AND @GrainStateVersion IS NOT NULL
            RETURNING Version as NewGrainStateVersion;
            """),
        ("ReadFromStorageKey",
            """
            SELECT PayloadBinary, (now() at time zone 'utc'), Version
            FROM OrleansStorage
            WHERE GrainIdHash = @GrainIdHash AND @GrainIdHash IS NOT NULL
                AND GrainTypeHash = @GrainTypeHash AND @GrainTypeHash IS NOT NULL
                AND GrainIdN0 = @GrainIdN0 AND @GrainIdN0 IS NOT NULL
                AND GrainIdN1 = @GrainIdN1 AND @GrainIdN1 IS NOT NULL
                AND GrainTypeString = @GrainTypeString AND @GrainTypeString IS NOT NULL
                AND ((@GrainIdExtensionString IS NOT NULL AND GrainIdExtensionString IS NOT NULL AND GrainIdExtensionString = @GrainIdExtensionString)
                    OR (@GrainIdExtensionString IS NULL AND GrainIdExtensionString IS NULL))
                AND ServiceId = @ServiceId AND @ServiceId IS NOT NULL;
            """),
        ("UpsertReminderRowKey",
            "SELECT * FROM upsert_reminder_row(@ServiceId, @GrainId, @ReminderName, @StartTime, @Period, @GrainHash);"),
        ("ReadReminderRowsKey",
            "SELECT GrainId, ReminderName, StartTime, Period, Version FROM OrleansRemindersTable WHERE ServiceId = @ServiceId AND @ServiceId IS NOT NULL AND GrainId = @GrainId AND @GrainId IS NOT NULL;"),
        ("ReadReminderRowKey",
            "SELECT GrainId, ReminderName, StartTime, Period, Version FROM OrleansRemindersTable WHERE ServiceId = @ServiceId AND @ServiceId IS NOT NULL AND GrainId = @GrainId AND @GrainId IS NOT NULL AND ReminderName = @ReminderName AND @ReminderName IS NOT NULL;"),
        ("ReadRangeRows1Key",
            "SELECT GrainId, ReminderName, StartTime, Period, Version FROM OrleansRemindersTable WHERE ServiceId = @ServiceId AND @ServiceId IS NOT NULL AND GrainHash > @BeginHash AND @BeginHash IS NOT NULL AND GrainHash <= @EndHash AND @EndHash IS NOT NULL;"),
        ("ReadRangeRows2Key",
            "SELECT GrainId, ReminderName, StartTime, Period, Version FROM OrleansRemindersTable WHERE ServiceId = @ServiceId AND @ServiceId IS NOT NULL AND ((GrainHash > @BeginHash AND @BeginHash IS NOT NULL) OR (GrainHash <= @EndHash AND @EndHash IS NOT NULL));"),
        ("DeleteReminderRowKey",
            "SELECT * FROM delete_reminder_row(@ServiceId, @GrainId, @ReminderName, @Version);"),
        ("DeleteReminderRowsKey",
            "DELETE FROM OrleansRemindersTable WHERE ServiceId = @ServiceId AND @ServiceId IS NOT NULL;"),
    ];
}

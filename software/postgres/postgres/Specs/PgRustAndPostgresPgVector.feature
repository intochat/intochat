Feature: Unified Postgres-Wire Persistence (pgrust & PostgreSQL 18)

  Scenario: Default Postgres-wire engine selects postgres18 on Windows and pgrust on Unix
    When PostgresModuleOptions resolves the default engine for the current OS
    Then the resolved engine matches the OS contract

  Scenario: PostgresOrleansStorageProvider activates when a connection string is configured and yields when UseInMemory is true
    When PostgresOrleansStorageProvider evaluates a configuration with a Postgres connection string
    Then PostgresOrleansStorageProvider reports CanConfigure true
    When PostgresOrleansStorageProvider evaluates a configuration with UseInMemory enabled
    Then PostgresOrleansStorageProvider reports CanConfigure false

  Scenario: LocalPostgresHost starts and stops cleanly when AutoStartLocalSidecar is false
    When LocalPostgresHost starts with AutoStartLocalSidecar disabled
    Then LocalPostgresHost is not running a child process

  Scenario: LocalPostgresHost resolves persistent pgdata directory outside Temp
    When LocalPostgresHost resolves the default data directory for the current OS engine
    Then the resolved data directory is outside the system Temp path and ends with pgdata and engine

  Scenario: LocalPostgresHost initdb argument builder and PG_VERSION skip guard work idempotently
    When LocalPostgresHost evaluates initdb requirements on an empty directory and an initialized directory
    Then initdb is required when PG_VERSION is missing, skipped when PG_VERSION exists, and uses UTF8 trust arguments

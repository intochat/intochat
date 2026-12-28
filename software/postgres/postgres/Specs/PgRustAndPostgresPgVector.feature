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

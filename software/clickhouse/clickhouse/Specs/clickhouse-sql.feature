Feature: ClickHouse Connector — ISqlDatabase & SqlReadOnlyGuard

  Scenario: ClickHouseDatabase executes read-only SQL and rejects DROP TABLE via SqlReadOnlyGuard
    When "alice" calls ClickHouseDatabase.QueryReadOnlyAsync with "SELECT count() FROM events"
    Then ClickHouse returns 1 row
    When "alice" calls ClickHouseDatabase.QueryReadOnlyAsync with "DROP TABLE events"
    Then SqlReadOnlyGuard rejects the ClickHouse query

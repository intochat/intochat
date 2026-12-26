Feature: SQLite Zero-Docker Sovereign Storage & Read-Only .sqlite File Inspector (sqlite/sqlite)

  Scenario: SqlReadOnlyGuard rejects DROP TABLE and SqliteSoftware registers cleanly
    When a SQL write query "DROP TABLE items" is validated by SqlReadOnlyGuard
    Then SqlReadOnlyGuard rejects the SQL query
    And SqliteSoftware has package id "sqlite/sqlite"

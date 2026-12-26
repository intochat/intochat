Feature: Data Studio — Real Polyglot SQL, SQLite StorageRef & Cypher Explorer (intochat/data-studio)

  Scenario: DataStudio routes SQLite StorageRef queries, Cypher reads, and persists charts across deactivation
    Given "alice" boots DataStudioSoftware
    When "alice" queries "SELECT count(*) FROM orders" on "storage://local/sales.sqlite" via IDataStudio
    Then SqlQueryResult returns the real SQLite row count and rejects "DROP TABLE orders"
    When "alice" saves chart "revenue-bar" and deactivates/reactivates DataStudio
    Then saved chart "revenue-bar" is preserved

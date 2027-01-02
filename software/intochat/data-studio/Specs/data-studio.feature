Feature: Data Studio — Real Polyglot SQL, SQLite StorageRef & Cypher Explorer (intochat/data-studio)

  Scenario: DataStudio routes SQLite StorageRef queries, Cypher reads, and persists charts across deactivation
    Given "alice" boots DataStudioSoftware
    When "alice" queries "SELECT count(*) FROM orders" on "storage://local/sales.sqlite" via IDataStudio
    Then SqlQueryResult returns the real SQLite row count and rejects "DROP TABLE orders"
    When "alice" saves chart "revenue-bar" and deactivates/reactivates DataStudio
    Then saved chart "revenue-bar" is preserved

  Scenario: Data Studio discovers SQLite, Postgres, Qdrant, RelateDB, and ClickHouse via SDK and executes SQL
    Given the owner opens "app.data-studio"
    Then the datasource tree displays official brand icons for all registered IDataSourceContributor engines
    When the owner runs "SELECT 1 AS ok" in the "sql" tab
    Then DataTable renders column "ok" with row "1" and elapsed ms

  Scenario Outline: SQL goes to the engine that was named, in the brain of the person asking
    Given "alice" boots DataStudioSoftware
    When "<person>" asks "<source>" with SQL
    Then "<engine>" answers for "<person>"

    Examples:
      | person | source   | engine          |
      | alice  | sqlite   | data.sql.sqlite |
      | alice  | postgres | data.sql        |
      | bob    | sqlite   | data.sql.sqlite |

  Scenario Outline: A source that takes no SQL is refused, naming the ones that do
    Given "alice" boots DataStudioSoftware
    When "alice" asks "<source>" with SQL
    Then it is refused because "'<source>' cannot be queried with SQL. Use one of: postgres, sqlite."

    Examples:
      | source  |
      | qdrant  |
      | missing |

  Scenario Outline: The graph is always the one of the person asking
    Given "alice" boots DataStudioSoftware
    When "<person>" asks the graph
    Then "data.graph" answers for "<person>"

    Examples:
      | person |
      | alice  |
      | bob    |

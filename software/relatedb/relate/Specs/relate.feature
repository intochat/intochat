Feature: RelateDB Property Graph & Zettelkasten IMemoryGraph (relatedb/relate)

  Scenario: CypherReadOnlyGuard blocks writes on QueryReadAsync and RelateSoftware registers cleanly
    When a Cypher write query "CREATE (n:Secret)" is validated by CypherReadOnlyGuard
    Then CypherReadOnlyGuard rejects the query as non-read-only
    And RelateSoftware has package id "relatedb/relate"

Feature: Real RelateDB .rl & Postgres CTE Graph Durability

  Scenario: 1000 graph nodes and 2500 relationships persist in .rl outside Orleans grain state and survive reload
    Given RelateNativeStore opens a fresh .rl database for brain "alice"
    When 1000 nodes and 2500 relationships are upserted into RelateNativeStore
    Then Orleans RelateGraphHeaderState payload stays under 1024 bytes
    And reloading RelateNativeStore on the same .rl file returns 1000 nodes via Cypher

  Scenario: PostgresGraphFallbackStore expands multi-hop Zettel neighbors cleanly
    Given PostgresGraphFallbackStore is initialized for brain "alice"
    When Zettel nodes "m1", "m2", and "m3" are linked with SUPERSEDES edges
    Then ExpandNeighborIdsAsync from "m1" with 2 hops returns "m2" and "m3"

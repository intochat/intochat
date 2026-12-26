Feature: Persistent Vector Diagram Canvas (intochat/markdraw)

  Scenario: Node/edge mutations cascade cleanly on node removal, export SVG to Storage, and survive grain deactivation
    When "alice" upserts nodes "api" and "db" on board "arch-v1" and connects "api" -> "db" labeled "SQL"
    And exports board "arch-v1" to "storage://cloud/diagrams/arch-v1.svg"
    And removes node "db" and deactivates/reactivates board "arch-v1"
    Then board "arch-v1" contains 1 node ("api") and 0 dangling edges
    And "storage://cloud/diagrams/arch-v1.svg" exists in Storage

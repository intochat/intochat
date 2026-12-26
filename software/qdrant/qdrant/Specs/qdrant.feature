Feature: Qdrant Vector Index Privacy & Secret Custody (qdrant/qdrant)

  Scenario: QdrantSoftware registers QdrantOptions with valid defaults
    Given QdrantSoftware is inspected
    Then QdrantSoftware has package id "qdrant/qdrant"
    And QdrantOptions defaults are valid

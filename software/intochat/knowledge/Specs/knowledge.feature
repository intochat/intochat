Feature: Knowledge Graph, Venn DecisionGate & PortableKnowledgeGraph v2 (intochat/knowledge)

  Scenario: KnowledgeSoftware registers KnowledgeOptions and KnowledgeGraph preserves PersonalDelta
    Given the Knowledge software package is inspected
    Then KnowledgeSoftware has package id "intochat/knowledge"
    And KnowledgeOptions defaults are valid

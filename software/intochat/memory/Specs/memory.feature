Feature: Scoped AI Cognitive Memory Referencing IntoChat.Sdk.Storage (intochat/memory)
  Background:
    Given "alice" boots MemorySoftware with Storage mount "storage://gdrive/" and CAS enabled

  Scenario: Indexing a Google Drive document stores only a StorageRef and 384-D vector pointer (zero raw file duplication)
    Given file "storage://gdrive/Board/Q4-Strategy.md" contains "Decision: Ship single-csproj software packages in Q1."
    When "alice" captures an episode grounded in "storage://gdrive/Board/Q4-Strategy.md"
    Then IVectorIndex stores only (MemoryId, float[384], Scope="owner") with zero raw document text
    And IMemoryGraph links (:ZettelKnot)-[:GROUNDED_IN]->(:StorageRef {uri: "storage://gdrive/Board/Q4-Strategy.md"})
    And ReadGroundedSourceAsync resolves the verbatim text live from "storage://gdrive/Board/Q4-Strategy.md"

  Scenario: StorageItemChanged reactively supersedes outdated Zettels without deleting audit history
    Given "alice" has indexed "storage://gdrive/Board/Q4-Strategy.md"
    When "storage.item.changed" fires for "storage://gdrive/Board/Q4-Strategy.md" with updated content
    Then the new ZettelKnot carries a [:SUPERSEDES] edge to the previous ZettelKnot

  Scenario: Strict MemoryScope isolation blocks SharedRoom callers from reading Owner memories
    Given "alice" remembers secret fact "Personal PIN is 9942" in scope "owner"
    When a turn in scope "shared-room:design-sync" searches memory for "PIN"
    Then 0 memory hits are returned

  Scenario: Verbatim grounding gate rejects ungrounded claims and survives grain deactivation
    When an ungrounded claim without a StorageRef or verbatim quote is submitted as kind "Decision"
    Then VerbatimGroundingGate rejects the write
    When "alice" remembers a grounded rule "Always inject TimeProvider" and the BrainMemory neuron deactivates and reactivates
    Then AssembleTurnPackAsync for scope "owner" includes standing rule "Always inject TimeProvider"

  Scenario: Brain Memory Inspector exports and forgets an episodic memory with verbatim grounding
    Given an episodic memory "Prefers Ctrl + / hotkey" exists with a valid StorageRef
    When the owner opens "app.memory" and clicks "Forget Selected" on that memory
    Then the memory is tombstoned and no longer returned in recall queries

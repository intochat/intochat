Feature: Universal AI Model Fabric, MEAI Turn Pipeline, Orchestrator & Tool Policy (intochat/assistant)
  As an IntoChat user
  I want @Ino to route System-1 reflexes with 0 LLM tokens, cap local tools via CapabilityBelt, enforce durable tool approvals, and orchestrate 3-tier missions
  So that every turn is fast, private, resilient, and safe in shared rooms

  Background:
    Given "alice" boots AssistantSoftware with fake IDecisionGate, IMemory, and ICasStore

  Scenario: System-1 Fast-Path resolves high-confidence routes with 0 LLM tokens
    Given IDecisionGate returns a System-1 fast-path reply "Theme switched to WarmPaper."
    When "alice" asks "Switch to WarmPaper"
    Then the reply text is "Theme switched to WarmPaper." with model "system1/venn" and 0 LLM calls

  Scenario: CapabilityBelt caps local tools at 12 and strips tools under SharedRoomOnly
    Given 40 tools are registered in CapabilityBelt
    When CapabilityBelt selects tools for OwnerTrusted authority
    Then at most 12 tools are exposed
    When CapabilityBelt selects tools for SharedRoomOnly "design-sync" authority
    Then 0 tools are exposed

  Scenario: Non-bypassable ToolExecutionGate enforces durable approvals, hard guards, FastCDC rollback, and Stop Ino kill-switch
    When "alice" evaluates write tool "fs.write" on conversation "conv-1" and approves "Always allow"
    Then the decision is allowed with scope "Always" and a FastCDC rollback CID
    When "alice" evaluates write tool "fs.write" on conversation "conv-1" without a prompt
    Then the decision is allowed with scope "Always" and a FastCDC rollback CID
    When "alice" evaluates hard-guarded command "rm -rf /tmp/test" without a prompt
    Then the decision is denied with HardGuardTriggered=true
    When "alice" evaluates tool "fs.write" with Stop Ino kill-switch engaged
    Then the decision is denied with HardGuardTriggered=false

  Scenario: Durable 3-tier IOrchestrator spawns, steers, and runs 7-lens EgmHarness review
    When "alice" spawns a Tier-2 orchestration "Refactor IntoChat.Chat" with 3 steps
    And "alice" steers the orchestration with action "pause"
    Then IOrchestrator.Get returns phase "paused" with all 3 steps preserved
    When "alice" runs RunEgmReview on the orchestration
    Then EgmReviewReportDto returns all 7 Goldfish lens scores

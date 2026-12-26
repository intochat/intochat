Feature: Orchestrator run lifecycle
  IOrchestrator spawns, tracks, and steers durable work runs.

  Scenario: Spawning and steering a run transitions its phase cleanly
    Given the assistant runtime is running
    When I spawn an orchestrated run for goal "Export Q1 report"
    Then active runs include the spawned run in phase "running"
    When I steer the spawned run with action "complete" and note "Exported"
    Then the spawned run is in phase "completed"
    And active runs no longer include the spawned run

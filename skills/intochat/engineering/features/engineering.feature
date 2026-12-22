Feature: Universal Engineering Skill Package
  Provides brainstorming, multi-perspective grilling, disjoint-path planning, and isolated worktree agent spawning.

  Scenario: Brainstorming script compiles and subscribes to routed requests
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"

  Scenario: Grilling script compiles and subscribes to routed requests
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"

  Scenario: Planning script compiles and subscribes to routed requests and steering
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"
    And script subscribes to "OrchestrationSteered"

  Scenario: Spawn-agent script compiles and subscribes to routed requests
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"

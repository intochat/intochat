Feature: Universal Engineering Skill Package
  Provides brainstorming, multi-perspective grilling, disjoint-path planning, and isolated worktree agent spawning.

  Scenario: Brainstorming script compiles and subscribes to routed requests
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"

  Scenario: Grilling script compiles and subscribes to routed requests
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"

  Scenario: Planning script compiles and subscribes to routed requests and job input
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"
    And script subscribes to "WorkInputProvided"

  Scenario: Spawn-agent script compiles and subscribes to routed requests
    Then script is valid
    And script subscribes to "ExperienceRequestRouted"

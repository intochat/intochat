Feature: Software Engineering Intake & Standing Preferences
  @ino triages incoming software engineering requests, persists standing owner preferences
  in scoped memory, routes small <=2-file fixes to instant delivery without Linear ceremony,
  and decomposes multi-story milestones into Backlog issues for @architect 5-Pillar refinement.

  Background:
    Given a clean DigitalBrain TestOS
    And the "into-chat/software-engineering" Experience Pack is installed

  Scenario: Owner teaches standing engineering rules and ships a quick fix via instant delivery
    When the owner teaches "Always use .NET 11, Nullable, ImplicitUsings, and Reqnroll BDD specs"
    Then IMemory stores the standing OwnerRule under scope "experience:software-engineering"
    When the owner requests "Fix typo in README.md header — single file quick fix"
    Then swe/intake publishes InstantDeliveryRequested without creating Linear ceremony
    And swe/developer commits on "feat/instant-fix" and replies in conversation

  Scenario: Planned multi-story brief creates Linear milestone and refines 5-Pillar architecture
    When the owner requests a multi-part WeatherNews .NET Aspire application
    Then swe/intake creates the "weathernews-mvp" milestone and Backlog stories
    And swe/architect imports a Mermaid architecture diagram onto IMarkdrawCanvas
    And swe/architect writes 5-Pillar specs, disjoint OwnedPaths fences, and RelateDB dependency edges

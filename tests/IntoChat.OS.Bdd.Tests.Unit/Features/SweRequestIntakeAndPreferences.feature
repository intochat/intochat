Feature: Software Engineering Request Intake And Standing Preferences
  Owners install the Software Engineering Experience Pack via SHA-256 Marketplace consent,
  teach standing engineering preferences into scoped memory, route small fixes through instant delivery,
  and refine multi-story Aspire briefs into 5-Pillar specs, Markdraw diagrams, disjoint fences, and RelateDB graphs.

  Scenario: Standing owner preference is stored in memory and small fix takes the instant delivery fast path
    Given a fresh Software Engineering test environment
    When the owner installs Experience "into-chat/software-engineering" via Marketplace SHA-256 consent
    Then all 5 Software Engineering behavior scripts are mounted and running
    When the owner sends SWE request "Always use .NET 11, Nullable, ImplicitUsings, and Reqnroll BDD specs"
    Then scoped memory "experience:software-engineering" stores the standing rule "Always use .NET 11, Nullable, ImplicitUsings, and Reqnroll BDD specs"
    When the owner sends SWE request "Fix typo in README.md header — single file quick fix"
    Then swe intake publishes InstantDeliveryRequested without creating Linear issues
    And swe developer commits the quick fix on branch "feat/instant-fix" and posts a verification reply

  Scenario: Planned multi-story Aspire request refines 5 Pillars, Markdraw diagram, disjoint OwnedPaths, and RelateDB graph
    Given a fresh Software Engineering test environment with intake and architect active
    When the owner sends SWE request "Build a WeatherNews .NET Aspire web app with API, Web frontend, and Reqnroll telemetry tests"
    Then Linear project "weathernews" has milestone "weathernews-mvp" with 3 planned stories
    And swe architect inspects the Roslyn solution and imports a Mermaid architecture diagram onto the Markdraw canvas
    And each refined Linear story contains 5 Pillars, disjoint OwnedPaths fences, and a Reqnroll feature skeleton in status "Todo"
    And RelateDB records the Area, Project, Milestone, Issue hierarchy and DEPENDS_ON edges and IssueRefined signals are emitted

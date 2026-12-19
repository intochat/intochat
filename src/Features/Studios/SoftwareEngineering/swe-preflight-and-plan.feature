Feature: Software Engineering Preflight & Architecture Plan Gate
  Zero-token procedural ISkill circuits enforce official documentation preflight
  before SDK edits and gate multi-file refactors behind architecture plan verification.

  Scenario: SDK task triggers MS Learn preflight documentation lookup with zero LLM tokens
    Given a clean DigitalBrain TestOS with EntityPerception, DecisionGate, and DocumentationEntity
    When DecisionStimulus is published for domain "swe.preflight" with a PublishAot and Microsoft.Orleans task
    Then mslearn-preflight inspects the code task in under 1ms and queries IDocumentationEntity
    And a resonant zettel observation and DecisionMade signal are recorded with 0 LLM tokens

  Scenario: Multi-file refactor without an architecture plan triggers architect plan gate
    Given a clean DigitalBrain TestOS with EntityPerception, DecisionGate, and ResonanceField
    When DecisionStimulus is published for domain "swe.architecture-gate" for a multi-project refactor across 4 files without OwnedPaths
    Then architecture-plan-gate classifies "architect-plan-required" and publishes StoryRefinementRequested
    When DecisionStimulus is published for a single file typo fix
    Then architecture-plan-gate classifies "instant-edit" and publishes DecisionMade

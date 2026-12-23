Feature: Creative Studio Experience Pack
  Coordinated ILLM-driven creative campaign orchestration across @creative-director, @brand-designer,
  @motion-director, and @deck-producer using IArtCraftEngine, IMarkdrawCanvas, and IntoChat.Chat signals
  with warm DESIGN.md palette tokens (#C96442, #D97706, #3D7A5A, #5C564F).

  Background:
    Given a clean DigitalBrain TestOS
    And Creative Studio Experience scripts are registered on BehaviorHostNeuron

  Scenario: Creative Director decomposes a campaign brief via ILLM without self-looping
    When ExperienceRequestRouted is published for "into-chat/creative-studio" with "Launch Q4 Nordic AI brand campaign"
    Then @creative-director classifies the brief via ILLM and routes disjoint ExperienceRequestRouted targets
    And ExperienceRequestRouted is routed once to "brand-designer"
    And ExperienceRequestRouted is routed once to "motion-director"
    And ExperienceRequestRouted is routed once to "deck-producer"
    And conversation receives the decomposed creative campaign plan

  Scenario: Brand Designer pairs ILLM direction and ArtCraft output with warm Markdraw moodboards
    When ExperienceRequestRouted is published for "brand-designer" with "Hero visual identity and moodboard"
    Then @brand-designer synthesizes direction via ILLM and drives VectorCraft and PhotoCraft via IArtCraftEngine
    And IMarkdrawCanvas moodboard receives warm DESIGN.md nodes (#C96442, #D97706, #3D7A5A)
    And conversation receives the @brand-designer completion reply

  Scenario: Motion Director coordinates ILLM storyboard and FilmCraft/SoundCraft/SolidCraft cues
    When ExperienceRequestRouted is published for "motion-director" with "30s launch cut with Lumetri grade"
    Then @motion-director drafts a storyboard via ILLM and executes FilmCraft, SoundCraft, and SolidCraft commands
    And conversation receives the @motion-director completion reply

  Scenario: Deck Producer builds ILLM slide outline and DeckCraft/DesignCraft/PdfCraft collateral
    When ExperienceRequestRouted is published for "deck-producer" with "Board deck and print-ready brief"
    Then @deck-producer generates a slide outline via ILLM and executes DeckCraft, DesignCraft, and PdfCraft commands
    And conversation receives the @deck-producer completion reply

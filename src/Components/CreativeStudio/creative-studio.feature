Feature: Creative Studio Experience Pack
  Coordinated creative campaign orchestration across @creative-director, @brand-designer,
  @motion-director, and @deck-producer using CreativeStudioApp, IArtCraftEngine, and IMarkdrawCanvas.

  Background:
    Given a clean DigitalBrain TestOS
    And Creative Studio Experience scripts are registered

  Scenario: Creative Director decomposes a campaign brief into specialist deliverables
    When ExperienceRequestRouted is published for "creative-director" with "Launch Q4 Nordic AI brand campaign"
    Then ExperienceRequestRouted is routed to "brand-designer"
    And ExperienceRequestRouted is routed to "motion-director"
    And ExperienceRequestRouted is routed to "deck-producer"
    And conversation receives the decomposed creative campaign plan

  Scenario: Brand Designer pairs CreativeStudio vector and raster output with Markdraw moodboards
    When ExperienceRequestRouted is published for "brand-designer" with "Hero visual identity and moodboard"
    Then CreativeStudio switches to "photocraft" or "vectorcraft"
    And IMarkdrawCanvas moodboard receives brand identity nodes

  Scenario: Motion Director coordinates FilmCraft timeline grading and audio cues
    When ExperienceRequestRouted is published for "motion-director" with "30s launch cut with Lumetri grade"
    Then CreativeStudio executes FilmCraft timeline and grading commands

  Scenario: Deck Producer builds executive presentation and PDF collateral
    When ExperienceRequestRouted is published for "deck-producer" with "Board deck and print-ready brief"
    Then CreativeStudio executes DeckCraft and PdfCraft collateral commands

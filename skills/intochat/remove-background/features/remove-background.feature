Feature: Remove Background Skill
  Routes @remove-background image cutout requests through IEntityPerception,
  image-spectral-64 Venn head, IDecisionGate, and PhotoCraft MCP.

  Scenario: Cut out subject from raster image with zero-token spectral routing
    Given a clean DigitalBrain TestOS
    Then script is valid
    And script subscribes to "conversation.experience-routed"

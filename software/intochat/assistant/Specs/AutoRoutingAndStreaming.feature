Feature: Automatic model routing and turn execution
  Assistant routes turns automatically and returns a clear error when no provider is configured.

  Scenario: Auto-routed turn returns streamed text and resolved model id
    Given the assistant runtime is running
    When I send a turn "Explain Orleans grains" in conversation "c-auto"
    Then the turn succeeds with text "Hello from auto-routed model!"
    And the resolved model id is "openrouter/auto"

  Scenario: Missing provider configuration returns no_provider_configured error
    Given the assistant runtime is running
    And no AI provider is configured
    When I send a turn "Hello" in conversation "c-none"
    Then the turn fails with error "no_provider_configured"

Feature: Assistant Provider Router Ordering & Telemetry

  Scenario: Provider Router Popover places configured providers first and unconfigured disabled at the end
    Given the Assistant runtime is booted
    When OpenRouter and Ollama are configured and Anthropic is unconfigured in ModelCatalog
    Then reading the Provider Router snapshot selects "auto" by default
    And "openrouter" and "ollama" appear configured before unconfigured "anthropic"
    When the owner selects "ollama/qwen2.5-coder" in ModelCatalog
    Then the Provider Router snapshot selects "ollama/qwen2.5-coder" and records "intochat.ai.router.selected_provider"

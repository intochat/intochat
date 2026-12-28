Feature: Unified IntoChat.Sdk.AI Role Resolution & Engine SPI
  Scenario: Resolving all 8 ModelRoles through IModelRegistry without duplicate aliases
    Given an IModelRegistry with LocalFirst routing profile
    When resolving Light, Medium, Hard, Vision, Hear, Speak, Talk, and Embed roles
    Then each role resolves to a valid ResolvedRoute satisfying its required ModelAbilities

  Scenario: Runtime factory priority prefers platform accelerator over external daemon
    Given registered IRuntimeClientFactory providers for FoundryLocal (priority 100), LlamaCpp (priority 80), and Ollama (priority 50)
    When all three engines are healthy and offer compatible models
    Then AiModelRouter selects FoundryLocal's MEAI IChatClient first and falls back to LlamaCpp if FoundryLocal is unhealthy

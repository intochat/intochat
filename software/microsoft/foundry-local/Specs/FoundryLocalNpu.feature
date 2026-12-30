Feature: Foundry Local Copilot+ NPU accelerator
  As a Windows Copilot+ laptop user
  I want Phi-4-mini (MIT) prioritized on my NPU on battery without waking the dGPU
  And a seamless fallback to llama.cpp when no NPU is present

  Scenario: Copilot+ NPU on battery gets priority 100, strips model prefixes, propagates metadata, and retries a single timeout
    Given a FoundryLocalClientFactory with an available Copilot+ NPU backend
    When I evaluate priority on a Windows Copilot+ laptop running on battery
    Then the Foundry Local effective priority is 100
    And probing Foundry Local delegates to the backend and reports healthy status
    And Foundry Local enforces Supports capability and model checks
    And calling the MEAI IChatClient for "foundry-local/phi-4-mini" strips the prefix, propagates metadata, and retries a single TimeoutException

  Scenario: Host without an NPU skips backend probing and reports unavailable for seamless llama.cpp fallback
    Given a FoundryLocalClientFactory on a desktop without an NPU
    When I evaluate priority on a desktop without an NPU
    Then the Foundry Local effective priority is 0
    And probing Foundry Local skips the backend probe and reports unavailable with llama.cpp fallback guidance

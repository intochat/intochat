Feature: Foundry Local Copilot+ NPU accelerator
  As a Windows Copilot+ laptop user
  I want Phi-4-mini (MIT) prioritized on my NPU on battery without waking the dGPU
  And a seamless fallback to llama.cpp when no NPU is present

  Scenario: Copilot+ NPU on battery gets priority 100 and returns an MEAI IChatClient
    Given a FoundryLocalClientFactory with an available Copilot+ NPU backend
    When I evaluate priority on a Windows Copilot+ laptop running on battery
    Then the Foundry Local effective priority is 100
    And probing Foundry Local reports healthy NPU status
    And calling the MEAI IChatClient for "phi-4-mini" returns a valid assistant response

  Scenario: Host without an NPU reports unavailable for seamless llama.cpp fallback
    Given a FoundryLocalClientFactory on a desktop without an NPU
    When I evaluate priority on a desktop without an NPU
    Then the Foundry Local effective priority is 0
    And probing Foundry Local reports unavailable with llama.cpp fallback guidance

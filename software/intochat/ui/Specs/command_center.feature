Feature: Command Center (Ctrl + /) & Bounded Neuron Window Shell

  Scenario Outline: Empty query renders curated suggestions with real brand assets
    Given the owner opens Command Center in "<mode>" mode
    Then the Command Center renders "row:profile", "row:settings-artcraft", "row:recent-book1", and "row:devtools" with brand assets and zero emojis

    Examples:
      | mode               |
      | InMemory           |
      | OrleansTestCluster |

  Scenario Outline: Filtered query shows Dark Mode live toggle and increments telemetry
    Given the owner opens Command Center in "<mode>" mode
    When the owner searches Command Center for "dark"
    Then the Command Center renders "toggle:dark-mode" and "row:marketplace-dark" and "row:file-dark-tokens"
    When the owner toggles "toggle:dark-mode" in Command Center
    Then Command Center telemetry counter "intochat.ui.command_center.queries" is at least 1

    Examples:
      | mode               |
      | InMemory           |
      | OrleansTestCluster |

  Scenario Outline: No-match query defaults to Ask Assistant (never hardcoded Ino)
    Given the owner opens Command Center in "<mode>" mode
    When the owner searches Command Center for "summarize Q4 margin variance"
    Then the Command Center renders "row:ask-assistant" titled "Ask Assistant: \"summarize Q4 margin variance\"" without hardcoded Ino

    Examples:
      | mode               |
      | InMemory           |
      | OrleansTestCluster |

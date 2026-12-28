Feature: Assistant turns and live streaming
  Posting a message dispatches an assistant turn and streams thinking, tools, and text.

  Scenario: Streaming thinking, tool calls, and text settles onto the assistant message
    Given the chat workspace is running
    And I start a direct assistant chat "Daily Plan"
    When I post "Summarize today"
    Then an owner-trusted turn is dispatched to "assistant"
    When "assistant" streams thinking, a tool call "files_list", and text "All clear."
    Then the settled reply contains thinking, completed tool "files_list", and text "All clear."
    And ephemeral stream signals were published for the turn

  Scenario: Stopping an active turn cancels the dispatcher and clears active state
    Given the chat workspace is running
    And I start a direct assistant chat "Long Task"
    When I post "Run full audit"
    And "ino" starts streaming a reply
    And I stop the active turn
    Then the conversation has no active run
    And the dispatcher received a cancellation for the turn

Feature: Sent message editing, deletion, and reply rerun
  Users can edit or delete sent messages, and editing the latest user turn reruns the assistant reply.

  Scenario: Editing the latest user turn updates the message and reruns the assistant reply
    Given the chat workspace is running
    And I start a direct assistant chat "Prompt Iteration"
    When I post "Summarize Q3 numbers"
    And "assistant" streams thinking, a tool call "files_list", and text "Old summary."
    And I edit the latest user message to "Summarize Q4 numbers"
    Then the latest user message has text "Summarize Q4 numbers" and is marked edited
    And the conversation has 1 user message and 0 assistant messages pending rerun
    And the latest dispatched turn has prompt "Summarize Q4 numbers"

  Scenario: Editing an earlier user turn updates text in place without rerunning
    Given the chat workspace is running
    And I start a direct assistant chat "Multi-turn"
    When I post "First prompt"
    And "assistant" streams thinking, a tool call "files_list", and text "First reply."
    And I post "Second prompt"
    And "assistant" streams thinking, a tool call "files_list", and text "Second reply."
    And I edit the first user message to "First prompt revised"
    Then the first user message has text "First prompt revised" and is marked edited
    And no additional assistant turn was dispatched for the edit

  Scenario: Deleting a user message marks it deleted and excludes it from later turns
    Given the chat workspace is running
    And I start a direct assistant chat "Cleanup"
    When I post "Accidental message"
    And I delete the latest user message
    Then the latest message is marked deleted with empty text
    When I post "Actual question"
    Then the latest dispatched turn history excludes deleted messages

  Scenario: Editing or deleting while a reply is streaming is rejected
    Given the chat workspace is running
    And I start a direct assistant chat "Busy Guard"
    When I post "Run audit"
    And "ino" starts streaming a reply
    Then editing or deleting the latest user message fails while streaming

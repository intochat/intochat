Feature: Cross-brain shared rooms
  Shared rooms enforce participant authorization and room-only assistant trust posture.

  Scenario: Non-participants cannot post to a shared room
    Given the chat workspace is running
    And I create a shared room "Design Sync" with participant "alice" on brain "alice-brain"
    When unauthorized caller "mallory" on brain "mallory-brain" tries to post "Hello"
    Then the action is rejected as unauthorized

  Scenario: Mentioning Ino in a shared room dispatches a room-only turn
    Given the chat workspace is running
    And I create a shared room "Design Sync" with participant "alice" on brain "alice-brain"
    When participant "alice" on brain "alice-brain" posts "Hey @assistant summarize our notes"
    Then a shared-room-only turn is dispatched to "assistant"
    And owner memory and host filesystem are denied on that turn

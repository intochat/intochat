Feature: Call room invites and access control
  CallRoom creates and validates invite codes for external participants.

  Scenario: Owner creates an invite code for a configured room
    Given a Calls test runtime for brain "alice"
    When the owner configures room "room-invite" for conversation "conv-invite"
    And the owner creates an invite for room "room-invite"
    Then the invite code is non-empty

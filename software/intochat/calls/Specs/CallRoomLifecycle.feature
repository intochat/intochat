Feature: Call room lifecycle and atomic membership
  CallRoom manages participant configuration, join/leave transitions, and transcript storage.

  Scenario: Owner configures a room and joins then leaves
    Given a Calls test runtime for brain "alice"
    When the owner configures room "room-1" for conversation "conv-1"
    And participant "alice" joins room "room-1"
    Then room "room-1" has 1 active participant
    When participant "alice" leaves room "room-1"
    Then room "room-1" has 0 active participants

  Scenario: Calls enables Live Transcription to Memory by default and opens AudioDevicePicker
    Given a Calls test runtime for brain "alice"
    When the owner joins call room "design-critique" via "app.calls"
    Then "dock:calls" renders 6 vector Lucide controls including "Copy Link" with zero Unicode emoji
    And live transcription is enabled by default and emits EpisodeCaptured when utterances arrive

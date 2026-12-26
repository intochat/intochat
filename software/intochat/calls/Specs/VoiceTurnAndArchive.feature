Feature: Call archive persistence and listing
  CallArchive stores completed call records and lists them in reverse chronological order.

  Scenario: Saving a hosted call record makes it discoverable in the archive
    Given a Calls test runtime for brain "alice"
    When the owner saves an archived call "call-1" for conversation "conv-1"
    Then the call archive lists 1 record including "call-1"

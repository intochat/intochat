Feature: Screen viewport lifecycle
  ScreenViewport persists workspace view targets with optimistic concurrency checks.

  Scenario: Updating a viewport increments its revision and rejects stale writes
    Given the UI host runtime is running
    When I set viewport "main" to app "chat" at revision 0
    Then viewport "main" has revision 1 and targets app "chat"
    When I try to set viewport "main" to app "settings" at stale revision 0
    Then the viewport update fails with a revision conflict

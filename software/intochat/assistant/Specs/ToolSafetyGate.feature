Feature: Tool safety and approval policy
  ToolApprovalPolicy persists normalized tool allowlists and session trust windows.

  Scenario: Granting always-allow is case-insensitive and revocable
    Given the assistant runtime is running
    When I grant always-allow for tool "Files_Write" on conversation "c-safe"
    Then tool "files_write" is always allowed on conversation "c-safe"
    When I revoke always-allow for tool "FILES_WRITE" on conversation "c-safe"
    Then tool "files_write" is not always allowed on conversation "c-safe"

  Scenario: Granting session trust enables temporary approval until revoked
    Given the assistant runtime is running
    When I grant 15 minutes of session trust on conversation "c-sess"
    Then conversation "c-sess" has active session trust
    When I revoke session trust on conversation "c-sess"
    Then conversation "c-sess" has no active session trust

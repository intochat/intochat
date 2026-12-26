Feature: Linear Connector — Stateful Team/Issue Neurons & Zero-Leak Secrets

  Scenario: LinearTeam syncs issues via SecretHeaderBinding and emits LinearIssueUpdated
    When "alice" syncs LinearTeam "ENG" with issue "ENG-101" in state "In Progress"
    Then LinearTeam emits LinearIssueUpdated for "ENG-101"
    And LinearGraphQlClient authenticates via slot "connector.linear.api_key" without reading raw keys

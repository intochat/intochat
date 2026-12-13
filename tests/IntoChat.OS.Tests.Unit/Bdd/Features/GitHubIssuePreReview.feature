Feature: GitHub Issue Pre-Review Behavior
  Opening a GitHub issue triggers pre-review over IBrain and deduplicates webhook replays.

  Background:
    Given a clean DigitalBrain TestOS
    And the GitHub issue pre-review behavior is active
    And GitHub issue "intochat/demo#101" exists titled "Add Reqnroll BDD kit" with body "Implement deterministic TestOS BDD runner"

  Scenario: Opening a GitHub issue posts one pre-review comment and deduplicates webhook replays
    When GitHub issue "intochat/demo#101" is opened with event "evt-open-101"
    Then signal "github.issue.opened" is journaled
    And signal "github.issue.commented" is journaled
    And GitHub issue "intochat/demo#101" has 1 comments containing "Pre-review"
    When GitHub issue "intochat/demo#101" is opened with event "evt-open-101"
    Then GitHub issue "intochat/demo#101" has 1 comments containing "Pre-review"

  Scenario: Replaying an inbound GitHub comment webhook creates zero duplicate comments
    When GitHub webhook "evt-comment-201" delivers comment "Verified locally" on issue "intochat/demo#101"
    Then GitHub issue "intochat/demo#101" has 1 comments containing "Verified locally"
    When GitHub webhook "evt-comment-201" delivers comment "Verified locally" on issue "intochat/demo#101"
    Then GitHub issue "intochat/demo#101" has 1 comments containing "Verified locally"

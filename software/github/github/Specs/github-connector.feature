Feature: GitHub Connector — Typed Neurons, Reactive Signals & Zero-Leak Secrets

  Scenario: GitHubRepo emits GitHubPrOpened on sync and GitHubPullRequest submits review via SecretHeaderBinding
    When "alice" syncs GitHubRepo "intochat/intochat" with 1 new PR #42
    Then GitHubRepo emits GitHubPrOpened for PR #42
    And GitHubPullRequest.SubmitReviewAsync authenticates via slot "connector.github.token" without reading raw keys

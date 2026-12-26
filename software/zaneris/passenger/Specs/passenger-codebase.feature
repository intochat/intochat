Feature: Zaneris Passenger — Semantic Symbol Index & Scoped Diagnostics

  Scenario: PassengerIde indexes symbols and returns matching results
    When "alice" indexes symbol "GitHubRepo" in PassengerIde for workspace "intochat"
    Then PassengerIde.FindSymbolsAsync for "GitHub" returns "GitHubRepo"

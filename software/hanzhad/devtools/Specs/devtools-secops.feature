Feature: Hanzhad DevTools — DevContainer Confinement & Secret Stripping

  Scenario: DevContainerPool blocks path escape and strips sensitive environment variables
    When "alice" acquires a warm DevContainer slot and runs env with a sensitive key set
    Then the child environment contains zero sensitive variables
    When "alice" calls DevContainerPool.ExecAsync with workdir "../../etc"
    Then UnauthorizedAccessException is thrown

  Scenario: DevTools Stack Launchpad opens Embedded Orleans UI and navigates back
    Given the owner opens "app.devtools"
    When the owner clicks "Open UI" on "Microsoft Orleans"
    Then the Embedded Inspector viewport opens with a "Back to Stack" control

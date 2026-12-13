Feature: Software Engineering Release Verification And Aspire Sign-Off
  QA & Release verifies candidate milestones on isolated release worktrees against live Aspire OpenTelemetry
  traces, logs, and Reqnroll suites, blocks release sign-off when error spans occur, and enforces PersonOnly
  owner approval before merging verified release branches into main.

  Scenario: Aspire OTel HTTP 500 error span blocks release sign-off and files a regression bug back to scrum master
    Given a fresh Software Engineering test environment with qa release active
    And Aspire host traces report an HTTP 500 error span on "weathernews-api"
    When milestone "weathernews-mvp" on branch "milestone/weathernews-mvp" is ready for release with stories "WN-1,WN-2,WN-3"
    Then swe qa blocks ReleaseSignOffRequested and files a "[QA Regression]" bug issue in Linear back to scrum master

  Scenario: Zero-error Aspire OTel and passing Reqnroll tests emit ReleaseSignOffRequested and enforce PersonOnly release approval
    Given a fresh Software Engineering test environment with qa release active
    And Aspire host reports healthy running resources, 0 error OTel spans, 0 unhandled exceptions, and 3 passing scenarios
    When milestone "weathernews-mvp" on branch "milestone/weathernews-mvp" is ready for release with stories "WN-1,WN-2,WN-3"
    Then swe qa updates release documentation on "release/weathernews-mvp", marks stories "WN-1,WN-2,WN-3" as "Done", and emits ReleaseSignOffRequested
    And a non-person agent caller attempting to approve release on app.swe-qa is refused
    When the owner approves the verified release on app.swe-qa
    Then ReleaseApproved is emitted and "release/weathernews-mvp" is merged into "main"
